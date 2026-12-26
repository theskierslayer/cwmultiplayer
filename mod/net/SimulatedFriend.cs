using System;
using System.Net;

namespace CWMultiplayer.Net
{
    /// <summary>
    /// A pretend second player for testing alone. It joins the hosted session over a real connection and
    /// the full handshake, only knows what a real friend's game would be told, and sails a simple patrol.
    /// </summary>
    public sealed class SimulatedFriend
    {
        // One world unit is about 75 yards; this many units per second at 10 knots, measured in the game.
        private const float UnitsPerSecond = 0.0726f;
        private const float StartDistance = 40f; // about 3000 yards
        private const double SendSeconds = 0.1;

        private readonly Session session;
        private readonly Func<double> clock;
        private int mission;
        private double lastStep;
        private double patrol;
        private SubState sub;

        public bool Active { get { return !session.Closed; } }

        public string CloseReason { get { return session.CloseReason; } }

        public SimulatedFriend(int port, byte[] secret, Identity host, Func<double> clock)
        {
            this.clock = clock;
            Identity me = new Identity("Simulated friend", host.GameCode, host.GameData);
            session = new Session(new TcpLink(IPAddress.Loopback, port), false, secret, me, clock);
        }

        public void Update()
        {
            session.Update();
            if (!session.Connected)
            {
                return;
            }
            double now = clock();
            if (session.PeerMission != mission)
            {
                mission = session.PeerMission;
                patrol = -1;
                session.SendMission(mission);
            }
            if (mission == 0 || session.PeerStateCount == 0)
            {
                return;
            }
            if (patrol < 0)
            {
                Appear(session.PeerState);
                patrol = 0;
                lastStep = now;
            }
            double step = now - lastStep;
            if (step >= SendSeconds)
            {
                lastStep = now;
                // After a long freeze it carries on from where it was instead of jumping.
                Sail((float)Math.Min(step, 1));
                session.SendState(sub);
            }
        }

        public void Stop()
        {
            session.Leave();
        }

        private void Appear(SubState other)
        {
            // Off the host's starboard side, on the same course, at the host's depth, where there is water.
            double side = (other.Heading + 90) * Math.PI / 180;
            sub = other;
            sub.X = Limit(other.X + StartDistance * (float)Math.Sin(side));
            sub.Z = Limit(other.Z + StartDistance * (float)Math.Cos(side));
            sub.Y = Math.Min(other.Y, 999.3f);
            sub.Pitch = sub.Roll = 0;
            sub.Speed = 1;
            sub.Telegraph = 3;
            sub.Cavitating = false;
        }

        private void Sail(float seconds)
        {
            // A slow circle that alternates 8 and 16 knots every minute, so sonar has something to hear.
            patrol += seconds;
            bool fast = (int)(patrol / 60) % 2 == 1;
            sub.Speed += Math.Max(-0.05f * seconds, Math.Min(0.05f * seconds, (fast ? 1.6f : 0.8f) - sub.Speed));
            sub.Telegraph = (sbyte)(fast ? 4 : 2);
            sub.Heading = (sub.Heading + 0.5f * seconds) % 360;
            double course = sub.Heading * Math.PI / 180;
            sub.X = Limit(sub.X + sub.Speed * UnitsPerSecond * seconds * (float)Math.Sin(course));
            sub.Z = Limit(sub.Z + sub.Speed * UnitsPerSecond * seconds * (float)Math.Cos(course));
            sub.TimeMs += (uint)(seconds * 1000);
        }

        private static float Limit(float position)
        {
            return Math.Max(-5000f, Math.Min(5000f, position));
        }
    }
}
