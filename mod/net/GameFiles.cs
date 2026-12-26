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

        public static byte[] Hash(string streamingAssets)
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
            using (SHA256Managed total = new SHA256Managed())
            using (SHA256Managed one = new SHA256Managed())
            using (MemoryStream list = new MemoryStream())
            {
                foreach (KeyValuePair<string, string> entry in byName)
                {
                    byte[] name = Encoding.UTF8.GetBytes(entry.Key + "\n");
                    list.Write(name, 0, name.Length);
                    list.Write(one.ComputeHash(WithoutReturns(File.ReadAllBytes(entry.Value))), 0, 32);
                }
                return total.ComputeHash(list.ToArray());
            }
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
