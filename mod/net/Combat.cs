using System;
using System.Collections.Generic;
using System.IO;

namespace CWMultiplayer.Net
{
    [Flags]
    public enum WeaponFlags : byte
    {
        None = 0,
        Searching = 1, // Its own sonar is on.
        Homing = 2,    // It is steering at the player who receives this.
        Passive = 4,   // It listens instead of pinging.
        Hostile = 8,   // Fired by a computer enemy, not by the player who reports it.
        All = 15,
    }

    /// <summary>One torpedo, decoy or missile. Its owner's game steers it.</summary>
    public struct WeaponState
    {
        public const int Size = 2 + 2 + 6 * 4 + 1;
        public const int MaxPerMessage = 16;
        public const float Lowest = 900f;
        public const float Highest = 2000f; // The sea surface is at 1000. Some missiles climb to about 1330.
        public const float Fastest = 40f;   // The fastest missile in DotMod does about 33.

        public ushort Id;
        public ushort Type; // The game's own weapon number. Both games have the same list.
        public float X, Y, Z, Pitch, Heading;
        public float Speed; // game units per second
        public WeaponFlags Flags;

        public static byte[] Pack(WeaponState[] weapons)
        {
            using (MemoryStream stream = new MemoryStream(weapons.Length * Size))
            {
                BinaryWriter w = new BinaryWriter(stream);
                foreach (WeaponState weapon in weapons)
                {
                    w.Write(weapon.Id);
                    w.Write(weapon.Type);
                    foreach (float value in new[]
                    {
                        weapon.X, weapon.Y, weapon.Z, weapon.Pitch, weapon.Heading, weapon.Speed,
                    })
                    {
                        w.Write(value);
                    }
                    w.Write((byte)weapon.Flags);
                }
                return stream.ToArray();
            }
        }

        public static WeaponState[] Unpack(byte[] body)
        {
            if (body.Length % Size != 0 || body.Length > MaxPerMessage * Size)
            {
                throw new ProtocolException("weapons message has the wrong size");
            }
            WeaponState[] weapons = new WeaponState[body.Length / Size];
            for (int i = 0; i < weapons.Length; i++)
            {
                int at = i * Size;
                WeaponState weapon = new WeaponState();
                weapon.Id = BitConverter.ToUInt16(body, at);
                weapon.Type = BitConverter.ToUInt16(body, at + 2);
                weapon.X = Wire.Number(body, at + 4, -5000f, 5000f);
                weapon.Y = Wire.Number(body, at + 8, Lowest, Highest);
                weapon.Z = Wire.Number(body, at + 12, -5000f, 5000f);
                weapon.Pitch = Wire.Number(body, at + 16, -360f, 360f);
                weapon.Heading = Wire.Number(body, at + 20, -360f, 360f);
                weapon.Speed = Wire.Number(body, at + 24, 0f, Fastest);
                weapon.Flags = (WeaponFlags)body[at + 28];
                if (weapon.Flags > WeaponFlags.All)
                {
                    throw new ProtocolException("weapons message has a bad flag");
                }
                for (int other = 0; other < i; other++)
                {
                    if (weapons[other].Id == weapon.Id)
                    {
                        throw new ProtocolException("weapons message names a weapon twice");
                    }
                }
                weapons[i] = weapon;
            }
            return weapons;
        }
    }

    /// <summary>A computer enemy in a battle that two players fight together.</summary>
    public struct EnemyState
    {
        public const int Size = 1 + SubState.Size - 4 + 4 + 1;

        public byte Index; // Place in the battle's list of enemies.
        public SubState Sub;
        public float Damage; // From 0 to 1.
        public bool Sinking;
    }

    /// <summary>
    /// What one game says about the enemies. Each enemy is commanded by one of the two games, which the host
    /// decides, and that game reports it. An enemy that has sunk is reported by both.
    /// </summary>
    public struct EnemyReport
    {
        public const int MaxSize = 1 + 4 + BattleSettings.MaxEnemies * EnemyState.Size;

        /// <summary>A bit for each enemy that the guest's game commands. Always 0 in the guest's own report.</summary>
        public byte GuestCommands;
        public uint TimeMs;
        public EnemyState[] Enemies;

        public byte[] Pack()
        {
            List<byte[]> parts = new List<byte[]> { new[] { GuestCommands }, BitConverter.GetBytes(TimeMs) };
            foreach (EnemyState enemy in Enemies)
            {
                parts.Add(new[] { enemy.Index });
                parts.Add(Wire.Slice(enemy.Sub.Pack(), 4, SubState.Size - 4)); // All have the same time.
                parts.Add(BitConverter.GetBytes(enemy.Damage));
                parts.Add(BitConverter.GetBytes(enemy.Sinking));
            }
            return Wire.Join(parts.ToArray());
        }

