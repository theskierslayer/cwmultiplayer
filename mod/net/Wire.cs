using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace CWMultiplayer.Net
{
    /// <summary>The other side sent something that is not allowed. The connection is then closed.</summary>
    public sealed class ProtocolException : Exception
    {
        public ProtocolException(string message) : base(message) { }
    }

    public enum Kind : byte
    {
        Hello = 1, Challenge, Join, Welcome, Reject,
        Mission = 10, State, Ping, Leave, Weapons, WeaponGone, Countermeasure, Damage, Lobby, Start, Enemies, BattleWon,
        Suggestion, Answer, Marker,
    }

    public enum Refusal : byte
    {
        None, WrongCode, Full, OtherVersion, OtherGameCode, OtherGameData, TooLate,
    }

    /// <summary>What a player must have in common with the other one, plus their name.</summary>
    public sealed class Identity
    {
        public readonly string Name;
        public readonly byte[] GameCode; // 16 bytes, identifies Assembly-CSharp.dll
        public readonly byte[] GameData; // 32 bytes, hash of the files that affect a fight
        public readonly Modpack[] Packs; // Only to explain a difference.

        public Identity(string name, byte[] gameCode, byte[] gameData, Modpack[] packs)
        {
            Packs = packs;
            Name = Wire.CleanName(name);
            GameCode = gameCode;
            GameData = gameData;
        }
    }

    /// <summary>
    /// Where a sub is, in the game's own units: 1 is about 75 yards, sea level is y = 1000, and speed is
    /// a tenth of the knots.
    /// </summary>
    public struct SubState
    {
        public const int Size = 4 + 7 * 4 + 2;
        public const int MaxTelegraph = 6; // The game looks the speed up in a list of seven.

        public uint TimeMs;
        public float X, Y, Z, Pitch, Heading, Roll, Speed;
        public sbyte Telegraph;
        public bool Cavitating;
        public bool Pinging; // active sonar

        public byte[] Pack()
        {
            using (MemoryStream stream = new MemoryStream(Size))
            {
                BinaryWriter w = new BinaryWriter(stream);
                w.Write(TimeMs);
                foreach (float value in new[] { X, Y, Z, Pitch, Heading, Roll, Speed })
                {
                    w.Write(value);
                }
                w.Write(Telegraph);
                w.Write((byte)((Cavitating ? 1 : 0) | (Pinging ? 2 : 0)));
                return stream.ToArray();
            }
        }

        public static SubState Unpack(byte[] body)
        {
            if (body.Length != Size)
            {
                throw new ProtocolException("position message has the wrong size");
            }
            SubState s = new SubState();
            s.TimeMs = BitConverter.ToUInt32(body, 0);
            s.X = Wire.Number(body, 4, -5000f, 5000f);
            s.Y = Wire.Number(body, 8, 900f, 1001f);
            s.Z = Wire.Number(body, 12, -5000f, 5000f);
            s.Pitch = Wire.Number(body, 16, -360f, 360f);
            s.Heading = Wire.Number(body, 20, -360f, 360f);
            s.Roll = Wire.Number(body, 24, -360f, 360f);
            s.Speed = Wire.Number(body, 28, -3f, 7f);
            s.Telegraph = (sbyte)body[32];
            if (s.Telegraph < 0 || s.Telegraph > MaxTelegraph || body[33] > 3)
            {
                throw new ProtocolException("position message has a value out of range");
            }
            s.Cavitating = (body[33] & 1) != 0;
            s.Pinging = (body[33] & 2) != 0;
            return s;
        }
    }

    /// <summary>Building blocks of the message format. All received bytes are untrusted.</summary>
    public static class Wire
    {
        public const ushort Version = 11;
        public const int MaxMessage = 512;
        public const int NonceSize = 32;
        public const int ProofSize = 32;
        public const int TagSize = 16;
        public const int MaxName = 24;

        private static readonly byte[] Magic = Encoding.ASCII.GetBytes("CWMP");
        private static readonly RandomNumberGenerator Random = new RNGCryptoServiceProvider();

        public static byte[] RandomBytes(int count)
        {
            byte[] bytes = new byte[count];
            Random.GetBytes(bytes);
            return bytes;
        }

        public static byte[] Message(Kind kind, params byte[][] parts)
        {
            byte[] body = Join(parts);
            byte[] message = new byte[body.Length + 1];
            message[0] = (byte)kind;
            Buffer.BlockCopy(body, 0, message, 1, body.Length);
            return message;
        }

        public static byte[] Join(params byte[][] parts)
        {
            int size = 0;
            foreach (byte[] part in parts)
            {
                size += part.Length;
            }
            byte[] all = new byte[size];
            int at = 0;
            foreach (byte[] part in parts)
            {
                Buffer.BlockCopy(part, 0, all, at, part.Length);
                at += part.Length;
            }
            return all;
        }

        public static byte[] Slice(byte[] from, int start, int count)
        {
            if (start > from.Length - count)
            {
                throw new ProtocolException("message too short");
            }
            byte[] part = new byte[count];
            Buffer.BlockCopy(from, start, part, 0, count);
            return part;
        }

        public static bool SameBytes(byte[] a, byte[] b)
        {
            if (a.Length != b.Length)
            {
                return false;
            }
            int difference = 0; // Always reads everything, so timing tells an attacker nothing.
            for (int i = 0; i < a.Length; i++)
            {
                difference |= a[i] ^ b[i];
            }
            return difference == 0;
        }

        public static byte[] Mac(byte[] key, string purpose, params byte[][] parts)
        {
            using (HMACSHA256 mac = new HMACSHA256(key))
            {
                return mac.ComputeHash(Join(Encoding.ASCII.GetBytes(purpose), Join(parts)));
            }
        }

        public static byte[] Key(byte[] secret)
        {
            return Mac(secret, "CWMP session");
        }

        public static byte[] PackHello(byte[] nonce)
        {
            return Message(Kind.Hello, Magic, BitConverter.GetBytes(Version), nonce);
        }

        /// <summary>
        /// Whether a player starts anew. After the handshake every message is sealed, and one that looks like
        /// this by accident practically never happens.
        /// </summary>
        public static bool IsHello(byte[] message)
        {
            byte[] start = Message(Kind.Hello, Magic, BitConverter.GetBytes(Version));
            return message.Length == start.Length + NonceSize && SameBytes(Slice(message, 0, start.Length), start);
        }

        /// <summary>Returns the version; the nonce is only read when the version is ours.</summary>
        public static ushort UnpackHello(byte[] body, out byte[] nonce)
        {
            nonce = null;
            if (body.Length < Magic.Length + 2 || !SameBytes(Slice(body, 0, Magic.Length), Magic))
            {
                throw new ProtocolException("not a Cold Waters multiplayer player");
            }
            ushort version = BitConverter.ToUInt16(body, Magic.Length);
            if (version == Version)
            {
                if (body.Length != Magic.Length + 2 + NonceSize)
                {
                    throw new ProtocolException("hello message has the wrong size");
                }
                nonce = Slice(body, Magic.Length + 2, NonceSize);
            }
            return version;
        }

        /// <summary>Identity followed by a proof that its sender knows the session's secret.</summary>
        public static byte[] PackIdentity(Kind kind, Identity me, byte[] key, byte[] hostNonce, byte[] guestNonce)
        {
            byte[] name = Encoding.ASCII.GetBytes(me.Name);
            byte[] signed = Join(me.GameCode, me.GameData, new[] { (byte)name.Length }, name, Modpack.Pack(me.Packs));
            return Message(kind, signed, Mac(key, kind.ToString(), hostNonce, guestNonce, signed));
        }

        public static Identity UnpackIdentity(Kind kind, byte[] body, byte[] key, byte[] hostNonce,
            byte[] guestNonce, out bool proven)
        {
            if (body.Length < 16 + 32 + ProofSize)
            {
                throw new ProtocolException("introduction has the wrong size");
            }
            byte[] signed = Slice(body, 0, body.Length - ProofSize);
            proven = SameBytes(Mac(key, kind.ToString(), hostNonce, guestNonce, signed),
                Slice(body, signed.Length, ProofSize));
            int at = 48;
            string name = Text(signed, ref at, 1, MaxName);
            return new Identity(name, Slice(signed, 0, 16), Slice(signed, 16, 32), Modpack.Unpack(signed, at));
        }

        /// <summary>Reads a text that starts with its length, and moves on to what follows it.</summary>
        public static string Text(byte[] body, ref int at, int shortest, int longest)
        {
            int size = Slice(body, at++, 1)[0];
            if (size < shortest || size > longest)
            {
                throw new ProtocolException("a text has the wrong length");
            }
            string text = Encoding.ASCII.GetString(Slice(body, at, size));
            at += size;
            foreach (char c in text)
            {
                if (!NameCharacter(c))
                {
                    throw new ProtocolException("a text has characters that are not allowed");
                }
            }
            return text;
        }

        /// <summary>Reads a number that must lie between the limits.</summary>
        public static float Number(byte[] body, int at, float low, float high)
        {
            float value = BitConverter.ToSingle(body, at);
            // Written so that NaN, which fails every comparison, is refused too.
            if (!(value >= low && value <= high))
            {
                throw new ProtocolException("a value is out of range");
            }
            return value;
        }

        public static bool YesNo(byte[] body, int at)
        {
            if (body[at] > 1)
            {
                throw new ProtocolException("a yes or no value is neither");
            }
            return body[at] == 1;
        }

        public static string CleanName(string name)
        {
            string clean = CleanText(name, MaxName);
            return clean.Length == 0 ? "Player" : clean;
        }

        /// <summary>Leaves only characters that cannot act as markup, a path or a line break.</summary>
        public static string CleanText(string text, int longest)
        {
            StringBuilder clean = new StringBuilder();
            foreach (char c in text ?? string.Empty)
            {
                if (NameCharacter(c) && clean.Length < longest)
                {
                    clean.Append(c);
                }
            }
            return clean.ToString().Trim();
        }

        private static bool NameCharacter(char c)
        {
            return c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9'
                || c == ' ' || c == '_' || c == '-' || c == '.';
        }
    }

    /// <summary>
    /// Seals and opens messages after the handshake. The content is hidden, because it gives away where a
    /// sub is. The tag covers a counter that is never sent, so a forged, repeated, dropped or reordered
    /// message fails, and it is checked before anything else is done with the message.
    /// </summary>
    public sealed class Channel
    {
        private readonly byte[] sendKey;
        private readonly byte[] receiveKey;
        private readonly byte[] sendMask;
        private readonly byte[] receiveMask;
        private ulong sent;
        private ulong received;

        public Channel(byte[] key, byte[] hostNonce, byte[] guestNonce, bool isHost)
        {
            byte[] toHost = Wire.Mac(key, "to host", hostNonce, guestNonce);
            byte[] toGuest = Wire.Mac(key, "to guest", hostNonce, guestNonce);
            sendKey = isHost ? toGuest : toHost;
            receiveKey = isHost ? toHost : toGuest;
            byte[] maskToHost = Wire.Mac(key, "mask to host", hostNonce, guestNonce);
            byte[] maskToGuest = Wire.Mac(key, "mask to guest", hostNonce, guestNonce);
            sendMask = isHost ? maskToGuest : maskToHost;
            receiveMask = isHost ? maskToHost : maskToGuest;
        }

        public byte[] Seal(Kind kind, byte[] body)
        {
            byte[] hidden = Mask(sendMask, sent, Wire.Message(kind, body));
            return Wire.Join(hidden, Tag(sendKey, sent++, hidden));
        }

        public Kind Open(byte[] message, out byte[] body)
        {
            int size = message.Length - Wire.TagSize;
            if (size < 1)
            {
                throw new ProtocolException("message too short");
            }
            byte[] hidden = Wire.Slice(message, 0, size);
            if (!Wire.SameBytes(Tag(receiveKey, received, hidden), Wire.Slice(message, size, Wire.TagSize)))
            {
                throw new ProtocolException("message failed its authenticity check");
            }
            byte[] plain = Mask(receiveMask, received++, hidden);
            body = Wire.Slice(plain, 1, size - 1);
            return (Kind)plain[0];
        }

        private static byte[] Tag(byte[] key, ulong number, byte[] hidden)
        {
            return Wire.Slice(Wire.Mac(key, "message", BitConverter.GetBytes(number), hidden), 0, Wire.TagSize);
        }

        /// <summary>
        /// Hides or reveals: doing it twice gives back the original. Each message number is used once per key,
        /// so no two messages get the same mask.
        /// </summary>
        private static byte[] Mask(byte[] key, ulong number, byte[] data)
        {
            byte[] result = new byte[data.Length];
            byte[] mask = null;
            for (int i = 0; i < data.Length; i++)
            {
                if (i % 32 == 0)
                {
                    mask = Wire.Mac(key, "mask", BitConverter.GetBytes(number), BitConverter.GetBytes(i / 32));
                }
                result[i] = (byte)(data[i] ^ mask[i % 32]);
            }
            return result;
        }
    }
}
