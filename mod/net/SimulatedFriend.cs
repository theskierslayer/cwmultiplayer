using System;
using System.Collections.Generic;
using System.Net;

namespace CWMultiplayer.Net
{
    /// <summary>
    /// A pretend second player for testing alone. It joins the hosted session over a real connection and
    /// the full handshake, and only knows what a real friend's game would be told. It sails a circle,
    /// fires a torpedo now and then, drops noisemakers and can be sunk. In a campaign it is on the player's
    /// side instead: it stays close and fires at the enemies. It never commands any of them.
    /// </summary>
    public sealed class SimulatedFriend
    {
        // One world unit is about 75 yards; this many units per second at 10 knots, measured in the game.
        private const float UnitsPerSecond = 0.0726f;
        private const float StartDistance = 40f; // about 3000 yards
        private const double SendSeconds = 0.1;
        private const double FirstShotSeconds = 45;
        private const double NextShotSeconds = 100;
        private const float TorpedoSpeed = 4.5f * UnitsPerSecond;
        private const float TorpedoTurn = 10f;       // degrees per second
        private const float TorpedoClimb = 0.03f;    // units per second
        private const double TorpedoSeconds = 400;
        private const float SearchDistance = 27f;    // about 2000 yards
        private const float HomingDistance = 14f;    // about 1000 yards
        private const double FooledSeconds = 25;
        private const float HitDistance = 0.7f;      // about 50 yards
        private const float HitDamage = 0.55f;       // so the second hit sinks it
        private const float NoisemakerDistance = 10f;
        private const double NoisemakerSeconds = 30;

        private const float TeamDistance = 10f;      // about 750 yards
        private const float TeamShotDistance = 90f;  // about 6800 yards
        private const float TeamTurn = 1.5f;         // degrees per second

        private const double ReadySeconds = 2;

        private readonly Session session;
        private readonly Lobby lobby = new Lobby(false);
        private readonly Func<double> clock;
        private readonly Func<int> torpedoType;
        private readonly Func<int> noisemakerType;
        private readonly Random random = new Random();
        private readonly List<ushort> resolved = new List<ushort>(); // Weapons that already hit it.
        private int mission;
        private int stateCount;
        private BattleSettings offered;
        private double offeredAt;
        private double lastStep;
        private double patrol;
        private double nextShot;
        private double nextNoisemaker;
        private double nextReport;
        private float damage;
        private SubState sub;
        private WeaponState torpedo;
        private bool torpedoRuns;
        private double torpedoAge;
        private double fooledUntil;
        private int prey; // In a campaign: the enemy its torpedo is after.

        private bool OnYourSide { get { return !lobby.Mine.Battle.IsDuel; } }

        /// <summary>The sub it takes into the duel. It has no wish of its own.</summary>
        public int Sub { get { return lobby.Mine.Sub; } set { lobby.PickSub(value); } }

        public bool Active { get { return !session.Closed; } }

        public string CloseReason { get { return session.CloseReason; } }

        /// <param name="torpedoType">The game's number for the torpedo to fire, or -1 to hold fire.</param>
        /// <param name="noisemakerType">The same for noisemakers.</param>
        public SimulatedFriend(int port, byte[] secret, Identity host, Func<double> clock,
            Func<int> torpedoType, Func<int> noisemakerType)
        {
            this.clock = clock;
            this.torpedoType = torpedoType;
            this.noisemakerType = noisemakerType;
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
            WaitInLobby(now);
            if (session.PeerMission != mission)
            {
                mission = session.PeerMission;
                patrol = -1;
                session.SendMission(mission);
            }
            if (session.PeerStateCount < stateCount)
            {
                patrol = -1; // The host started the mission again.
            }
            stateCount = session.PeerStateCount;
            if (mission == 0 || stateCount == 0)
            {
                return;
            }
            if (patrol < 0)
            {
                Appear(session.PeerState);
                lastStep = now;
            }
            React();
            double step = now - lastStep;
            if (step >= SendSeconds)
            {
                lastStep = now;
                // After a long freeze it carries on from where it was instead of jumping.
                float seconds = (float)Math.Min(step, 1);
                patrol += seconds;
                if (damage < 1)
                {
                    Sail(seconds);
                    Fight();
                }
                RunTorpedo(seconds);
                session.SendState(sub);
                session.SendWeapons(torpedoRuns ? new[] { torpedo } : new WeaponState[0]);
                if (patrol >= nextReport)
                {
                    ReportDamage();
                }
            }
        }

