using System;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace CWMultiplayer.Net
{
    /// <summary>
    /// One text that holds everything a friend needs to join without Steam: address, port, the session's
    /// random secret and a check byte that catches typing mistakes.
    /// </summary>
    public sealed class JoinCode
    {
        public const int SecretSize = 8;

        private const string Alphabet = "ABCDEFGHJKMNPQRSTVWXYZ0123456789"; // No I, L, O or U.
        private const int Bytes = 4 + 2 + SecretSize + 1;
        private const int Letters = Bytes * 8 / 5;

        public readonly IPAddress Address;
        public readonly int Port;
        public readonly byte[] Secret;

        public JoinCode(IPAddress address, int port, byte[] secret)
        {
            if (address.AddressFamily != AddressFamily.InterNetwork || port < 1 || port > 65535
                || secret.Length != SecretSize)
            {
                throw new ArgumentException("cannot be put in a join code");
            }
            Address = address;
            Port = port;
            Secret = secret;
        }

        public override string ToString()
        {
            byte[] data = Wire.Join(Address.GetAddressBytes(), new[] { (byte)(Port >> 8), (byte)Port }, Secret);
            data = Wire.Join(data, new[] { Check(data) });
            StringBuilder text = new StringBuilder();
            for (int i = 0; i < Letters; i++)
            {
                int value = 0;
                for (int bit = i * 5; bit < i * 5 + 5; bit++)
                {
                    value = value << 1 | data[bit / 8] >> (7 - bit % 8) & 1;
                }
                text.Append(i > 0 && i % 4 == 0 ? "-" : string.Empty).Append(Alphabet[value]);
            }
            return text.ToString();
        }

        public static bool TryParse(string text, out JoinCode code)
        {
            code = null;
            byte[] data = new byte[Bytes];
            int letters = 0;
            foreach (char c in text ?? string.Empty)
            {
                if (c == '-' || char.IsWhiteSpace(c))
                {
                    continue;
                }
                int value = Alphabet.IndexOf(char.ToUpperInvariant(c));
                if (value < 0 || letters == Letters)
                {
                    return false;
                }
                for (int i = 0; i < 5; i++)
                {
                    int bit = letters * 5 + i;
                    data[bit / 8] |= (byte)((value >> (4 - i) & 1) << (7 - bit % 8));
                }
                letters++;
            }
            int port = data[4] << 8 | data[5];
            bool onePc = data[0] != 0 && data[0] < 224; // Not a group of PCs, or all of them.
            if (letters != Letters || port == 0 || !onePc || data[Bytes - 1] != Check(Wire.Slice(data, 0, Bytes - 1)))
            {
                return false;
            }
            code = new JoinCode(new IPAddress(Wire.Slice(data, 0, 4)), port, Wire.Slice(data, 6, SecretSize));
            return true;
        }

        private static byte Check(byte[] data)
        {
            using (SHA256Managed hash = new SHA256Managed())
            {
                return hash.ComputeHash(data)[0];
            }
        }
    }
}
