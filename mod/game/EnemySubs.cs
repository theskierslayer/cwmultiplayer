using System.Collections.Generic;
using CWMultiplayer.Net;
using UnityEngine;

namespace CWMultiplayer.Game
{
    /// <summary>
    /// The computer enemies of a campaign battle. When two players fight them together: the game's AI can only hunt
    /// the player of its own game. So each enemy is commanded by one of the two games, which the host decides,
    /// and hunts the player there. The other game shows it as a puppet.
    /// </summary>
    internal static class EnemySubs
    {
        private const float SwitchSeconds = 30f; // An enemy keeps its commander at least this long.
        private const float NoteSeconds = 10f;
        private const float MuchCloser = 0.6f;   // It switches when the other player is this much closer.

        private sealed class Enemy
        {
            public Puppet Puppet;
            public bool WithGuest;
            public float Decided;
            public float NextNote;
        }

        private static readonly List<Enemy> Enemies = new List<Enemy>();
        private static bool shared; // The two games have begun to divide the enemies.
        private static int count;

        internal static int Count { get { return Enemies.Count; } }

        internal static bool Any { get { return Enemies.Count > 0; } }

        internal static bool AllSunk { get { return Any && Enemies.TrueForAll(enemy => enemy.Puppet.Body.isSinking); } }

        internal static int Left { get { return Enemies.FindAll(enemy => !enemy.Puppet.Body.isSinking).Count; } }

        /// <summary>The host's game commands all of them until its friend is there. The guest's only waits.</summary>
        internal static void Take(int number, bool host)
        {
            Forget();
            for (int i = 0; i < number; i++)
            {
                Enemies.Add(new Enemy { Puppet = new Puppet(GameDataManager.enemyvesselsonlevel[i], !host) });
            }
        }

        internal static void Forget()
        {
            Enemies.Clear();
            shared = false;
            count = 0;
        }

        /// <summary>The friend is gone, so this game commands everything that is left.</summary>
        internal static void TakeAll()
        {
            foreach (Enemy enemy in Enemies)
            {
                enemy.WithGuest = false;
                enemy.Puppet.Release();
            }
        }

        internal static bool IsPuppet(Vessel vessel)
        {
            foreach (Enemy enemy in Enemies)
            {
                if (enemy.Puppet.Held && enemy.Puppet.Body == vessel)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Whether one of the enemies that this game commands is here.</summary>
        internal static bool IsNearCommanded(Vector3 position, float distance)
        {
            return Enemies.Exists(enemy => !enemy.Puppet.Held
                && Vector3.Distance(enemy.Puppet.Body.transform.position, position) <= distance);
        }

        internal static Vessel First { get { return Any ? Enemies[0].Puppet.Body : null; } }

        internal static void Move(float now, float seconds)
        {
            foreach (Enemy enemy in Enemies)
            {
                enemy.Puppet.Move(now, seconds);
            }
        }

        /// <summary>For the host: decides which game commands which enemy.</summary>
        internal static void Divide(float now, bool friendCanCommand)
        {
            Vessel player = RemoteSub.Player;
            Vessel friend = RemoteSub.Vessel;
            for (int i = 0; i < Enemies.Count; i++)
            {
                Enemy enemy = Enemies[i];
                Vessel body = enemy.Puppet.Body;
                if (body.isSinking)
                {
                    continue;
                }
                bool withGuest = enemy.WithGuest;
                if (!friendCanCommand || friend == null)
                {
                    withGuest = false;
                }
                else if (player.isSinking)
                {
                    withGuest = true;
                }
                else if (!shared)
                {
                    withGuest = i % 2 == 1; // Both players get something to do.
                }
                // Flooding is not reported, so a damaged enemy stays where its damage is worked out.
                else if (now - enemy.Decided > SwitchSeconds && body.damagesystem.shipCurrentDamagePoints <= 0f)
                {
                    float toMe = Vector3.Distance(body.transform.position, player.transform.position);
                    float toFriend = Vector3.Distance(body.transform.position, friend.transform.position);
                    withGuest = withGuest ? toMe >= MuchCloser * toFriend : toFriend < MuchCloser * toMe;
                }
                if (withGuest != enemy.WithGuest)
                {
                    enemy.WithGuest = withGuest;
                    enemy.Decided = now;
                    Command(i, !withGuest);
                }
            }
            shared = true;
        }

        /// <summary>What the other game needs to know: the enemies commanded here, and every sunk one.</summary>
        internal static EnemyReport Read(bool host)
        {
            EnemyReport report = new EnemyReport { TimeMs = (uint)(Time.realtimeSinceStartup * 1000f) };
            List<EnemyState> list = new List<EnemyState>();
            for (int i = 0; i < Enemies.Count; i++)
            {
                Puppet puppet = Enemies[i].Puppet;
                report.GuestCommands |= (byte)(host && Enemies[i].WithGuest ? 1 << i : 0);
                if (!puppet.Held)
                {
                    list.Add(new EnemyState
                    {
                        Index = (byte)i,
                        Sub = RemoteSub.Read(puppet.Body),
                        Damage = RemoteSub.DamageOf(puppet.Body),
                        Sinking = puppet.Body.isSinking,
                    });
                }
            }
            report.Enemies = list.ToArray();
            return report;
        }

        /// <summary>Takes in the other game's report. Returns how many enemies it says have sunk since the last.</summary>
        internal static int Follow(EnemyReport report, int reportCount, float now, bool host)
        {
            if (reportCount == count)
            {
                return 0;
            }
            count = reportCount;
            for (int i = 0; i < Enemies.Count && !host; i++)
            {
                bool mine = (report.GuestCommands & 1 << i) != 0;
                if (mine != Enemies[i].WithGuest)
                {
                    Enemies[i].WithGuest = mine;
                    Command(i, mine);
                }
            }
            int sunk = 0;
            foreach (EnemyState state in report.Enemies)
            {
                if (state.Index >= Enemies.Count)
                {
                    continue;
                }
                Enemy enemy = Enemies[state.Index];
                // Two reports can cross when the commander changes. Then only sinking still counts.
                bool theirs = enemy.WithGuest == host;
                if (theirs)
                {
                    enemy.Puppet.Follow(state.Sub, now);
                }
                if ((theirs || state.Sinking) && enemy.Puppet.Damage(state.Damage, state.Sinking))
                {
                    sunk++;
                }
            }
            return sunk;
        }

        private static void Command(int place, bool here)
        {
            Enemy enemy = Enemies[place];
            Puppet puppet = enemy.Puppet;
            if (here)
            {
                puppet.Release();
            }
            else
            {
                puppet.Hold();
            }
            float now = Time.realtimeSinceStartup;
            if (now < enemy.NextNote)
            {
                return; // The host decides how often this happens, and must not be able to fill the log.
            }
            enemy.NextNote = now + NoteSeconds;
            Log.Info("enemy " + (place + 1) + " is now commanded by " + (here ? "this" : "the friend's") + " game");
        }
    }
}