        public void Stop()
        {
            session.Leave();
        }

        private void WaitInLobby(double now)
        {
            lobby.Update(session, session.PeerMission == 0);
            if (!lobby.Mine.Battle.Same(offered))
            {
                offered = lobby.Mine.Battle;
                offeredAt = now;
            }
            lobby.SetReady(now - offeredAt >= ReadySeconds);
            lobby.TakeStart(); // Nothing to load: it appears when the host's game is in the mission.
        }

        private void Appear(SubState other)
        {
            // Off the host's starboard side, on the same course, at the host's depth, where there is water.
            double side = (other.Heading + 90) * Math.PI / 180;
            sub = other;
            float distance = OnYourSide ? TeamDistance : StartDistance;
            sub.X = Limit(other.X + distance * (float)Math.Sin(side));
            sub.Z = Limit(other.Z + distance * (float)Math.Cos(side));
            sub.Y = Math.Min(other.Y, 999.3f);
            sub.Pitch = sub.Roll = 0;
            sub.Speed = 1;
            sub.Telegraph = 3;
            sub.Cavitating = sub.Pinging = false;
            patrol = nextNoisemaker = nextReport = 0;
            nextShot = FirstShotSeconds;
            damage = 0;
            torpedoRuns = false;
            resolved.Clear();
        }

        private void Sail(float seconds)
        {
            if (OnYourSide)
            {
                Escort(seconds);
                return;
            }
            // A slow circle that alternates 8 and 16 knots every minute, so sonar has something to hear.
            bool fast = (int)(patrol / 60) % 2 == 1;
            sub.Speed += Math.Max(-0.05f * seconds, Math.Min(0.05f * seconds, (fast ? 1.6f : 0.8f) - sub.Speed));
            sub.Telegraph = (sbyte)(fast ? 4 : 2);
            sub.Heading = (sub.Heading + 0.5f * seconds) % 360;
            Advance(seconds);
        }

        /// <summary>Keeps close to the player, at the same depth.</summary>
        private void Escort(float seconds)
        {
            SubState leader = session.PeerState;
            bool behind = Distance(sub.X, 0, sub.Z, leader.X, 0, leader.Z) > TeamDistance;
            float wanted = behind ? Math.Min(2.5f, Math.Max(1f, leader.Speed + 0.5f)) : Math.Max(0.3f, leader.Speed - 0.2f);
            sub.Speed += Math.Max(-0.05f * seconds, Math.Min(0.05f * seconds, wanted - sub.Speed));
            sub.Telegraph = 3;
            sub.Heading = Turn(sub.Heading, behind ? Bearing(sub.X, sub.Z, leader.X, leader.Z) : leader.Heading,
                TeamTurn * seconds);
            float climb = TorpedoClimb * seconds;
            sub.Y += Math.Max(-climb, Math.Min(climb, Math.Min(leader.Y, 999.3f) - sub.Y));
            Advance(seconds);
        }

        private void Advance(float seconds)
        {
            double course = sub.Heading * Math.PI / 180;
            sub.X = Limit(sub.X + sub.Speed * UnitsPerSecond * seconds * (float)Math.Sin(course));
            sub.Z = Limit(sub.Z + sub.Speed * UnitsPerSecond * seconds * (float)Math.Cos(course));
            sub.TimeMs += (uint)(seconds * 1000);
        }

        private void Fight()
        {
            foreach (WeaponState weapon in session.PeerWeapons)
            {
                float distance = Distance(weapon.X, weapon.Y, weapon.Z, sub.X, sub.Y, sub.Z);
                if ((weapon.Flags & WeaponFlags.Searching) == 0
                    || OnYourSide && (weapon.Flags & WeaponFlags.Hostile) == 0 || resolved.Contains(weapon.Id))
                {
                    continue;
                }
                if (distance < HitDistance)
                {
                    resolved.Add(weapon.Id);
                    session.SendEvent(new CombatEvent { Kind = Kind.WeaponGone, WeaponId = weapon.Id, Hit = true });
                    damage = Math.Min(1, damage + HitDamage);
                    ReportDamage();
                    if (damage >= 1)
                    {
                        return;
                    }
                }
                else if (distance < NoisemakerDistance && patrol >= nextNoisemaker && noisemakerType() >= 0)
                {
                    nextNoisemaker = patrol + NoisemakerSeconds;
                    session.SendEvent(new CombatEvent
                    {
                        Kind = Kind.Countermeasure, Type = (ushort)noisemakerType(), X = sub.X, Y = sub.Y, Z = sub.Z,
                    });
                }
            }
            if (patrol >= nextShot && !torpedoRuns && torpedoType() >= 0 && (!OnYourSide || FindPrey()))
            {
                nextShot = patrol + NextShotSeconds;
                torpedoRuns = true;
                torpedoAge = fooledUntil = 0;
                torpedo.Id++;
                torpedo.Type = (ushort)torpedoType();
                torpedo.X = sub.X;
                torpedo.Y = sub.Y;
                torpedo.Z = sub.Z;
                torpedo.Heading = sub.Heading;
                torpedo.Pitch = 0;
                torpedo.Speed = TorpedoSpeed;
            }
        }

