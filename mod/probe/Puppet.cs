using CWMultiplayer.Net;
using UnityEngine;

namespace CWMultiplayer.Probe
{
    /// <summary>A sub in this game that the other player's game moves, instead of this game's AI.</summary>
    internal sealed class Puppet
    {
        private const float MaxGuessSeconds = 1.5f; // How long to keep a sub moving without news.
        private const float JumpDistance = 3f;      // About 225 yards. Further than this it is placed, not moved.
        private const float MaxUnitsPerSecond = 1f; // Well above any sub's speed.
        private const float PingSeconds = 10f;      // The game's own pace for active sonar.

        internal readonly Vessel Body;

        private readonly bool cruised;
        private SubState latest;
        private Vector3 velocity;
        private float latestTime;
        private bool known;
        private float nextPing;

        internal Puppet(Vessel body, bool held)
        {
            Body = body;
            cruised = body.vesselmovement.isCruising;
            if (held)
            {
                Hold();
            }
        }

        /// <summary>Whether the other game moves it. Once it has sunk, this game takes it to the bottom.</summary>
        internal bool Held { get; private set; }

        /// <summary>Takes it away from the AI. It waits in place for news.</summary>
        internal void Hold()
        {
            if (Held || Body.isSinking)
            {
                return;
            }
            Held = true;
            known = false;
            Body.vesselai.enabled = false;
            Body.vesselmovement.isCruising = false;
            Body.vesselmovement.shipSpeed.z = 0f;
        }

        /// <summary>Gives it to this game's AI, which carries on from where it is.</summary>
        internal void Release()
        {
            if (!Held)
            {
                return;
            }
            Held = false;
            if (!Body.isSinking)
            {
                Body.vesselmovement.diveAngle.x = Body.vesselmovement.ballastAngle.x = 0f;
                Body.vesselmovement.rudderAngle.x = 0f;
                Body.vesselmovement.isCruising = cruised;
                Body.vesselai.enabled = true;
            }
        }

        /// <summary>Puts it somewhere, where it waits for news.</summary>
        internal void Place(Vector3 position, Quaternion rotation)
        {
            known = false;
            Body.transform.position = position;
            Body.transform.rotation = rotation;
        }

        internal void Follow(SubState state, float now)
        {
            float seconds = (state.TimeMs - (float)latest.TimeMs) / 1000f;
            Vector3 moved = Position(state) - Position(latest);
            velocity = !known || seconds < 0.02f || seconds > 5f
                ? Vector3.zero : Vector3.ClampMagnitude(moved / seconds, MaxUnitsPerSecond);
            latest = state;
            latestTime = now;
            known = true;
        }

        internal void Move(float now, float seconds)
        {
            if (!Held || !known)
            {
                return;
            }
            if (Body.isSinking)
            {
                Held = false;
                return;
            }
            Transform place = Body.transform;
            Vector3 goal = Position(latest) + velocity * Mathf.Min(now - latestTime, MaxGuessSeconds);
            Quaternion facing = Quaternion.Euler(latest.Pitch, latest.Heading, latest.Roll);
            bool near = Vector3.Distance(place.position, goal) < JumpDistance;
            float share = near ? 1f - Mathf.Exp(-5f * seconds) : 1f;
            place.position = Vector3.Lerp(place.position, goal, share);
            place.rotation = Quaternion.Slerp(place.rotation, facing, share);
            // The sonar model reads these, so the sub also sounds right.
            Body.vesselmovement.shipSpeed.z = latest.Speed;
            Body.vesselmovement.telegraphValue = Mathf.Min(latest.Telegraph,
                Body.databaseshipdata.telegraphSpeeds.Length - 1);
            Body.vesselmovement.isCavitating = latest.Cavitating;
            Body.acoustics.usingActiveSonar = latest.Pinging;
            if (latest.Pinging && now >= nextPing)
            {
                nextPing = now + PingSeconds;
                Body.vesselmovement.pingSound.Play();
                TacticalMap map = UIFunctions.globaluifunctions.playerfunctions.sensormanager.tacticalmap;
                map.DrawPingLine(place, map.pingLines[0]);
            }
        }

        /// <summary>Takes over the damage that the other game reports. Returns true when that sinks the sub.</summary>
        internal bool Damage(float damage, bool sinking)
        {
            if (Body.isSinking)
            {
                return false;
            }
            DamageSystem system = Body.damagesystem;
            // Below 1, because only the other game decides when it sinks. More damage makes a sub louder.
            system.shipCurrentDamagePoints = Mathf.Min(damage, 0.99f) * system.shipTotalDamagePoints;
            if (!sinking)
            {
                return false;
            }
            Held = false; // From here the game moves it, to the bottom.
            system.vesselDamagedByPlayer = true;
            Body.bouyancyCompartments[0].SinkShip(Body, false);
            return true;
        }

        private static Vector3 Position(SubState state)
        {
            return new Vector3(state.X, state.Y, state.Z);
        }
    }
}
