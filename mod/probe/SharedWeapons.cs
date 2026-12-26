using System;
using System.Collections.Generic;
using System.Reflection;
using CWMultiplayer.Net;
using HarmonyLib;
using UnityEngine;

namespace CWMultiplayer.Probe
{
    /// <summary>
    /// Torpedoes, decoys and noisemakers of both players and of the enemies they fight together. A weapon is
    /// steered by the game that fired it. The other game shows a copy that follows it, and lets the copy hit
    /// the subs of that game with the game's own damage code.
    /// </summary>
    internal static class SharedWeapons
    {
        private const float ArmSeconds = 5f;       // The game also keeps a new torpedo harmless this long.
        private const float MaxGuessSeconds = 1f;  // How long to keep a copy running without news.
        private const float JumpDistance = 3f;
        private const float DroppedNearby = 3f;
        private const int MaxNoisemakers = 40;
        private const float PlaceSeconds = 0.2f;   // So that a hostile friend cannot stall this game with new weapons.

        private static readonly MethodInfo Ping = AccessTools.Method(typeof(Torpedo), "TorpedoActivePing", null, null);

        private sealed class Mine
        {
            public ushort Id;
            public Torpedo Weapon;
        }

        private sealed class Copy
        {
            public Torpedo Weapon;
            public WeaponState State;
            public float Received;
            public float NextPing;
            public bool Struck;
            public bool Homed;
        }

        private static readonly List<Mine> Own = new List<Mine>();
        private static readonly Dictionary<ushort, Copy> Copies = new Dictionary<ushort, Copy>();
        private static readonly List<ushort> Finished = new List<ushort>(); // Ended here; the owner may not know yet.
        private static ushort nextId;
        private static bool placing;
        private static float nextPlace;

        /// <summary>Forgets everything. The game removes the objects itself when a mission starts.</summary>
        internal static void Forget()
        {
            Own.Clear();
            Copies.Clear();
            Finished.Clear();
        }

        /// <summary>The weapons in the water that this game steers, as the other game needs to know them.</summary>
        internal static WeaponState[] Read(Vessel player, Transform friend)
        {
            Own.RemoveAll(mine => mine.Weapon == null);
            List<WeaponState> list = new List<WeaponState>();
            foreach (Torpedo weapon in Sensors.torpedoObjects)
            {
                if (weapon == null || weapon.destroyMe || weapon.isAirborne
                    || weapon.vesselFiredFrom != player && !EnemySubs.Any || IsCopy(weapon)
                    || !IsShared(weapon.databaseweapondata) || list.Count == WeaponState.MaxPerMessage)
                {
                    continue;
                }
                Mine mine = Own.Find(known => known.Weapon == weapon);
                if (mine == null)
                {
                    mine = new Mine { Id = nextId++, Weapon = weapon };
                    Own.Add(mine);
                    Note(weapon.vesselFiredFrom == player ? "you fired" : "enemy fired", weapon, mine.Id);
                }
                Vector3 position = weapon.transform.position;
                Vector3 angles = weapon.transform.eulerAngles;
                list.Add(new WeaponState
                {
                    Id = mine.Id,
                    Type = (ushort)weapon.databaseweapondata.weaponID,
                    X = Mathf.Clamp(position.x, -5000f, 5000f),
                    Y = Mathf.Clamp(position.y, 900f, 1001f),
                    Z = Mathf.Clamp(position.z, -5000f, 5000f),
                    Pitch = angles.x,
                    Heading = angles.y,
                    Speed = Mathf.Clamp(weapon.actualCurrentSpeed, 0f, 5f),
                    Flags = (weapon.sensorsActive ? WeaponFlags.Searching : WeaponFlags.None)
                        | (weapon.targetTransform == friend && friend != null ? WeaponFlags.Homing : WeaponFlags.None)
                        | (weapon.passiveHoming ? WeaponFlags.Passive : WeaponFlags.None)
                        | (weapon.vesselFiredFrom == player ? WeaponFlags.None : WeaponFlags.Hostile),
                });
            }
            return list.ToArray();
        }

