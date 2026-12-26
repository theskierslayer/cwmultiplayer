using System;
using System.Collections.Generic;
using System.Reflection;
using CWMultiplayer.Net;
using HarmonyLib;
using UnityEngine;

namespace CWMultiplayer.Game
{
    /// <summary>
    /// Torpedoes, missiles, decoys and noisemakers of both players and of the enemies they fight together. A weapon is
    /// steered by the game that fired it. The other game shows a copy that follows it, and lets the copy hit
    /// the subs of that game with the game's own damage code.
    /// </summary>
    internal static class SharedWeapons
    {
        private const float ArmSeconds = 5f;       // The game also keeps a new torpedo harmless this long.
        private const float MaxGuessSeconds = 1f;  // How long to keep a copy running without news.
        private const float KeepSeconds = 2f;       // For news about a hit by a weapon that is already gone here.
        private const float JumpDistance = 3f;
        private const float JumpSeconds = 0.5f;     // A fast missile may be further off than JumpDistance.
        private const float SurfaceHeight = 1000f;
        private const float DroppedNearby = 3f;
        private const float JustUnder = 0.1f;       // About 20 feet.
        private const int MaxNoisemakers = 40;
        private const float PlaceSeconds = 0.2f;   // So that a hostile friend cannot stall this game with new weapons.

        private static readonly MethodInfo Ping = AccessTools.Method(typeof(Torpedo), "TorpedoActivePing", null, null);
        private static readonly MethodInfo Booster = AccessTools.Method(typeof(Torpedo), "ReleaseBooster", null, null);

        private sealed class Mine
        {
            public ushort Id;
            public Torpedo Weapon;
            public string Name;
            public bool ByEnemy;
            public float LastSeen;
        }

        private sealed class Copy
        {
            public Torpedo Weapon;
            public WeaponState State;
            public float Received;
            public float NextPing;
            public bool Struck;
            public bool Homed;
            public bool Lost; // A missile that its owner's game has ended. It flies on for a moment.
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
            float now = Time.realtimeSinceStartup;
            Own.RemoveAll(known => (known.Weapon == null || known.Weapon.destroyMe) && now - known.LastSeen > KeepSeconds);
            List<WeaponState> list = new List<WeaponState>();
            foreach (Torpedo weapon in Sensors.torpedoObjects)
            {
                // A torpedo that a missile or aircraft dropped counts from the moment it is in the water.
                if (weapon == null || weapon.destroyMe || !IsShared(weapon.databaseweapondata)
                    || weapon.isAirborne && !weapon.databaseweapondata.isMissile
                    || weapon.vesselFiredFrom != player && !EnemySubs.Any || IsCopy(weapon))
                {
                    continue;
                }
                Mine mine = Own.Find(known => known.Weapon == weapon);
                if (mine == null)
                {
                    if (Own.Count == WeaponState.MaxPerMessage)
                    {
                        continue; // It waits, because dropping one that the friend knows would end that one.
                    }
                    mine = new Mine
                    {
                        Id = nextId++,
                        Weapon = weapon,
                        Name = weapon.databaseweapondata.isMissile ? "missile" : "torpedo",
                        ByEnemy = weapon.vesselFiredFrom != player,
                    };
                    Own.Add(mine);
                    Note(weapon.vesselFiredFrom == player ? "you fired" : "enemy fired", weapon, mine.Id);
                }
                mine.LastSeen = now;
                Vector3 position = weapon.transform.position;
                Vector3 angles = weapon.transform.eulerAngles;
                list.Add(new WeaponState
                {
                    Id = mine.Id,
                    Type = (ushort)weapon.databaseweapondata.weaponID,
                    X = Mathf.Clamp(position.x, -5000f, 5000f),
                    Y = Mathf.Clamp(position.y, WeaponState.Lowest, WeaponState.Highest),
                    Z = Mathf.Clamp(position.z, -5000f, 5000f),
                    Pitch = angles.x,
                    Heading = angles.y,
                    Speed = Mathf.Clamp(weapon.actualCurrentSpeed, 0f, WeaponState.Fastest),
                    Flags = (weapon.sensorsActive ? WeaponFlags.Searching : WeaponFlags.None)
                        | (weapon.targetTransform == friend && friend != null ? WeaponFlags.Homing : WeaponFlags.None)
                        | (weapon.passiveHoming ? WeaponFlags.Passive : WeaponFlags.None)
                        | (weapon.vesselFiredFrom == player ? WeaponFlags.None : WeaponFlags.Hostile),
                });
            }
            return list.ToArray();
        }

