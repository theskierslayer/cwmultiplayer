using System;
using System.Collections.Generic;
using System.Net;

namespace CWMultiplayer.Net
{
    /// <summary>The game's numbers for what the simulated friend's sub carries, or -1 for what it does not have.</summary>
    public struct Arsenal
    {
        public int Torpedo;
        public int Noisemaker;
        public int Missile;
        public int Dropped; // The torpedo that the missile carries.
    }

    /// <summary>
    /// A pretend second player for testing alone. It joins the hosted session over a real connection and
    /// the full handshake, and only knows what a real friend's game would be told. It sails a circle,
    /// fires a torpedo or a missile now and then, drops noisemakers and can be sunk. In a campaign it is on the player's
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
        private const float MissileSpeed = 45f * UnitsPerSecond;
        private const float MissileBoost = 0.5f;     // units per second, every second
        private const float MissileUnderWater = 4f * UnitsPerSecond;
        private const float MissileClimb = 40f;      // degrees
        private const float MissileHeight = 1002f;   // about 450 feet above the sea
        private const float MissileTurn = 40f;       // degrees per second
        private const float DiveDistance = 10f;
        private const float DropDistance = 6f;       // about 450 yards
        private const double MissileSeconds = 120;
        private const float Surface = 1000f;
        private const float SearchDistance = 27f;    // about 2000 yards
        private const float HomingDistance = 14f;    // about 1000 yards
        private const double FooledSeconds = 25;
        private const byte Day = 1, Night = 3;      // Places in the lobby's list of times.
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
        private readonly Func<Arsenal> arsenal;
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
        private WeaponState missile;
        private bool missileRuns;
        private double missileAge;
        private float aimX, aimZ; // Where the missile goes: the target's place when it was fired.
        private int shots;
        private bool suggested;
        private ushort weaponId;
        private int prey; // In a campaign: the enemy its torpedo is after.

        private bool OnYourSide { get { return !lobby.Mine.Battle.IsDuel; } }

        /// <summary>The sub it takes into the duel. It has no wish of its own.</summary>
        public int Sub { get { return lobby.Mine.Sub; } set { lobby.PickSub(value); } }

        public bool Active { get { return !session.Closed; } }

        public string CloseReason { get { return session.CloseReason; } }