        /// <summary>The other game says that one of our weapons ended there.</summary>
        internal static bool EndOwn(ushort id, out bool byEnemy)
        {
            byEnemy = false;
            Mine mine = Own.Find(known => known.Id == id);
            if (mine == null || mine.Weapon == null)
            {
                return false;
            }
            mine.Weapon.destroyMe = true;
            byEnemy = mine.Weapon.vesselFiredFrom != RemoteSub.Player;
            return true;
        }

        /// <summary>Matches the copies to the friend's list: adds new ones and ends missing ones.</summary>
        internal static void Follow(WeaponState[] list, float now)
        {
            foreach (WeaponState state in list)
            {
                Copy copy;
                if (Finished.Contains(state.Id))
                {
                    continue;
                }
                if (!Copies.TryGetValue(state.Id, out copy))
                {
                    if (now < nextPlace)
                    {
                        continue; // It is still in the next message.
                    }
                    nextPlace = now + PlaceSeconds;
                    copy = Place(state);
                    if (copy == null)
                    {
                        Finished.Add(state.Id); // Not something we can show. Asking again would not help.
                        continue;
                    }
                    Copies.Add(state.Id, copy);
                    Note((state.Flags & WeaponFlags.Hostile) != 0 ? "enemy of your friend fired" : "friend fired",
                        copy.Weapon, state.Id);
                }
                if (!copy.Homed && (state.Flags & WeaponFlags.Homing) != 0)
                {
                    copy.Homed = true;
                    Note("friend's weapon is homing on you", copy.Weapon, state.Id);
                }
                copy.State = state;
                copy.Received = now;
            }
            Finished.RemoveAll(id => !Array.Exists(list, state => state.Id == id));
            foreach (ushort id in new List<ushort>(Copies.Keys))
            {
                if (!Array.Exists(list, state => state.Id == id))
                {
                    if (Copies[id].Weapon != null)
                    {
                        Note("friend's weapon ended in their game", Copies[id].Weapon, id);
                        Copies[id].Weapon.destroyMe = true;
                    }
                    Copies.Remove(id);
                }
            }
        }

        /// <summary>Lists copies that ended in this game, so that their owner's game can end them too.</summary>
        internal static List<CombatEvent> TakeEnded()
        {
            List<CombatEvent> ended = new List<CombatEvent>();
            foreach (ushort id in new List<ushort>(Copies.Keys))
            {
                Copy copy = Copies[id];
                if (copy.Weapon == null || copy.Weapon.destroyMe)
                {
                    Note(copy.Struck ? "friend's weapon hit" : "friend's weapon ended here without a hit",
                        copy.Weapon, id);
                    ended.Add(new CombatEvent { Kind = Kind.WeaponGone, WeaponId = id, Hit = copy.Struck });
                    Copies.Remove(id);
                    Finished.Add(id);
                }
            }
            return ended;
        }

        internal static bool IsCopy(Torpedo weapon)
        {
            return Find(weapon) != null;
        }

        /// <summary>A comrade's own weapon, which must not hurt this player.</summary>
        internal static bool IsFriendly(Torpedo weapon)
        {
            Copy copy = Find(weapon);
            return copy != null && EnemySubs.Any && (copy.State.Flags & WeaponFlags.Hostile) == 0;
        }

        internal static void Struck(Torpedo weapon)
        {
            Copy copy = Find(weapon);
            if (copy != null)
            {
                copy.Struck = true;
            }
        }

        /// <summary>
        /// Stands in for the game's own torpedo step. Returns false when the game should do it after all:
        /// for ordinary torpedoes, and for a copy that is about to explode.
        /// </summary>
        internal static bool Step(Torpedo weapon, float now, float seconds)
        {
            Copy copy = Find(weapon);
            if (copy == null || weapon.destroyMe)
            {
                return false;
            }
            WeaponState state = copy.State;
            Quaternion facing = Quaternion.Euler(state.Pitch, state.Heading, 0f);
            Vector3 goal = new Vector3(state.X, state.Y, state.Z)
                + facing * Vector3.forward * state.Speed * Mathf.Min(now - copy.Received, MaxGuessSeconds);
            Transform place = weapon.transform;
            float share = Vector3.Distance(place.position, goal) < JumpDistance ? 1f - Mathf.Exp(-8f * seconds) : 1f;
            place.position = Vector3.Lerp(place.position, goal, share);
            place.rotation = Quaternion.Slerp(place.rotation, facing, share);
            weapon.actualCurrentSpeed = state.Speed;

            weapon.timer += seconds;
            if (!weapon.boxcollider.enabled && weapon.timer > ArmSeconds)
            {
                weapon.boxcollider.enabled = true;
            }
            Announce(copy, weapon, now);
            return true;
        }

