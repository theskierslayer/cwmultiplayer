using CWMultiplayer.Net;
using UnityEngine;

namespace CWMultiplayer.Probe
{
    /// <summary>The enemy sub that stands in for the other player. Their game moves it instead of the AI.</summary>
    internal static class RemoteSub
    {
        private const float MaxGuessSeconds = 1.5f; // How long to keep a sub moving without news.
        private const float JumpDistance = 3f;      // About 225 yards. Further than this it is placed, not moved.
        private const float MaxUnitsPerSecond = 1f; // Well above any sub's speed.

        private const float PingSeconds = 10f;      // The game's own pace for active sonar.

        /// <summary>The friend's sub while it is afloat and theirs to move, otherwise null.</summary>
        internal static Vessel Vessel;

        /// <summary>The same sub, but kept after it has sunk, because its torpedoes may still run.</summary>
        internal static Vessel Body;

        private static SubState latest;
        private static Vector3 velocity;
        private static float latestTime;
        private static int count;
        private static float nextPing;
        private static bool seenAfloat;

        internal static Vessel Player
        {
            get
            {
                Vessel[] list = GameDataManager.playervesselsonlevel;
                return list != null && list.Length > 0 ? list[0] : null;
            }
        }

        internal static bool Is(VesselMovement movement)
        {
            return Vessel != null && movement.parentVessel == Vessel;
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
                    enemy.vesselai.enabled = false;
                    enemy.vesselmovement.isCruising = false;
                    enemy.vesselmovement.shipSpeed.z = 0f;
                    Vessel = Body = enemy;
                    count = 0;
                    return true;
                }
            }
            return false;
        }

        internal static void Forget()
        {
            Vessel = Body = null;
            count = 0;
            seenAfloat = false;
        }

        /// <summary>Takes over the damage the friend reports. Returns true when that sinks the sub.</summary>
        internal static bool Damage(float damage, bool sinking)
        {
            if (Vessel == null)
            {
                return false;
            }
            DamageSystem system = Vessel.damagesystem;
            // Below 1, because only their game decides when it sinks. More damage makes a sub louder.
            system.shipCurrentDamagePoints = Mathf.Min(damage, 0.99f) * system.shipTotalDamagePoints;
            seenAfloat |= !sinking;
            // A friend who is still in the last round, already sunk, must not sink the sub of a new round.
            if (!sinking || !seenAfloat)
            {
                return false;
            }
            Vessel sunk = Vessel;
            Vessel = null; // From here the game moves it, to the bottom.
            system.vesselDamagedByPlayer = true;
            sunk.bouyancyCompartments[0].SinkShip(sunk, false);
            return true;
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
            float seconds = (state.TimeMs - (float)latest.TimeMs) / 1000f;
            Vector3 moved = Position(state) - Position(latest);
            velocity = first || seconds < 0.02f || seconds > 5f
                ? Vector3.zero : Vector3.ClampMagnitude(moved / seconds, MaxUnitsPerSecond);
            latest = state;
            latestTime = now;
            count = stateCount;
            return first;
        }

        internal static void Move(float now, float seconds)
        {
            if (Vessel == null || count == 0)
            {
                return;
            }
            if (Vessel.isSinking)
            {
                Vessel = null;
                return;
            }
            Transform place = Vessel.transform;
            Vector3 goal = Position(latest) + velocity * Mathf.Min(now - latestTime, MaxGuessSeconds);
            Quaternion facing = Quaternion.Euler(latest.Pitch, latest.Heading, latest.Roll);
            bool near = Vector3.Distance(place.position, goal) < JumpDistance;
            float share = near ? 1f - Mathf.Exp(-5f * seconds) : 1f;
            place.position = Vector3.Lerp(place.position, goal, share);
            place.rotation = Quaternion.Slerp(place.rotation, facing, share);
            // The sonar model reads these, so the sub also sounds right.
            Vessel.vesselmovement.shipSpeed.z = latest.Speed;
            Vessel.vesselmovement.telegraphValue = Mathf.Min(latest.Telegraph,
                Vessel.databaseshipdata.telegraphSpeeds.Length - 1);
            Vessel.vesselmovement.isCavitating = latest.Cavitating;
            Vessel.acoustics.usingActiveSonar = latest.Pinging;
            if (latest.Pinging && now >= nextPing)
            {
                nextPing = now + PingSeconds;
                Vessel.vesselmovement.pingSound.Play();
                TacticalMap map = UIFunctions.globaluifunctions.playerfunctions.sensormanager.tacticalmap;
                map.DrawPingLine(place, map.pingLines[0]);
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
                + " damage=" + (100f * v.damagesystem.shipCurrentDamagePoints
                    / Mathf.Max(1f, v.damagesystem.shipTotalDamagePoints)).ToString("0") + "%";
        }

        private static Vector3 Position(SubState state)
        {
            return new Vector3(state.X, state.Y, state.Z);
        }
    }
}