        /// <summary>The other game says that one of our weapons ended there.</summary>
        internal static bool EndOwn(ushort id, bool hit, out bool byEnemy, out string what)
        {
            byEnemy = false;
            what = null;
            Mine mine = Own.Find(known => known.Id == id);
            if (mine == null)
            {
                return false;
            }
            Own.Remove(mine);
            if (mine.Weapon != null)
            {
                mine.Weapon.missileHit |= hit; // Shows the game's explosion instead of a splash.
                mine.Weapon.destroyMe = true;
            }
            what = mine.Name;
            byEnemy = mine.ByEnemy;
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
                    Copy copy = Copies[id];
                    bool here = copy.Weapon != null && !copy.Weapon.destroyMe;
                    if (here && copy.Weapon.databaseweapondata.isMissile && now > 0f && now - copy.Received < MaxGuessSeconds)
                    {
                        // In its owner's game it passed through this sub into the sea. Here it is a little behind,
                        // and only this game decides whether it hits.
                        copy.Lost = true;
                        continue;
                    }
                    if (copy.Weapon != null)
                    {
                        Note("friend's weapon ended in their game", copy.Weapon, id);
                        copy.Weapon.destroyMe = true;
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
        /// for ordinary torpedoes, for a copy that is about to explode, and for a missile that was shot down here.
        /// </summary>
        internal static bool Step(Torpedo weapon, float now, float seconds)
        {
            Copy copy = Find(weapon);
            if (copy == null || weapon.destroyMe || weapon.shotDown)
            {
                return false;
            }
            WeaponState state = copy.State;
            Quaternion facing = Quaternion.Euler(state.Pitch, state.Heading, 0f);
            Vector3 velocity = facing * Vector3.forward * state.Speed;
            float age = now - copy.Received;
            Vector3 goal = new Vector3(state.X, state.Y, state.Z) + velocity * Mathf.Min(age, MaxGuessSeconds);
            Transform place = weapon.transform;
            bool near = Vector3.Distance(place.position, goal) < Mathf.Max(JumpDistance, state.Speed * JumpSeconds);
            float share = near ? 1f - Mathf.Exp(-8f * seconds) : 1f;
            if (age < MaxGuessSeconds)
            {
                place.position += velocity * seconds; // Otherwise a missile would trail far behind its goal.
            }
            place.position = Vector3.Lerp(place.position, goal, share);
            place.rotation = Quaternion.Slerp(place.rotation, facing, share);
            weapon.actualCurrentSpeed = state.Speed;

            weapon.timer += seconds;
            if (!weapon.boxcollider.enabled && weapon.timer > ArmSeconds)
            {
                weapon.boxcollider.enabled = true;
            }
            if (weapon.databaseweapondata.isMissile)
            {
                weapon.destroyMe |= copy.Lost && place.position.y < SurfaceHeight;
                Fly(copy, weapon);
            }
            else
            {
                Announce(copy, weapon, now);
            }
            return true;
        }

        /// <summary>What the game's own missile step shows on the way: leaving the water, and dropping the booster.</summary>
        private static void Fly(Copy copy, Torpedo missile)
        {
            missile.sensorsActive = (copy.State.Flags & WeaponFlags.Searching) != 0;
            missile.targetTransform = (copy.State.Flags & WeaponFlags.Homing) != 0 ? RemoteSub.Player.transform : null;
            if (!missile.isAirborne && missile.transform.position.y > SurfaceHeight)
            {
                missile.isAirborne = true;
                missile.timer = 0f; // The game also counts from here.
                Splash(missile.transform.position);
                if (missile.missileTrail != null)
                {
                    missile.missileTrail.gameObject.SetActive(true);
                    missile.missileTrail.Play();
                }
                if (missile.launchAudioSource != null)
                {
                    missile.launchAudioSource.enabled = true;
                    missile.launchAudioSource.Play();
                }
            }
            float burns = missile.databaseweapondata.boosterReleasedAfterSeconds;
            if (missile.isAirborne && !missile.boosterReleased && burns > 0f && missile.timer > burns && Booster != null)
            {
                missile.boosterReleased = true;
                Booster.Invoke(missile, null);
            }
        }

        private static void Splash(Vector3 position)
        {
            position.y = SurfaceHeight;
            ObjectPoolManager.CreatePooled(UIFunctions.globaluifunctions.database.splashes[0], position, Quaternion.identity);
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
                Log.Error("friend's noisemaker cannot be shown: " + problem);
                UnityEngine.Object.Destroy(thing);
                return;
            }
            finally
            {
                placing = false;
            }
            Log.Info("friend dropped " + (data.isKnuckle ? "a knuckle" : "a noisemaker"));
        }

        /// <summary>What the simulated friend should use: the kinds its sub carries.</summary>
        internal static Arsenal ArsenalOf(Vessel sub)
        {
            Arsenal arsenal = new Arsenal { Torpedo = -1, Noisemaker = -1, Missile = -1, Dropped = -1 };
            if (sub == null)
            {
                return arsenal;
            }
            arsenal.Noisemaker = sub.databaseshipdata.noiseMakerID;
            DatabaseWeaponData[] known = UIFunctions.globaluifunctions.database.databaseweapondata;
            List<int> types = new List<int>(sub.databaseshipdata.torpedoIDs ?? new int[0]);
            types.AddRange(sub.databaseshipdata.vlsTorpedoIDs ?? new int[0]);
            foreach (int type in types)
            {
                DatabaseWeaponData data = type >= 0 && type < known.Length ? known[type] : null;
                if (data == null)
                {
                    continue;
                }
                if (data.weaponType == "TORPEDO" && arsenal.Torpedo < 0)
                {
                    arsenal.Torpedo = type;
                }
                // One that drops a torpedo is better, because the others cannot hit a sub under water.
                if (data.isMissile && !data.landAttack && (arsenal.Missile < 0 || arsenal.Dropped < 0 && data.hasPayload))
                {
                    arsenal.Missile = type;
                    arsenal.Dropped = data.hasPayload ? DroppedBy(data) : -1;
                }
            }
            return arsenal;
        }

        /// <summary>The torpedo that a missile carries. DotMod uses another name for the number.</summary>
        private static int DroppedBy(DatabaseWeaponData missile)
        {
            Traverse owner = Traverse.Create(missile);
            Traverse field = owner.Field("missilePayload");
            return (int)(field.FieldExists() ? field.GetValue() : owner.Property("weaponPayload").GetValue());
        }

        private static SensorManager Sensors
        {
            get { return UIFunctions.globaluifunctions.playerfunctions.sensormanager; }
        }

        private static bool IsShared(DatabaseWeaponData data)
        {
            return data != null && (data.isMissile || data.weaponType == "TORPEDO" || data.weaponType == "DECOY");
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
            Log.Info(what + ": weapon " + id + " (" + name + ")");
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
                Log.Error("friend's weapon cannot be shown: " + e);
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
            if (weapon.tacMapTorpedoIcon != null) // Missiles have none in the plain game.
            {
                weapon.tacMapTorpedoIcon.contactText.gameObject.SetActive(false);
            }
            if (weapon.parachuteTransform != null)
            {
                weapon.parachuteTransform.gameObject.SetActive(false);
            }
            if (!data.isMissile && state.Y > SurfaceHeight - JustUnder)
            {
                Splash(made.transform.position); // A missile dropped it.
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
