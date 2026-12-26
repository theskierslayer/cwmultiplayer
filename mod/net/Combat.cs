using System;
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
        All = 7,
    }

    /// <summary>One torpedo or decoy in the water. Its owner's game steers it.</summary>
    public struct WeaponState
    {
        public const int Size = 2 + 2 + 6 * 4 + 1;
        public const int MaxPerMessage = 12;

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
                weapon.Y = Wire.Number(body, at + 8, 900f, 1001f);
                weapon.Z = Wire.Number(body, at + 12, -5000f, 5000f);
                weapon.Pitch = Wire.Number(body, at + 16, -360f, 360f);
                weapon.Heading = Wire.Number(body, at + 20, -360f, 360f);
                weapon.Speed = Wire.Number(body, at + 24, 0f, 5f);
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

    /// <summary>Something that happens once, as opposed to the positions that are sent all the time.</summary>
    public struct CombatEvent
    {
        /// <summary>WeaponGone, Countermeasure or Damage. It says which fields below are used.</summary>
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

        public byte[] Pack()
        {
            switch (Kind)
            {
                case Kind.WeaponGone:
                    return Wire.Join(BitConverter.GetBytes(WeaponId), BitConverter.GetBytes(Hit));
                case Kind.Countermeasure:
                    return Wire.Join(BitConverter.GetBytes(Type), BitConverter.GetBytes(X), BitConverter.GetBytes(Y),
                        BitConverter.GetBytes(Z));
                default:
                    return Wire.Join(BitConverter.GetBytes(Damage), BitConverter.GetBytes(Sinking));
            }
        }

        public static CombatEvent Unpack(Kind kind, byte[] body)
        {
            CombatEvent e = new CombatEvent();
            e.Kind = kind;
            int size = kind == Kind.WeaponGone ? 3 : kind == Kind.Countermeasure ? 14 : 5;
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
                default:
                    e.Damage = Wire.Number(body, 0, 0f, 1f);
                    e.Sinking = Wire.YesNo(body, 4);
                    break;
            }
            return e;
        }
    }
}