        private bool FindPrey()
        {
            float nearest = TeamShotDistance;
            bool found = false;
            foreach (EnemyState enemy in session.PeerEnemies.Enemies)
            {
                float distance = Distance(sub.X, sub.Y, sub.Z, enemy.Sub.X, enemy.Sub.Y, enemy.Sub.Z);
                if (!enemy.Sinking && distance < nearest)
                {
                    nearest = distance;
                    prey = enemy.Index;
                    found = true;
                }
            }
            return found;
        }

        private void React()
        {
            CombatEvent e;
            while (session.TryNextEvent(out e))
            {
                if (e.Kind == Kind.WeaponGone && e.WeaponId == torpedo.Id)
                {
                    torpedoRuns = false;
                }
                else if (e.Kind == Kind.Countermeasure && torpedoRuns && random.Next(2) == 0
                    && Distance(torpedo.X, torpedo.Y, torpedo.Z, e.X, e.Y, e.Z) < HomingDistance)
                {
                    fooledUntil = torpedoAge + FooledSeconds;
                }
            }
        }

        private void RunTorpedo(float seconds)
        {
            if (!torpedoRuns)
            {
                return;
            }
            torpedoAge += seconds;
            if (torpedoAge > TorpedoSeconds)
            {
                torpedoRuns = false;
                return;
            }
            SubState target = session.PeerState;
            if (OnYourSide)
            {
                EnemyState enemy = Array.Find(session.PeerEnemies.Enemies, other => other.Index == prey);
                if (enemy.Sinking || enemy.Sub.Y == 0) // Sunk, or not in the list.
                {
                    torpedoRuns = false;
                    return;
                }
                target = enemy.Sub;
            }
            float distance = Distance(torpedo.X, torpedo.Y, torpedo.Z, target.X, target.Y, target.Z);
            bool fooled = torpedoAge < fooledUntil;
            torpedo.Flags = distance < SearchDistance ? WeaponFlags.Searching : WeaponFlags.None;
            if (!fooled)
            {
                torpedo.Heading = Turn(torpedo.Heading, Bearing(torpedo.X, torpedo.Z, target.X, target.Z),
                    TorpedoTurn * seconds);
                float climb = TorpedoClimb * seconds;
                torpedo.Y += Math.Max(-climb, Math.Min(climb, target.Y - torpedo.Y));
                torpedo.Flags |= distance < HomingDistance && !OnYourSide ? WeaponFlags.Homing : WeaponFlags.None;
            }
            double course = torpedo.Heading * Math.PI / 180;
            torpedo.X = Limit(torpedo.X + TorpedoSpeed * seconds * (float)Math.Sin(course));
            torpedo.Z = Limit(torpedo.Z + TorpedoSpeed * seconds * (float)Math.Cos(course));
        }

        private void ReportDamage()
        {
            nextReport = patrol + 2;
            session.SendEvent(new CombatEvent { Kind = Kind.Damage, Damage = damage, Sinking = damage >= 1 });
        }

        private static double Bearing(float fromX, float fromZ, float toX, float toZ)
        {
            return Math.Atan2(toX - fromX, toZ - fromZ) * 180 / Math.PI;
        }

        private static float Turn(float heading, double wanted, float most)
        {
            float turn = (float)(((wanted - heading) % 360 + 540) % 360 - 180);
            return (heading + Math.Max(-most, Math.Min(most, turn))) % 360;
        }

        private static float Distance(float x1, float y1, float z1, float x2, float y2, float z2)
        {
            return (float)Math.Sqrt((x1 - x2) * (x1 - x2) + (y1 - y2) * (y1 - y2) + (z1 - z2) * (z1 - z2));
        }

        private static float Limit(float position)
        {
            return Math.Max(-5000f, Math.Min(5000f, position));
        }
    }
}