        /// <param name="arsenal">Asked whenever it wants to use something, because its sub can change.</param>
        public SimulatedFriend(int port, byte[] secret, Identity host, Func<double> clock, Func<Arsenal> arsenal)
        {
            this.clock = clock;
            this.arsenal = arsenal;
            Identity me = new Identity("Simulated friend", host.GameCode, host.GameData, host.Packs);
            session = new Session(new TcpLink(IPAddress.Loopback, port), false, secret, me, clock, null);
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
                RunMissile(seconds);
                session.SendState(sub);
                List<WeaponState> weapons = new List<WeaponState>();
                if (torpedoRuns)
                {
                    weapons.Add(torpedo);
                }
                if (missileRuns)
                {
                    weapons.Add(missile);
                }
                session.SendWeapons(weapons.ToArray());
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
            if (!suggested && lobby.Mine.Ready)
            {
                suggested = true; // Once, so that the player can try it without being bothered.
                Suggestion idea = Suggestion.From(offered);
                idea.Time = (byte)(idea.Time == Night ? Day : Night);
                session.SendSuggestion(idea);
            }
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
            damage = shots = 0;
            torpedoRuns = missileRuns = false;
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
                else if (distance < NoisemakerDistance && patrol >= nextNoisemaker
                    && arsenal().Noisemaker >= 0)
                {
                    nextNoisemaker = patrol + NoisemakerSeconds;
                    session.SendEvent(new CombatEvent
                    {
                        Kind = Kind.Countermeasure, Type = (ushort)arsenal().Noisemaker, X = sub.X, Y = sub.Y, Z = sub.Z,
                    });
                }
            }
            if (patrol >= nextShot && !torpedoRuns && !missileRuns && (!OnYourSide || FindPrey()))
            {
                Shoot(arsenal());
                if (OnYourSide)
                {
                    SuggestAttack();
                }
            }
        }

        /// <summary>Torpedoes and missiles in turn, if its sub has both.</summary>
        private void Shoot(Arsenal has)
        {
            nextShot = patrol + NextShotSeconds;
            SubState target;
            if (has.Missile >= 0 && (shots % 2 == 1 || has.Torpedo < 0) && TryFindTarget(out target))
            {
                missile = Launch(has.Missile, sub.X, sub.Y, sub.Z, sub.Heading, MissileUnderWater);
                missileRuns = true;
                missileAge = 0;
                aimX = target.X;
                aimZ = target.Z;
                shots++;
            }
            else if (has.Torpedo >= 0)
            {
                Swim(has.Torpedo, sub.X, sub.Y, sub.Z, sub.Heading);
                shots++;
            }
        }

        private void Swim(int type, float x, float y, float z, float heading)
        {
            torpedo = Launch(type, x, y, z, heading, TorpedoSpeed);
            torpedoRuns = true;
            torpedoAge = fooledUntil = 0;
        }

        private WeaponState Launch(int type, float x, float y, float z, float heading, float speed)
        {
            return new WeaponState { Id = ++weaponId, Type = (ushort)type, X = x, Y = y, Z = z, Heading = heading, Speed = speed };
        }

        /// <summary>The player, or the enemy it is after in a campaign. False if that one is sunk or not in the list.</summary>
        private bool TryFindTarget(out SubState target)
        {
            target = session.PeerState;
            if (!OnYourSide)
            {
                return true;
            }
            EnemyState enemy = Array.Find(session.PeerEnemies.Enemies, other => other.Index == prey);
            target = enemy.Sub;
            return !enemy.Sinking && enemy.Sub.Y != 0;
        }

        /// <summary>Marks the enemy that it fires at on the player's map.</summary>
        private void SuggestAttack()
        {
            SubState target;
            if (TryFindTarget(out target))
            {
                session.SendEvent(new CombatEvent
                {
                    Kind = Kind.Marker, Idea = Idea.Attack, Enemy = (byte)(prey + 1), X = target.X, Z = target.Z,
                });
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
                else if (e.Kind == Kind.WeaponGone && e.WeaponId == missile.Id)
                {
                    missileRuns = false;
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
            SubState target;
            if (!TryFindTarget(out target))
            {
                torpedoRuns = false;
                return;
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

        /// <summary>
        /// Climbs out of the water, flies to where the target was, and drops its torpedo there. A missile without one
        /// dives at the target, which it can only hit at the surface.
        /// </summary>
        private void RunMissile(float seconds)
        {
            if (!missileRuns)
            {
                return;
            }
            missileAge += seconds;
            SubState target;
            if (missileAge > MissileSeconds || !TryFindTarget(out target))
            {
                missileRuns = false;
                return;
            }
            bool flies = missile.Y > Surface;
            float distance = Distance(missile.X, 0, missile.Z, aimX, 0, aimZ);
            int dropped = arsenal().Dropped;
            if (flies && dropped >= 0 && distance < DropDistance)
            {
                missileRuns = false;
                Swim(dropped, missile.X, Surface - 0.05f, missile.Z, missile.Heading);
                return;
            }
            float pitch = -MissileClimb;
            if (flies)
            {
                bool dives = dropped < 0 && distance < DiveDistance;
                missile.Speed = Math.Min(MissileSpeed, missile.Speed + MissileBoost * seconds);
                pitch = dives ? (float)(Math.Atan2(missile.Y - Surface, distance) * 180 / Math.PI)
                    : Math.Max(-MissileClimb, Math.Min(MissileClimb, (missile.Y - MissileHeight) * MissileClimb));
                missile.Heading = Turn(missile.Heading, Bearing(missile.X, missile.Z, aimX, aimZ), MissileTurn * seconds);
                missile.Flags = dives ? WeaponFlags.Searching : WeaponFlags.None;
                if (dives && target.Y > Surface - 0.1f)
                {
                    aimX = target.X;
                    aimZ = target.Z;
                }
            }
            missile.Pitch = pitch;
            double course = missile.Heading * Math.PI / 180;
            double slope = pitch * Math.PI / 180;
            float step = missile.Speed * seconds;
            missile.X = Limit(missile.X + step * (float)(Math.Cos(slope) * Math.Sin(course)));
            missile.Z = Limit(missile.Z + step * (float)(Math.Cos(slope) * Math.Cos(course)));
            missile.Y -= step * (float)Math.Sin(slope);
            missileRuns = !flies || missile.Y > Surface; // Otherwise it fell into the sea.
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