        /// <summary>A noisemaker or knuckle appeared. Returns true if the friend's game has to be told.</summary>
        internal static bool IsOwnCountermeasure(Noisemaker made, Vessel player, out CombatEvent e)
        {
            e = new CombatEvent();
            DatabaseCountermeasureData data = made.databasecountermeasuredata;
            Vector3 position = made.transform.position;
            if (placing || player == null || data == null || !data.isNoisemaker && !data.isKnuckle
                || Vector3.Distance(position, player.transform.position) > DroppedNearby
                && !EnemySubs.IsNearCommanded(position, DroppedNearby))
            {
                return false;
            }
            e.Kind = Kind.Countermeasure;
            e.Type = (ushort)data.countermeasureID;
            e.X = Mathf.Clamp(position.x, -5000f, 5000f);
            e.Y = Mathf.Clamp(position.y, 900f, 1001f);
            e.Z = Mathf.Clamp(position.z, -5000f, 5000f);
            return true;
        }

        internal static void PlaceCountermeasure(CombatEvent e)
        {
            DatabaseCountermeasureData[] known = UIFunctions.globaluifunctions.database.databasecountermeasuredata;
            DatabaseCountermeasureData data = e.Type < known.Length ? known[e.Type] : null;
            if (data == null || data.countermeasureObject == null || !data.isNoisemaker && !data.isKnuckle
                || Sensors.noisemakerObjects.Length >= MaxNoisemakers)
            {
                return;
            }
            Vector3 position = new Vector3(e.X, e.Y, e.Z);
            GameObject thing = ObjectPoolManager.CreatePooled(data.countermeasureObject, position, Quaternion.identity);
            placing = true;
            try
            {
                Noisemaker made = thing.GetComponent<Noisemaker>();
                thing.SetActive(true);
                made.databasecountermeasuredata = data;
                made.playerGenerated = false;
                Sensors.AddNoiseMakerToArray(made);
                bool comrade = EnemySubs.Any && RemoteSub.Body != null
                    && Vector3.Distance(position, RemoteSub.Body.transform.position) <= DroppedNearby;
                made.tacMapNoisemakerIcon.shipDisplayIcon.color = Sensors.tacticalmap.navyColors[comrade ? 0 : 1];
            }
            catch (Exception problem)
            {
                ProbePlugin.Log.LogError("friend's noisemaker cannot be shown: " + problem);
                UnityEngine.Object.Destroy(thing);
                return;
            }
            finally
            {
                placing = false;
            }
            ProbePlugin.Log.LogInfo("friend dropped " + (data.isKnuckle ? "a knuckle" : "a noisemaker"));
        }

        /// <summary>What the simulated friend should fire: the kind its sub carries, or -1.</summary>
        internal static int TorpedoFor(Vessel sub)
        {
            int[] types = sub == null ? null : sub.databaseshipdata.torpedoIDs;
            DatabaseWeaponData[] known = UIFunctions.globaluifunctions.database.databaseweapondata;
            foreach (int type in types ?? new int[0])
            {
                if (type >= 0 && type < known.Length && known[type].weaponType == "TORPEDO")
                {
                    return type;
                }
            }
            return -1;
        }

        private static SensorManager Sensors
        {
            get { return UIFunctions.globaluifunctions.playerfunctions.sensormanager; }
        }

        private static bool IsShared(DatabaseWeaponData data)
        {
            return data != null && !data.isMissile && (data.weaponType == "TORPEDO" || data.weaponType == "DECOY");
        }

