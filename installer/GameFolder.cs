using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace CWMultiplayer.Setup
{
    /// <summary>A reason to stop, as a sentence for the player.</summary>
    public sealed class SetupException : Exception
    {
        public SetupException(string message) : base(message) { }
    }

    /// <summary>The Cold Waters folder. Every file that is written or deleted goes through here.</summary>
    public sealed class GameFolder
    {
        private const string FolderName = "Cold Waters";
        private const string Program = "ColdWaters.exe";

        public readonly string Root;

        public GameFolder(string path)
        {
            Root = Path.GetFullPath(path);
            if (!IsGame(Root))
            {
                throw new SetupException("Cold Waters is not in this folder. Choose the folder that has ColdWaters.exe in it. "
                    + "In Steam: right-click the game, Manage, Browse local files.");
            }
        }

        public static bool IsGame(string path)
        {
            return File.Exists(Path.Combine(path, Program)) && Directory.Exists(Path.Combine(path, "ColdWaters_Data"));
        }

        /// <summary>Looks in every Steam library of this PC. Returns an empty string if the game is in none.</summary>
        public static string Find()
        {
            foreach (string steam in SteamFolders())
            {
                string list = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
                List<string> libraries = new List<string> { steam };
                try
                {
                    libraries.AddRange(File.Exists(list) ? Libraries(File.ReadAllText(list)) : new List<string>());
                    foreach (string library in libraries)
                    {
                        string game = Path.Combine(library, "steamapps", "common", FolderName);
                        if (IsGame(game))
                        {
                            return Path.GetFullPath(game);
                        }
                    }
                }
                catch (Exception e)
                {
                    if (!(e is IOException || e is UnauthorizedAccessException || e is ArgumentException))
                    {
                        throw;
                    }
                }
            }
            return string.Empty;
        }

        /// <summary>The folders named in Steam's own list of libraries.</summary>
        public static List<string> Libraries(string text)
        {
            List<string> found = new List<string>();
            foreach (Match match in Regex.Matches(text, "\"(?:path|\\d+)\"\\s+\"([^\"]*[\\\\/][^\"]*)\""))
            {
                found.Add(match.Groups[1].Value.Replace("\\\\", "\\"));
            }
            return found;
        }

        private static IEnumerable<string> SteamFolders()
        {
            foreach (string[] place in new[]
            {
                new[] { @"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath" },
                new[] { @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath" },
                new[] { @"HKEY_LOCAL_MACHINE\SOFTWARE\Valve\Steam", "InstallPath" },
            })
            {
                string path = Registry.GetValue(place[0], place[1], null) as string;
                if (!string.IsNullOrEmpty(path))
                {
                    yield return path;
                }
            }
        }

        /// <summary>The full path of a file in the game folder. Refuses anything that would be outside it.</summary>
        public string At(string name)
        {
            string path = Path.GetFullPath(Path.Combine(Root, name.Replace('\\', '/').Replace('/', Path.DirectorySeparatorChar)));
            if (!path.StartsWith(Root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase))
            {
                throw new SetupException("A file wants to be outside the game folder: " + name + ".");
            }
            return path;
        }

        /// <summary>SHA-256 of a file, or an empty string if there is none.</summary>
        public string Hash(string name)
        {
            string path = At(name);
            if (!File.Exists(path))
            {
                return string.Empty;
            }
            using (Stream stream = File.OpenRead(path))
            {
                return Hash(stream);
            }
        }

        public static string Hash(Stream stream)
        {
            using (SHA256 sha = SHA256.Create())
            {
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", string.Empty);
            }
        }

        /// <summary>Writes a whole file or nothing, so that a full disk cannot leave half a file behind.</summary>
        public void Write(string name, Stream content)
        {
            string path = At(name);
            RefuseLinks(path);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string part = path + ".cwmp-new";
            try
            {
                File.Delete(part); // Left over, or a link that would send the content to another place.
                using (Stream file = new FileStream(part, FileMode.CreateNew))
                {
                    content.CopyTo(file);
                }
                if (File.Exists(path))
                {
                    File.SetAttributes(path, FileAttributes.Normal);
                    File.Delete(path);
                }
                File.Move(part, path);
            }
            finally
            {
                File.Delete(part);
            }
        }

        public void Delete(string name)
        {
            string path = At(name);
            if (File.Exists(path))
            {
                RefuseLinks(path);
                File.SetAttributes(path, FileAttributes.Normal);
                File.Delete(path);
            }
        }

        /// <summary>Deletes a folder with everything in it, but never follows a link to another folder.</summary>
        public void DeleteFolder(string name)
        {
            string path = At(name);
            if (!Directory.Exists(path))
            {
                return;
            }
            RefuseLinks(path);
            RefuseLinksInside(new DirectoryInfo(path));
            Directory.Delete(path, true);
        }

        public void DeleteFolderIfEmpty(string name)
        {
            string path = At(name.TrimEnd('/'));
            if (Directory.Exists(path) && Directory.GetFileSystemEntries(path).Length == 0)
            {
                RefuseLinks(path);
                Directory.Delete(path);
            }
        }

        /// <summary>Moves a folder to a new name, which must not exist yet.</summary>
        public void MoveFolder(string from, string to)
        {
            RefuseLinksIn(from);
            string target = At(to.TrimEnd('/'));
            RefuseLinks(target);
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            Directory.Move(At(from.TrimEnd('/')), target);
        }

        /// <summary>Stops if this folder, or anything in it, is a link to another place.</summary>
        public void RefuseLinksIn(string name)
        {
            string path = At(name.TrimEnd('/'));
            RefuseLinks(path);
            RefuseLinksInside(new DirectoryInfo(path));
        }

        private void RefuseLinks(string path)
        {
            // The game folder itself may be reached through a link: the player chose it.
            for (string at = path; at.Length > Root.TrimEnd(Path.DirectorySeparatorChar).Length; at = Path.GetDirectoryName(at))
            {
                if ((Directory.Exists(at) || File.Exists(at)) && (File.GetAttributes(at) & FileAttributes.ReparsePoint) != 0)
                {
                    throw new SetupException(at + " is a link to another place. Remove the link yourself, then try again.");
                }
            }
        }

        private static void RefuseLinksInside(DirectoryInfo folder)
        {
            foreach (FileSystemInfo entry in folder.GetFileSystemInfos())
            {
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    throw new SetupException(entry.FullName + " is a link to another place. Remove the link yourself, then try again.");
                }
                DirectoryInfo inner = entry as DirectoryInfo;
                if (inner != null)
                {
                    RefuseLinksInside(inner);
                }
            }
        }
    }
}
