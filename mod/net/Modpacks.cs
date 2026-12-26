using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace CWMultiplayer.Net
{
    /// <summary>One part of the game's data that a player can have or lack, such as DotMod.</summary>
    public struct Modpack
    {
        public const int MaxText = 24;
        public const int HashSize = 8; // Only tells packs apart. GameFiles.Hash decides whether two players match.
        public const int MaxPacks = 6; // As many as fit in one message.

        public string Name;
        public string Detail; // Its version, or how much is in it. Can be empty.
        public byte[] Hash;

        public override string ToString()
        {
            return Detail.Length == 0 ? Name : Name + " (" + Detail + ")";
        }

        public static byte[] Pack(Modpack[] packs)
        {
            using (MemoryStream stream = new MemoryStream())
            {
                int count = Math.Min(packs.Length, MaxPacks);
                stream.WriteByte((byte)count);
                for (int i = 0; i < count; i++)
                {
                    foreach (string text in new[] { packs[i].Name, packs[i].Detail })
                    {
                        byte[] bytes = Encoding.ASCII.GetBytes(Wire.CleanText(text, MaxText));
                        stream.WriteByte((byte)bytes.Length);
                        stream.Write(bytes, 0, bytes.Length);
                    }
                    stream.Write(packs[i].Hash, 0, HashSize);
                }
                return stream.ToArray();
            }
        }

        /// <summary>Reads the packs from a place in a message up to its end.</summary>
        public static Modpack[] Unpack(byte[] body, int at)
        {
            Modpack[] packs = new Modpack[Wire.Slice(body, at++, 1)[0]];
            if (packs.Length > MaxPacks)
            {
                throw new ProtocolException("too many modpacks");
            }
            for (int i = 0; i < packs.Length; i++)
            {
                packs[i].Name = Wire.Text(body, ref at, 1, MaxText);
                packs[i].Detail = Wire.Text(body, ref at, 0, MaxText);
                packs[i].Hash = Wire.Slice(body, at, HashSize);
                at += HashSize;
            }
            if (at != body.Length)
            {
                throw new ProtocolException("the list of modpacks has the wrong size");
            }
            return packs;
        }

        /// <summary>Says in sentences for the player what differs, or returns nothing if the lists are the same.</summary>
        public static string Compare(Modpack[] mine, Modpack[] theirs, string friend)
        {
            List<string> missing = new List<string>();
            List<string> extra = new List<string>();
            List<string> different = new List<string>();
            foreach (Modpack their in theirs)
            {
                int at = Array.FindIndex(mine, pack => pack.Name == their.Name);
                if (at < 0)
                {
                    missing.Add(their.ToString());
                }
                else if (!Wire.SameBytes(mine[at].Hash, their.Hash))
                {
                    different.Add(their.Name + (mine[at].Detail == their.Detail ? " (some files are not the same)"
                        : " (you: " + Known(mine[at].Detail) + ", " + friend + ": " + Known(their.Detail) + ")"));
                }
            }
            foreach (Modpack my in mine)
            {
                if (!Array.Exists(theirs, pack => pack.Name == my.Name))
                {
                    extra.Add(my.ToString());
                }
            }
            return Sentence(" You are missing: ", missing) + Sentence(" " + friend + " is missing: ", extra)
                + Sentence(" Different: ", different);
        }

        private static string Known(string detail)
        {
            return detail.Length == 0 ? "unknown" : detail;
        }

        private static string Sentence(string start, List<string> packs)
        {
            return packs.Count == 0 ? string.Empty : start + string.Join(", ", packs.ToArray()) + ".";
        }
    }
}