        /// <summary>Looked up by name, because it is a field in the plain game and a property in DotMod.</summary>
        private static GameObject ModelOf(DatabaseWeaponData data)
        {
            const string Name = "weaponObject";
            Traverse owner = Traverse.Create(data);
            Traverse field = owner.Field(Name);
            return (field.FieldExists() ? field.GetValue() : owner.Property(Name).GetValue()) as GameObject;
        }

        private static Copy Find(Torpedo weapon)
        {
            foreach (Copy copy in Copies.Values)
            {
                if (copy.Weapon == weapon)
                {
                    return copy;
                }
            }
            return null;
        }

        private static void Note(string what, Torpedo weapon, ushort id)
        {
            string name = weapon == null ? "gone" : weapon.databaseweapondata.weaponName + ", "
                + (Vector3.Distance(weapon.transform.position, RemoteSub.Player.transform.position)
                    * GameDataManager.yardsScale).ToString("0") + " yards from you";
            ProbePlugin.Log.LogInfo(what + ": weapon " + id + " (" + name + ")");
        }

        private static Copy Place(WeaponState state)
        {
            DatabaseWeaponData[] known = UIFunctions.globaluifunctions.database.databaseweapondata;
            DatabaseWeaponData data = state.Type < known.Length ? known[state.Type] : null;
            GameObject model = IsShared(data) ? ModelOf(data) : null;
            if (model == null || RemoteSub.Body == null)
            {
                return null;
            }
            GameObject made = (GameObject)UnityEngine.Object.Instantiate(model,
                new Vector3(state.X, state.Y, state.Z), Quaternion.Euler(state.Pitch, state.Heading, 0f));
            try
            {
                return new Copy { Weapon = SetUp(made, data, state) };
            }
            catch (Exception e)
            {
                ProbePlugin.Log.LogError("friend's weapon cannot be shown: " + e);
                UnityEngine.Object.Destroy(made);
                return null;
            }
        }

        private static Torpedo SetUp(GameObject made, DatabaseWeaponData data, WeaponState state)
        {
            bool hostile = (state.Flags & WeaponFlags.Hostile) != 0 && EnemySubs.Any;
            made.SetActive(true);
            Torpedo weapon = made.GetComponent<Torpedo>();
            weapon.databaseweapondata = data;
            weapon.vesselFiredFrom = hostile ? EnemySubs.First : RemoteSub.Body;
            // The enemies that this game commands only run from the player's side.
            weapon.whichNavy = EnemySubs.Any && !hostile ? 0 : 1;
            weapon.isAirborne = false;
            weapon.InitialiseTorpedo();
            weapon.onWire = false;
            weapon.passiveHoming = (state.Flags & WeaponFlags.Passive) != 0;
            Sensors.AddTorpedoToArray(weapon);
            weapon.tacMapTorpedoIcon.contactText.gameObject.SetActive(false);
            if (weapon.parachuteTransform != null)
            {
                weapon.parachuteTransform.gameObject.SetActive(false);
            }
            return weapon;
        }

        /// <summary>Gives the player the usual signs: the torpedo's pings, and the warning when it is after them.</summary>
        private static void Announce(Copy copy, Torpedo weapon, float now)
        {
            Transform player = RemoteSub.Player.transform;
            // The game itself warns about a torpedo whose target is the player.
            weapon.targetTransform = (copy.State.Flags & WeaponFlags.Homing) != 0 ? player : null;
            if ((copy.State.Flags & WeaponFlags.Searching) == 0 || weapon.databaseweapondata.weaponType != "TORPEDO")
            {
                return;
            }
            if (!weapon.sensorsActive)
            {
                weapon.ActivateTorpedo(); // Includes the first ping.
            }
            else if (now >= copy.NextPing && Ping != null)
            {
                Ping.Invoke(weapon, null);
            }
            else
            {
                return;
            }
            // The game's own rhythm: faster as it gets closer.
            float distance = Vector3.Distance(weapon.transform.position, player.position);
            copy.NextPing = now + (weapon.targetTransform == null ? 10f : Mathf.Max(1f, distance / 2f));
        }
    }
}
