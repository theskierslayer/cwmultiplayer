using System;
using CWMultiplayer.Net;
using UnityEngine;

namespace CWMultiplayer.Game
{
    /// <summary>The sub that stands in for the other player: an enemy in a duel, a comrade in a campaign.</summary>
    internal static class RemoteSub
    {
        private const int Comrade = 2; // The game's own side numbers are 0 for the player and 1 for the enemy.
        private const float StartDistance = 8f;  // About 600 yards.
        private const float FarAway = 4000f;

        private static Puppet puppet;
        private static int count;
        private static bool seenAfloat;
        private static bool away;

        /// <summary>The friend's sub while it is afloat and theirs to move, otherwise null.</summary>
        internal static Vessel Vessel { get { return puppet != null && puppet.Held && !away ? puppet.Body : null; } }

        /// <summary>The same sub, but kept after it has sunk, because its torpedoes may still run.</summary>
        internal static Vessel Body { get { return puppet == null ? null : puppet.Body; } }

        internal static Vessel Player
        {
            get
            {
                Vessel[] list = GameDataManager.playervesselsonlevel;
                return list != null && list.Length > 0 ? list[0] : null;
            }
        }

        /// <summary>Takes the mission's first enemy sub away from the AI. It waits in place for news.</summary>
        internal static bool Take()
        {
            Vessel[] enemies = GameDataManager.enemyvesselsonlevel;
            if (Player == null || enemies == null)
            {
                return false;
            }
            foreach (Vessel enemy in enemies)
            {
                if (enemy != null && !enemy.isSinking && enemy.databaseshipdata.shipType == "SUBMARINE")
                {
                    puppet = new Puppet(enemy, true);
                    away = false;
                    count = 0;
                    return true;
                }
            }
            return false;
        }

        /// <summary>For a campaign battle: takes this sub, puts it next to the player, and makes it no enemy.</summary>
        internal static void TakeComrade(Vessel sub)
        {
            sub.whichNavy = Comrade;
            puppet = new Puppet(sub, true);
            away = false;
            count = 0;
            puppet.Place(Player.transform.position + Player.transform.right * StartDistance, Player.transform.rotation);
        }

        /// <summary>
        /// In a campaign, shows the friend's sub on the map in the player's colour and as a friend. The game itself
        /// reports it like any other contact, and makes it the target if it is the first one.
        /// </summary>
        /// <returns>Whether the player has chosen it as the target.</returns>
        internal static bool MarkComrade()
        {
            int place = Vessel == null || Vessel.whichNavy != Comrade
                ? -1 : Array.IndexOf(GameDataManager.enemyvesselsonlevel, Vessel);
            PlayerFunctions functions = UIFunctions.globaluifunctions.playerfunctions;
            SensorManager sensors = functions.sensormanager;
            TacticalMap map = sensors.tacticalmap;
            if (place < 0 || map.mapContact == null || place >= map.mapContact.Length || map.mapContact[place] == null)
            {
                return false;
            }
            MapContact contact = map.mapContact[place];
            Color colour = map.navyColors[0];
            colour.a = contact.shipDisplayIcon.color.a; // The game fades a contact that it has lost.
            contact.shipDisplayIcon.color = contact.contactText.color = colour;
            bool chosen = functions.currentTargetIndex == place;
            string name = sensors.initialDetectedByPlayerName[place];
            if (!string.IsNullOrEmpty(name))
            {
                // Small letters, because the game replaces some capitals when it reads a name out.
                contact.contactText.text = name + " friend";
                if (chosen)
                {
                    functions.contactDataName.text = "YOUR FRIEND";
                }
            }
            return chosen;
        }

        /// <summary>For the guest of a campaign battle: starts next to the host, wherever that is by now.</summary>
        internal static void JoinHost(SubState host)
        {
            Quaternion facing = Quaternion.Euler(0f, host.Heading, 0f);
            Player.transform.position = new Vector3(host.X, host.Y, host.Z) + facing * Vector3.right * StartDistance;
            Player.transform.rotation = facing;
        }

        /// <summary>A friend who left for good would otherwise stay behind as a silent sub to run into.</summary>
        internal static void SendAway()
        {
            if (Vessel != null)
            {
                Transform place = Vessel.transform;
                puppet.Place(new Vector3(FarAway, place.position.y, FarAway), place.rotation);
                away = true;
            }
        }

        internal static void Forget()
        {
            puppet = null;
            count = 0;
            seenAfloat = false;
        }

        /// <summary>Takes over the damage the friend reports. Returns true when that sinks the sub.</summary>
        internal static bool Damage(float damage, bool sinking)
        {
            seenAfloat |= !sinking;
            // A friend who is still in the last round, already sunk, must not sink the sub of a new round.
            return puppet != null && puppet.Damage(damage, sinking && seenAfloat);
        }

        internal static float DamageOf(Vessel sub)
        {
            DamageSystem system = sub.damagesystem;
            return system.shipTotalDamagePoints > 0f
                ? Mathf.Clamp01(system.shipCurrentDamagePoints / system.shipTotalDamagePoints) : 0f;
        }

        internal static void SwapPlaces()
        {
            Transform a = Player.transform;
            Transform b = Vessel.transform;
            Vector3 position = a.position;
            Quaternion rotation = a.rotation;
            a.position = b.position;
            a.rotation = b.rotation;
            b.position = position;
            b.rotation = rotation;
        }

        internal static SubState Read(Vessel sub)
        {
            Vector3 position = sub.transform.position;
            Vector3 angles = sub.transform.eulerAngles;
            SubState state = new SubState();
            state.TimeMs = (uint)(Time.realtimeSinceStartup * 1000f);
            // Kept within the limits of the message format, so an odd value cannot end the session.
            state.X = Mathf.Clamp(position.x, -5000f, 5000f);
            state.Y = Mathf.Clamp(position.y, 900f, 1001f);
            state.Z = Mathf.Clamp(position.z, -5000f, 5000f);
            state.Pitch = angles.x;
            state.Heading = angles.y;
            state.Roll = angles.z;
            state.Speed = Mathf.Clamp(sub.vesselmovement.shipSpeed.z, -3f, 7f);
            state.Telegraph = (sbyte)Mathf.Clamp(sub.vesselmovement.telegraphValue, 0, SubState.MaxTelegraph);
            state.Cavitating = sub.vesselmovement.isCavitating;
            state.Pinging = sub.acoustics.usingActiveSonar;
            return state;
        }

        /// <summary>Takes in new positions. Returns true for the first one in a mission.</summary>
        internal static bool Follow(SubState state, int stateCount, float now)
        {
            if (stateCount == count)
            {
                return false;
            }
            bool first = count == 0;
            count = stateCount;
            puppet.Follow(state, now);
            return first;
        }

        internal static void Move(float now, float seconds)
        {
            if (puppet != null)
            {
                puppet.Move(now, seconds);
            }
        }

        internal static string Describe(Vessel v)
        {
            float depth = (1000f - v.transform.position.y) * GameDataManager.unitsToFeet;
            return v.databaseshipdata.shipPrefabName
                + " x=" + v.transform.position.x.ToString("0.00")
                + " z=" + v.transform.position.z.ToString("0.00")
                + " depth=" + depth.ToString("0") + "ft"
                + " hdg=" + v.transform.eulerAngles.y.ToString("0")
                + " kts=" + (v.vesselmovement.shipSpeed.z * 10f).ToString("0.0")
                + " damage=" + (100f * DamageOf(v)).ToString("0") + "%";
        }
    }
}
