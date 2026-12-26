using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace CWMultiplayer.Net
{
    /// <summary>One hash over the text files that change how a fight plays out, so both players must match.</summary>
    public static class GameFiles
    {
        // Only names that start like this count. Languages, sounds, pictures and key bindings may differ.
        private static readonly string[] Relevant =
        {
            "vessels", "ships", "weapons", "sensors", "subsystems", "aircraft", "missions", "single",
            "environment", "terrain",
        };

        // The folders the game and DotMod read. Anything else counts as one more modpack.
        private static readonly string[] Folders = { "default", "dotmod", "override", "priority" };
        private const string OtherFolders = "other";

        // The installer writes this list of the files that it made from another mod.
        private const string Converted = "override/CWMultiplayer-files.txt";

        public static byte[] Hash(string streamingAssets)
        {
            Modpack[] packs;
            return Hash(streamingAssets, out packs);
        }

        /// <param name="packs">The same files again, but one hash for each modpack, to tell players what differs.</param>
        public static byte[] Hash(string streamingAssets, out Modpack[] packs)
        {
            List<string> files = new List<string>();
            foreach (string folder in Directory.GetDirectories(streamingAssets))
            {
                foreach (string file in Directory.GetFiles(folder, "*.txt"))
                {
                    AddIfRelevant(files, file);
                }
                foreach (string inner in Directory.GetDirectories(folder))
                {
                    foreach (string file in Directory.GetFiles(inner, "*.txt", SearchOption.AllDirectories))
                    {
                        if (IsRelevant(inner))
                        {
                            files.Add(file);
                        }
                    }
                }
            }
            SortedDictionary<string, string> byName = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (string file in files)
            {
                byName[file.Substring(streamingAssets.Length).Replace('\\', '/').ToLowerInvariant()] = file;
            }
            HashSet<string> converted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (File.Exists(Path.Combine(streamingAssets, Converted)))
            {
                foreach (string line in File.ReadAllLines(Path.Combine(streamingAssets, Converted)))
                {
                    converted.Add("/override/" + line.Trim());
                }
            }
            SortedDictionary<string, MemoryStream> lists = new SortedDictionary<string, MemoryStream>(StringComparer.Ordinal);
            Dictionary<string, int> ships = new Dictionary<string, int>();
            using (SHA256Managed total = new SHA256Managed())
            using (SHA256Managed one = new SHA256Managed())
            using (MemoryStream list = new MemoryStream())
            {
                foreach (KeyValuePair<string, string> entry in byName)
                {
                    byte[] name = Encoding.UTF8.GetBytes(entry.Key + "\n");
                    byte[] hash = one.ComputeHash(WithoutReturns(File.ReadAllBytes(entry.Value)));
                    // Converted files get a folder of their own, because a player can have others in override too.
                    string folder = converted.Contains(entry.Key) ? string.Empty : entry.Key.Split('/')[1];
                    if (folder.Length > 0 && Array.IndexOf(Folders, folder) < 0)
                    {
                        folder = OtherFolders;
                    }
                    if (!lists.ContainsKey(folder))
                    {
                        lists[folder] = new MemoryStream();
                        ships[folder] = 0;
                    }
                    foreach (MemoryStream to in new[] { list, lists[folder] })
                    {
                        to.Write(name, 0, name.Length);
                        to.Write(hash, 0, hash.Length);
                    }
                    if (entry.Key.Contains("/vessels/") && !Path.GetFileName(entry.Key).StartsWith("_", StringComparison.Ordinal))
                    {
                        ships[folder]++;
                    }
                }
                List<Modpack> found = new List<Modpack>();
                foreach (KeyValuePair<string, MemoryStream> part in lists)
                {
                    found.Add(new Modpack
                    {
                        Name = PackName(part.Key),
                        Detail = Detail(streamingAssets, part.Key, ships[part.Key]),
                        Hash = Wire.Slice(one.ComputeHash(part.Value.ToArray()), 0, Modpack.HashSize),
                    });
                }
                packs = found.ToArray();
                return total.ComputeHash(list.ToArray());
            }
        }

        private static string PackName(string folder)
        {
            switch (folder)
            {
                case "": return "Converted submarines";
                case "default": return "Cold Waters itself";
                case "dotmod": return "DotMod";
                case OtherFolders: return "Other mod folders";
                default: return "Mod in " + folder;
            }
        }

        /// <summary>The version that a mod gives itself, or else how many ships and subs it has.</summary>
        private static string Detail(string streamingAssets, string folder, int ships)
        {
            string config = Path.Combine(Path.Combine(streamingAssets, folder), "config.txt");
            if (folder.Length > 0 && File.Exists(config))
            {
                foreach (string line in File.ReadAllLines(config))
                {
                    if (line.StartsWith("ModVersion=", StringComparison.Ordinal))
                    {
                        return Wire.CleanText(line.Substring("ModVersion=".Length).Replace("Dot Mod ", ""), Modpack.MaxText);
                    }
                }
            }
            return folder == "default" || ships == 0 ? string.Empty : ships + (ships == 1 ? " ship or sub" : " ships and subs");
        }

        private static void AddIfRelevant(List<string> files, string file)
        {
            if (IsRelevant(file))
            {
                files.Add(file);
            }
        }

        private static bool IsRelevant(string path)
        {
            string name = Path.GetFileName(path).ToLowerInvariant();
            foreach (string start in Relevant)
            {
                if (name.StartsWith(start, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        // Download tools differ in the line endings they write.
        private static byte[] WithoutReturns(byte[] text)
        {
            return Array.FindAll(text, b => b != (byte)'\r');
        }
    }
}
