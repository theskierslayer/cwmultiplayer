using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace CWMultiplayer.Setup
{
    /// <summary>
    /// The multiplayer mod and BepInEx, the program that loads it. Both are inside the installer. A BepInEx that
    /// the player already had for other mods is used as it is and never removed.
    /// </summary>
    public sealed class ModFiles
    {
        private const string PluginFolder = "BepInEx/plugins/CWMultiplayer";
        private const string Loader = "BepInEx/core/BepInEx.dll";
        private const string Settings = "BepInEx/config/BepInEx.cfg";
        private const string Mark = PluginFolder + "/loader-installed-by-cwmultiplayer.txt";
        private const string Readme = "CWMultiplayer-README.txt";

        // What the test versions before 0.12.0 left behind.
        private const string OldPlugin = PluginFolder + "/CWMultiplayer.Probe.dll";
        private const string OldSettings = "BepInEx/config/theskierslayer.cwmultiplayer.probe.cfg";
        private const string NewSettings = "BepInEx/config/theskierslayer.cwmultiplayer.cfg";
        private const string OldTools = "CWMultiplayer-Tools";
        private static readonly string[] OldScripts = { "dotmod.ps1", "Install DotMod.bat", "Remove DotMod.bat" };

        private readonly GameFolder game;
        private readonly Stream payload;
        private readonly bool logging;
        private readonly Action<string> report;

        /// <param name="payload">A zip with the files as they lie in the game folder.</param>
        /// <param name="logging">Whether BepInEx should write its log file.</param>
        public ModFiles(GameFolder game, Stream payload, bool logging, Action<string> report)
        {
            this.game = game;
            this.payload = payload;
            this.logging = logging;
            this.report = report;
        }

        public void Install()
        {
            bool hadLoader = File.Exists(game.At(Loader));
            bool ours = !hadLoader || File.Exists(game.At(Mark)) || File.Exists(game.At(OldPlugin));
            if (!hadLoader && File.Exists(game.At("winhttp.dll")))
            {
                throw new SetupException("Another mod loader is installed (winhttp.dll in the game folder). Remove it first.");
            }
            using (ZipArchive archive = new ZipArchive(payload, ZipArchiveMode.Read, true))
            {
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    game.At(entry.FullName); // Checks every path before the first file is written.
                }
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    if (entry.Name.Length > 0 && (ours || IsPlugin(entry.FullName)))
                    {
                        using (Stream content = entry.Open())
                        {
                            game.Write(entry.FullName, content);
                        }
                    }
                }
            }
            if (ours)
            {
                WriteText(Mark, "The installer uses this file to know that it may remove BepInEx again.");
                ChangeSettings();
            }
            else
            {
                report("Your own BepInEx stays as it is.");
            }
            CleanOldVersion();
            report("The multiplayer mod is installed.");
        }

        public void Remove()
        {
            bool ours = File.Exists(game.At(Mark)) || File.Exists(game.At(OldPlugin));
            game.DeleteFolder(PluginFolder);
            game.Delete(NewSettings);
            game.Delete(OldSettings);
            game.Delete(Readme);
            CleanOldVersion();
            if (!ours)
            {
                report("The multiplayer mod is removed. BepInEx was there before, so it stays.");
                return;
            }
            if (HasContent("BepInEx/plugins") || HasContent("BepInEx/patchers"))
            {
                report("The multiplayer mod is removed. BepInEx stays, because other mods use it.");
                return;
            }
            game.DeleteFolder("BepInEx");
            using (ZipArchive archive = new ZipArchive(payload, ZipArchiveMode.Read, true))
            {
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    if (entry.Name.Length > 0 && entry.FullName.IndexOf('/') < 0)
                    {
                        game.Delete(entry.FullName); // The loader's files next to the game.
                    }
                }
            }
            report("The multiplayer mod is removed.");
        }

        private static bool IsPlugin(string name)
        {
            return name == Readme || name.StartsWith(PluginFolder + "/", StringComparison.Ordinal);
        }

        private bool HasContent(string folder)
        {
            string path = game.At(folder);
            return Directory.Exists(path) && Directory.GetFiles(path, "*", SearchOption.AllDirectories).Length > 0;
        }

        private void CleanOldVersion()
        {
            game.Delete(OldPlugin);
            if (File.Exists(game.At(OldSettings)))
            {
                if (File.Exists(game.At(NewSettings)))
                {
                    game.Delete(OldSettings);
                }
                else
                {
                    File.Move(game.At(OldSettings), game.At(NewSettings)); // Keeps the player's campaign.
                }
            }
            foreach (string script in OldScripts)
            {
                game.Delete(OldTools + "/" + script);
            }
            game.DeleteFolderIfEmpty(OldTools);
        }

        private void ChangeSettings()
        {
            string path = game.At(Settings);
            List<string> lines = new List<string>(File.Exists(path) ? File.ReadAllLines(path) : new string[0]);
            // This game starts its code earlier than BepInEx expects, so it has to be told where to hook in.
            Set(lines, "Preloader.Entrypoint", "Assembly", "UnityEngine.dll");
            Set(lines, "Preloader.Entrypoint", "Type", "MonoBehaviour");
            Set(lines, "Preloader.Entrypoint", "Method", ".cctor");
            Set(lines, "Logging.Console", "Enabled", "false");
            Set(lines, "Logging.Disk", "Enabled", logging ? "true" : "false");
            // A few lines at startup still go to the game's own output_log.txt. BepInEx has no setting for those.
            Set(lines, "Logging.Console", "LogLevels", logging ? "Fatal, Error, Warning, Message, Info" : "None");
            Set(lines, "Logging", "UnityLogListening", logging ? "true" : "false");
            Set(lines, "Harmony.Logger", "LogChannels", logging ? "Warn, Error" : "None");
            if (logging)
            {
                Set(lines, "Logging.Disk", "LogLevels", "All");
            }
            else
            {
                game.Delete("BepInEx/LogOutput.log");
            }
            WriteText(Settings, string.Join("\r\n", lines.ToArray()));
        }

        /// <summary>Changes one value of a settings file and leaves the rest as it is.</summary>
        public static void Set(List<string> lines, string section, string key, string value)
        {
            int at = lines.FindIndex(line => line.Trim() == "[" + section + "]");
            if (at < 0)
            {
                lines.Add(string.Empty);
                lines.Add("[" + section + "]");
                at = lines.Count - 1;
            }
            for (int i = at + 1; i < lines.Count && !lines[i].TrimStart().StartsWith("[", StringComparison.Ordinal); i++)
            {
                if (lines[i].Split('=')[0].Trim() == key && !lines[i].TrimStart().StartsWith("#", StringComparison.Ordinal))
                {
                    lines[i] = key + " = " + value;
                    return;
                }
            }
            lines.Insert(at + 1, key + " = " + value);
        }

        private void WriteText(string name, string text)
        {
            using (MemoryStream content = new MemoryStream(new System.Text.UTF8Encoding(false).GetBytes(text + "\r\n")))
            {
                game.Write(name, content);
            }
        }
    }
}
