using System;
using System.IO;

namespace CWMultiplayer.Setup
{
    /// <summary>
    /// Takes DotMod out of the game. DotMod replaces the game's code, and then the game cannot read other mods any more.
    /// The plain code must come from this PC: the copy an earlier version of this installer kept, or DotMod's own.
    /// </summary>
    public sealed class DotMod
    {
        public const string PlainCode = "3BA8C01323725B8700BB0732BA348E9034F78E124ADB739D78DCC8D93F1CC2BC"; // Game version 1.15g.

        private const string Assets = "ColdWaters_Data/StreamingAssets/";
        private const string Managed = "ColdWaters_Data/Managed/";
        private const string Code = Managed + "Assembly-CSharp.dll";
        private const string Library = Managed + "INIFileParser.dll"; // Only DotMod brings this one.
        private const string ModFolder = Assets + "dotmod";
        private const string Override = Assets + "override";
        private const string Disabled = Assets + "override_disabled"; // Where DotMod puts another mod when it first starts.
        private const string BackupFolder = "CWMultiplayer-Backup";
        private const string BackupCode = BackupFolder + "/Assembly-CSharp.dll";
        private const string BackupOverride = BackupFolder + "/override";
        private const string Converted = Override + "/CWMultiplayer-files.txt"; // Versions 0.15 and 0.16 wrote this list.

        private readonly GameFolder game;
        private readonly string plainCode;
        private readonly Action<string> report;

        /// <param name="plainCode">The hash of the plain game's code. The tests use a made-up one.</param>
        public DotMod(GameFolder game, string plainCode, Action<string> report)
        {
            this.game = game;
            this.plainCode = plainCode;
            this.report = report;
        }

        /// <summary>Whether DotMod is there, also when its folder or its code is gone already.</summary>
        public bool Installed { get { return File.Exists(game.At(Library)); } }

        /// <summary>Changes nothing if there is no good copy of the plain code.</summary>
        public void Remove()
        {
            string good = Array.Find(new[] { Code, BackupCode, Managed + "Assembly-CSharp.bak" }, copy => game.Hash(copy) == plainCode);
            if (good == null)
            {
                throw new SetupException("There is no good copy of the plain game code to go back to. In Steam, use Properties, "
                    + "Installed Files, Verify integrity. Then try again.");
            }
            string[] converted = ConvertedFiles();
            string kept = converted == null ? Disabled : LastBackup();
            foreach (string folder in new[] { ModFolder, kept })
            {
                if (folder != null && Directory.Exists(game.At(folder)))
                {
                    game.RefuseLinksIn(folder); // Now, because later the game would be left half changed.
                }
            }
            if (good != Code)
            {
                using (Stream code = File.OpenRead(game.At(good)))
                {
                    game.Write(Code, code);
                }
            }
            game.DeleteFolder(ModFolder);
            RestoreOverride(converted, kept);
            foreach (string name in new[] { "INIFileParser.xml", "Assembly-CSharp.bak" })
            {
                game.Delete(Managed + name);
            }
            game.Delete(BackupCode);
            game.DeleteFolderIfEmpty(BackupFolder);
            game.Delete(Library); // Last, so that this can be tried again if it stops half way.
            report("DotMod is removed, and the plain game code is back.");
        }

        /// <summary>Puts another mod back that this installer or DotMod had set aside.</summary>
        private void RestoreOverride(string[] converted, string kept)
        {
            if (kept == null || !Directory.Exists(game.At(kept)))
            {
                return;
            }
            foreach (string name in converted ?? new string[0])
            {
                game.Delete(Override + "/" + name);
                for (int slash = name.LastIndexOf('/'); slash > 0; slash = name.LastIndexOf('/', slash - 1))
                {
                    game.DeleteFolderIfEmpty(Override + "/" + name.Substring(0, slash));
                }
            }
            game.Delete(Converted);
            game.DeleteFolderIfEmpty(Override);
            if (Directory.Exists(game.At(Override)))
            {
                report("The override folder has other files in it, so your other mod stays in " + kept + ".");
                return;
            }
            game.MoveFolder(kept, Override);
            report("Your other mod is back in the override folder.");
        }

        /// <summary>The files that were made from another mod, or null if there are none. Checked before anything is deleted.</summary>
        private string[] ConvertedFiles()
        {
            if (!File.Exists(game.At(Converted)))
            {
                return null;
            }
            string[] names = Array.FindAll(Array.ConvertAll(File.ReadAllLines(game.At(Converted)), line => line.Trim()),
                line => line.Length > 0);
            foreach (string name in names)
            {
                // A part that is empty or only dots and spaces can lead to another folder.
                bool plain = Array.TrueForAll(name.Split('/', '\\'), part => part.Trim('.', ' ').Length > 0);
                if (!plain || !game.At(Override + "/" + name).StartsWith(game.At(Override) + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase))
                {
                    throw new SetupException("The list of converted files names a file in the wrong folder: " + name + ".");
                }
            }
            return names;
        }

        /// <summary>Older versions numbered these from the second one on. The last one is what was converted.</summary>
        private string LastBackup()
        {
            string last = null;
            string next = BackupOverride;
            for (int number = 2; Directory.Exists(game.At(next)); number++)
            {
                last = next;
                next = BackupOverride + "-" + number;
            }
            return last;
        }
    }
}