        public static EnemyReport Unpack(byte[] body)
        {
            if (body.Length < 5 || body.Length > MaxSize || (body.Length - 5) % EnemyState.Size != 0)
            {
                throw new ProtocolException("enemies message has the wrong size");
            }
            EnemyReport report = new EnemyReport();
            report.GuestCommands = body[0];
            report.TimeMs = BitConverter.ToUInt32(body, 1);
            report.Enemies = new EnemyState[(body.Length - 5) / EnemyState.Size];
            byte[] time = Wire.Slice(body, 1, 4);
            int seen = 0;
            for (int i = 0; i < report.Enemies.Length; i++)
            {
                int at = 5 + i * EnemyState.Size;
                EnemyState enemy = new EnemyState();
                enemy.Index = body[at];
                if (enemy.Index >= BattleSettings.MaxEnemies || (seen & 1 << enemy.Index) != 0)
                {
                    throw new ProtocolException("enemies message has a bad place in the list");
                }
                seen |= 1 << enemy.Index;
                enemy.Sub = SubState.Unpack(Wire.Join(time, Wire.Slice(body, at + 1, SubState.Size - 4)));
                enemy.Damage = Wire.Number(body, at + 1 + SubState.Size - 4, 0f, 1f);
                enemy.Sinking = Wire.YesNo(body, at + EnemyState.Size - 1);
                report.Enemies[i] = enemy;
            }
            return report;
        }
    }

    /// <summary>What a player suggests with a marker on the map.</summary>
    public enum Idea : byte
    {
        GoHere, Attack, WatchOut,
    }

    /// <summary>Something that happens once, as opposed to the positions that are sent all the time.</summary>
    public struct CombatEvent
    {
        /// <summary>WeaponGone, Countermeasure, Damage or Marker. It says which fields below are used.</summary>
        public Kind Kind;

        // WeaponGone: the receiver's own weapon ended in the sender's game.
        public ushort WeaponId;
        public bool Hit;

        // Countermeasure: the sender dropped a noisemaker or left a knuckle here.
        public ushort Type;
        public float X, Y, Z;

        // Damage: the state of the sender's sub, from 0 to 1.
        public float Damage;
        public bool Sinking;

        // Marker: the sender suggests this for the place at X and Z.
        public Idea Idea;
        public byte Enemy; // Place in the battle's list of enemies, from 1. 0 if it is about no enemy.

        public byte[] Pack()
        {
            switch (Kind)
            {
                case Kind.WeaponGone:
                    return Wire.Join(BitConverter.GetBytes(WeaponId), BitConverter.GetBytes(Hit));
                case Kind.Countermeasure:
                    return Wire.Join(BitConverter.GetBytes(Type), BitConverter.GetBytes(X), BitConverter.GetBytes(Y),
                        BitConverter.GetBytes(Z));
                case Kind.Marker:
                    return Wire.Join(new[] { (byte)Idea, Enemy }, BitConverter.GetBytes(X), BitConverter.GetBytes(Z));
                default:
                    return Wire.Join(BitConverter.GetBytes(Damage), BitConverter.GetBytes(Sinking));
            }
        }

        public static CombatEvent Unpack(Kind kind, byte[] body)
        {
            CombatEvent e = new CombatEvent();
            e.Kind = kind;
            int size = kind == Kind.WeaponGone ? 3 : kind == Kind.Countermeasure ? 14 : kind == Kind.Marker ? 10 : 5;
            if (body.Length != size)
            {
                throw new ProtocolException("combat message has the wrong size");
            }
            switch (kind)
            {
                case Kind.WeaponGone:
                    e.WeaponId = BitConverter.ToUInt16(body, 0);
                    e.Hit = Wire.YesNo(body, 2);
                    break;
                case Kind.Countermeasure:
                    e.Type = BitConverter.ToUInt16(body, 0);
                    e.X = Wire.Number(body, 2, -5000f, 5000f);
                    e.Y = Wire.Number(body, 6, 900f, 1001f);
                    e.Z = Wire.Number(body, 10, -5000f, 5000f);
                    break;
                case Kind.Marker:
                    e.Idea = (Idea)body[0];
                    e.Enemy = body[1];
                    if (e.Idea > Idea.WatchOut || e.Enemy > BattleSettings.MaxEnemies)
                    {
                        throw new ProtocolException("marker has a value out of range");
                    }
                    e.X = Wire.Number(body, 2, -5000f, 5000f);
                    e.Z = Wire.Number(body, 6, -5000f, 5000f);
                    break;
                default:
                    e.Damage = Wire.Number(body, 0, 0f, 1f);
                    e.Sinking = Wire.YesNo(body, 4);
                    break;
            }
            return e;
        }
    }
}
