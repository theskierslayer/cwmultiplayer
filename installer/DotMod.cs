using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text.RegularExpressions;

namespace CWMultiplayer.Setup
{
    /// <summary>
    /// DotMod, downloaded from its own GitHub page. The version is fixed, and every program file in the download
    /// must be one that was checked by hand. The plain game code is kept, so that DotMod can be removed again.
    /// </summary>
    public sealed class DotMod
    {
        /// <summary>The version to install. The tests use a small made-up one.</summary>
        public sealed class Release
        {
            public string Url;
            public string Prefix;
            public int Files;
            public string PlainHash;
            public Dictionary<string, string> CodeFiles; // The only files in the download that can run code.
        }

        // DotMod 0.4c with its corrected code file.
        private const string Commit = "56571e8838d02ca51ca94292c63eed3a77c1053f";

        public static readonly Release Current = new Release
        {
            Url = "https://codeload.github.com/DotModGroup/ColdWaters-DotMod/zip/" + Commit,
            Prefix = "ColdWaters-DotMod-" + Commit + "/ColdWaters_Data/",
            Files = 6360,
            PlainHash = "3BA8C01323725B8700BB0732BA348E9034F78E124ADB739D78DCC8D93F1CC2BC", // Game version 1.15g.
            CodeFiles = new Dictionary<string, string>
            {
                { CodeName, "FCBED6E160370CA549ABA1752C23948CCE21198BABFF72BADB8B6384D367B561" },
                { "Managed/INIFileParser.dll", "F81BA0DD987D46A67B1879EF4EE11C14F32940FF211EACE347A68E42BF272554" },
            },
        };

        private const string Data = "ColdWaters_Data/";
        public const string CodeName = "Managed/Assembly-CSharp.dll";
        private const string BackupFolder = "CWMultiplayer-Backup";
        private const string Backup = BackupFolder + "/Assembly-CSharp.dll";
        private const string Download = BackupFolder + "/dotmod-download.zip";
        private const string ModFolder = Data + "StreamingAssets/dotmod";
        private const long NeededBytes = 3L * 1024 * 1024 * 1024;
        private const long MostBytes = 2L * 1024 * 1024 * 1024;
        private const int Megabytes = 710; // GitHub does not say how large the download is.
        private const int Attempts = 3;

        private static readonly Regex Runs = new Regex(@"\.(dll|exe|com|scr|bat|cmd|ps1|vbs|js|msi|lnk|hta)$", RegexOptions.IgnoreCase);

        private readonly GameFolder game;
        private readonly Release release;
        private readonly Action<string> report;
        private readonly Action<int> progress;

        /// <param name="progress">Told how much is done, from 0 to 100.</param>
        public DotMod(GameFolder game, Release release, Action<string> report, Action<int> progress)
        {
            this.game = game;
            this.release = release;
            this.report = report;
            this.progress = progress;
        }

        public bool Installed { get { return game.Hash(Data + CodeName) == release.CodeFiles[CodeName]; } }

        public bool CanRemove { get { return Installed && game.Hash(Backup) == release.PlainHash; } }

        public void Install()
        {
            if (Installed && Directory.Exists(game.At(ModFolder)))
            {
                report("DotMod is already installed.");
                return;
            }
            if (game.Hash(Data + CodeName) == release.PlainHash)
            {
                using (Stream code = File.OpenRead(game.At(Data + CodeName)))
                {
                    game.Write(Backup, code);
                }
            }
            else if (!Installed)
            {
                throw new SetupException("Your game code is not the plain version 1.15g, so another mod may have changed it. "
                    + "In Steam, use Properties, Installed Files, Verify integrity. Then try again.");
            }
            if (game.Hash(Backup) != release.PlainHash)
            {
                throw new SetupException("There is no good copy of the plain game code to go back to. "
                    + "In Steam, use Properties, Installed Files, Verify integrity. Then try again.");
            }
            try
            {
                Fetch();
                using (Stream file = File.OpenRead(game.At(Download)))
                {
                    Expand(file);
                }
            }
            finally
            {
                game.Delete(Download);
            }
            report("DotMod is installed.");
        }

        public void Remove()
        {
            if (!CanRemove)
            {
                throw new SetupException("DotMod cannot be removed from here. In Steam, use Properties, Installed Files, Verify integrity.");
            }
            using (Stream code = File.OpenRead(game.At(Backup)))
            {
                game.Write(Data + CodeName, code);
            }
            foreach (string name in new[] { "INIFileParser.dll", "INIFileParser.xml", "Assembly-CSharp.bak" })
            {
                game.Delete(Data + "Managed/" + name);
            }
            game.DeleteFolder(ModFolder);
            game.Delete(Backup);
            game.DeleteFolderIfEmpty(BackupFolder);
            report("DotMod is removed, and the plain game is back.");
        }

        private void Fetch()
        {
            if (new DriveInfo(Path.GetPathRoot(game.Root)).AvailableFreeSpace < NeededBytes)
            {
                throw new SetupException("There is not enough free space. DotMod needs about 3 GB while it is being installed.");
            }
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    report("Downloading DotMod from its GitHub page, about " + Megabytes + " MB.");
                    FetchOnce();
                    return;
                }
                catch (WebException e)
                {
                    if (attempt == Attempts)
                    {
                        throw new SetupException("The DotMod download failed: " + e.Message + " Check your connection and try again.");
                    }
                    report("The download was interrupted. Starting it again.");
                }
            }
        }

        private void FetchOnce()
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; // TLS 1.2, which old Windows settings leave out.
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(release.Url);
            request.UserAgent = "Mozilla/5.0";
            request.ReadWriteTimeout = 60000;
            using (WebResponse response = request.GetResponse())
            using (Stream from = response.GetResponseStream())
            using (Stream to = File.Create(game.At(Download)))
            {
                if (response.ResponseUri.Scheme != "https")
                {
                    throw new SetupException("The DotMod download was sent to an address that is not secure.");
                }
                byte[] buffer = new byte[1 << 16];
                long done = 0;
                int count;
                while ((count = Read(from, buffer)) > 0)
                {
                    to.Write(buffer, 0, count);
                    done += count;
                    if (done > MostBytes)
                    {
                        throw new SetupException("The DotMod download is much larger than it should be.");
                    }
                    progress((int)Math.Min(60, 60 * done / (Megabytes * 1000000L)));
                }
            }
        }

        private static int Read(Stream from, byte[] buffer)
        {
            try
            {
                return from.Read(buffer, 0, buffer.Length);
            }
            catch (IOException e)
            {
                throw new WebException(e.Message, e); // The connection, not the disk.
            }
        }

        /// <summary>Checks the whole download before the first file is written, then writes the game code last.</summary>
        public void Expand(Stream zip)
        {
            using (ZipArchive archive = OpenZip(zip))
            {
                List<ZipArchiveEntry> entries = new List<ZipArchiveEntry>();
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    if (entry.FullName.StartsWith(release.Prefix, StringComparison.Ordinal) && entry.Name.Length > 0)
                    {
                        entries.Add(entry);
                    }
                }
                if (entries.Count != release.Files)
                {
                    throw new SetupException("The DotMod download has " + entries.Count + " files instead of " + release.Files
                        + ". Nothing was changed.");
                }
                int code = -1;
                for (int i = 0; i < entries.Count; i++)
                {
                    string name = entries[i].FullName.Substring(release.Prefix.Length);
                    Check(entries[i], name);
                    code = name == CodeName ? i : code;
                }
                if (code < 0)
                {
                    throw new SetupException("The DotMod download has no game code. Nothing was changed.");
                }
                // The code goes last, so that the plain game still works if this stops half way.
                ZipArchiveEntry last = entries[code];
                entries.RemoveAt(code);
                entries.Add(last);
                report("Installing " + entries.Count + " DotMod files.");
                for (int i = 0; i < entries.Count; i++)
                {
                    using (Stream content = entries[i].Open())
                    {
                        game.Write(Data + entries[i].FullName.Substring(release.Prefix.Length), content);
                    }
                    progress(60 + 40 * i / entries.Count);
                }
            }
        }

        private void Check(ZipArchiveEntry entry, string name)
        {
            string path = game.At(Data + name);
            if (!path.StartsWith(game.At("ColdWaters_Data") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                throw new SetupException("The DotMod download has a file for the wrong folder: " + name + ". Nothing was changed.");
            }
            string expected;
            bool known = release.CodeFiles.TryGetValue(name, out expected);
            if (!known && !CanRun(name))
            {
                return;
            }
            using (Stream content = entry.Open())
            {
                if (!known || GameFolder.Hash(content) != expected)
                {
                    throw new SetupException("The DotMod download has a program file that is not the checked one: " + name
                        + ". Nothing was changed.");
                }
            }
        }

        /// <summary>
        /// Looks at every part of the path. Windows drops dots and spaces at the end of a name and resolves "." and
        /// "..", so "x.dll.", "x.dll/." and "x.dll/a/.." would all become a program.
        /// </summary>
        private static bool CanRun(string name)
        {
            foreach (string part in name.Split('/', '\\'))
            {
                string plain = part.TrimEnd('.', ' ');
                if (plain.Length == 0 || plain.IndexOf(':') >= 0 || Runs.IsMatch(plain))
                {
                    return true;
                }
            }
            return false;
        }

        private static ZipArchive OpenZip(Stream zip)
        {
            try
            {
                return new ZipArchive(zip, ZipArchiveMode.Read, true);
            }
            catch (InvalidDataException)
            {
                throw new SetupException("The DotMod download is damaged. Try again.");
            }
        }
    }
}
