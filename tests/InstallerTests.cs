using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using CWMultiplayer.Setup;

/// <summary>Tests the installer against small made-up game folders and downloads.</summary>
internal static class InstallerTests
{
    private const string Plain = "plain game code";
    private const string Changed = "DotMod game code";
    private const string Code = "ColdWaters_Data/Managed/Assembly-CSharp.dll";
    private const string Plugin = "BepInEx/plugins/CWMultiplayer/CWMultiplayer.dll";

    private static readonly List<string> Said = new List<string>();
    private static string root;
    private static GameFolder game;

    private static int Main()
    {
        int failed = 0;
        foreach (Action test in new Action[]
        {
            InstallsAndRemoves, ReplacesOldVersion, KeepsForeignLoader, KeepsOtherMods, RefusesUnknownLoader, Settings,
            RemovesDotMod, RemovesHalfDotMod, RemovesDotModAgain, RestoresOtherMod, ConvertedPaths, NeedsPlainCode, Paths, Links, SteamLibraries,
        })
        {
            root = Path.Combine(Path.GetTempPath(), "cwmp-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            Said.Clear();
            try
            {
                Put("ColdWaters.exe", "game");
                Put(Code, Plain);
                game = new GameFolder(root);
                test();
                Console.WriteLine("ok      " + test.Method.Name);
            }
            catch (Exception e)
            {
                failed++;
                Console.WriteLine("FAILED  " + test.Method.Name + ": " + e);
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }
        Console.WriteLine(failed == 0 ? "ALL OK" : failed + " FAILED");
        return failed;
    }

    private static void InstallsAndRemoves()
    {
        string before = Listing();
        Mod(true).Install();
        Check(Text(Plugin) == "new mod" && Text("winhttp.dll") == "loader", "files are there");
        Check(Text("BepInEx/config/BepInEx.cfg").Contains("Type = MonoBehaviour"), "entry point is set");
        string loud = Text("BepInEx/config/BepInEx.cfg");
        Mod(false).Install(); // Again, as an update to the public version.
        Check(Text("BepInEx/config/BepInEx.cfg").Split('\n').Length == loud.Split('\n').Length
            && Text("BepInEx/config/BepInEx.cfg").Contains("LogLevels = None"), "the public version is quiet");
        Check(Text("BepInEx/config/BepInEx.cfg").Contains("[Logging.Disk]\r\nLogLevels = All\r\nEnabled = false"), "log is off");
        Put("BepInEx/LogOutput.log", "log");
        Put("BepInEx/config/theskierslayer.cwmultiplayer.cfg", "campaign");
        Mod(true).Remove();
        Check(Listing() == before, "the folder is as before: " + Listing());
    }

    private static void ReplacesOldVersion()
    {
        Put("BepInEx/core/BepInEx.dll", "old core");
        Put("BepInEx/plugins/CWMultiplayer/CWMultiplayer.Probe.dll", "old mod");
        Put("BepInEx/config/theskierslayer.cwmultiplayer.probe.cfg", "campaign");
        Put("CWMultiplayer-Tools/dotmod.ps1", "script");
        Mod(true).Install();
        Check(!Has("BepInEx/plugins/CWMultiplayer/CWMultiplayer.Probe.dll") && !Directory.Exists(game.At("CWMultiplayer-Tools")),
            "old files are gone");
        Check(Text("BepInEx/config/theskierslayer.cwmultiplayer.cfg") == "campaign", "the campaign is kept");
        Check(Text("BepInEx/core/BepInEx.dll") == "core", "the loader is updated");
    }

    private static void KeepsForeignLoader()
    {
        Put("BepInEx/core/BepInEx.dll", "their core");
        Put("winhttp.dll", "their loader");
        Directory.CreateDirectory(game.At("BepInEx/plugins")); // BepInEx makes this one itself.
        string before = Listing();
        for (int i = 0; i < 2; i++)
        {
            Mod(true).Install();
            Check(Text("BepInEx/core/BepInEx.dll") == "their core" && Text("winhttp.dll") == "their loader", "not touched");
            Check(!Has("BepInEx/config/BepInEx.cfg") && Text(Plugin) == "new mod", "only the mod is added");
        }
        Mod(true).Remove();
        Check(Listing() == before, "as before: " + Listing());
    }

    private static void KeepsOtherMods()
    {
        Mod(true).Install();
        Put("BepInEx/plugins/Other/Other.dll", "other");
        Mod(true).Remove();
        Check(!Has(Plugin) && Has("BepInEx/plugins/Other/Other.dll") && Has("winhttp.dll"), "the other mod still works");
    }

    private static void RefusesUnknownLoader()
    {
        Put("winhttp.dll", "something else");
        string before = Listing();
        Refused(() => Mod(true).Install(), "Another mod loader");
        Check(Listing() == before && Text("winhttp.dll") == "something else", "nothing changed");
    }

    private static void Settings()
    {
        List<string> lines = new List<string> { "[A]", "# Key = 1", "Key = 1", "[B]", "Key = 2" };
        ModFiles.Set(lines, "A", "Key", "5");
        ModFiles.Set(lines, "B", "Other", "6");
        ModFiles.Set(lines, "C", "Key", "7");
        Check(string.Join("|", lines.ToArray()) == "[A]|# Key = 1|Key = 5|[B]|Other = 6|Key = 2||[C]|Key = 7",
            string.Join("|", lines.ToArray()));
    }

    private const string Assets = "ColdWaters_Data/StreamingAssets/";

    private static void PutDotMod()
    {
        Put(Code, Changed);
        Put("ColdWaters_Data/Managed/INIFileParser.dll", "library");
        Put(Assets + "dotmod/data.txt", "data");
    }

    private static void RemovesDotMod()
    {
        Check(!New().Installed, "not there");
        Put(Assets + "override/mod.txt", "mod");
        string before = Listing();
        PutDotMod();
        Put("CWMultiplayer-Backup/Assembly-CSharp.dll", Plain);
        Check(New().Installed, "found");
        New().Remove();
        Check(!New().Installed && Text(Code) == Plain && Listing() == before, "plain again: " + Listing());
    }

    /// <summary>The player deleted or moved its folder, or installed it by hand, or both.</summary>
    private static void RemovesHalfDotMod()
    {
        Directory.CreateDirectory(game.At(Assets));
        string before = Listing();
        PutDotMod();
        game.DeleteFolder(Assets + "dotmod");
        Put("ColdWaters_Data/Managed/Assembly-CSharp.bak", Plain);
        Check(New().Installed, "found");
        New().Remove();
        Check(Text(Code) == Plain && Listing() == before, "plain again: " + Listing());
    }

    /// <summary>It stopped half way before, or Steam brought the plain code back.</summary>
    private static void RemovesDotModAgain()
    {
        Directory.CreateDirectory(game.At(Assets));
        string before = Listing();
        PutDotMod();
        Put(Code, Plain);
        Check(New().Installed, "found");
        New().Remove();
        Check(Text(Code) == Plain && Listing() == before, "plain again: " + Listing());

        PutDotMod();
        Put("CWMultiplayer-Backup/Assembly-CSharp.dll", Plain);
        using (System.Diagnostics.Process link = System.Diagnostics.Process.Start("/bin/ln",
            "-s /tmp \"" + game.At(Assets + "dotmod/linked") + "\""))
        {
            link.WaitForExit();
        }
        Refused(New().Remove, "is a link");
        Check(Text(Code) == Changed && Has(Assets + "dotmod/data.txt"), "nothing is changed when it cannot finish");
        File.Delete(game.At(Assets + "dotmod/linked"));
    }

    private static void PutConverted(string list)
    {
        PutDotMod();
        Put("CWMultiplayer-Backup/Assembly-CSharp.dll", Plain);
        Put("CWMultiplayer-Backup/override/mod.txt", "older");
        Put("CWMultiplayer-Backup/override-2/mod.txt", "mod");
        Put(Assets + "override/vessels/a/sub.txt", "converted");
        Put(Assets + "override/editor.txt", "converted");
        Put(Assets + "override/CWMultiplayer-files.txt", list);
    }

    private static void RestoresOtherMod()
    {
        PutConverted("editor.txt\r\nvessels/a/sub.txt\r\n");
        New().Remove();
        Check(Text(Assets + "override/mod.txt") == "mod", "the last one is back");
        Check(!Has(Assets + "override/editor.txt") && !Directory.Exists(game.At(Assets + "override/vessels")), "converted files are gone");
        Check(Text("CWMultiplayer-Backup/override/mod.txt") == "older", "an older one is kept");

        PutConverted("editor.txt\nvessels/a/sub.txt\n");
        Put(Assets + "override/mine.txt", "mine");
        New().Remove();
        Check(Text(Assets + "override/mine.txt") == "mine" && Has("CWMultiplayer-Backup/override-2/mod.txt"), "keeps the player's file");

        game.DeleteFolder(Assets + "override");
        PutDotMod();
        Put("CWMultiplayer-Backup/Assembly-CSharp.dll", Plain);
        Put(Assets + "override_disabled/mod.txt", "disabled by DotMod");
        New().Remove();
        Check(Text(Assets + "override/mod.txt") == "disabled by DotMod", "the one that DotMod set aside is back");
    }

    private static void ConvertedPaths()
    {
        Put("secret.png", "secret");
        foreach (string bad in new[] { "../../../secret.png", "../empty/../override/x.txt", "a/../../../../secret.png", "/etc/x", "x/." })
        {
            PutConverted("editor.txt\n" + bad + "\n");
            string before = Listing();
            Refused(New().Remove, bad == "/etc/x" ? "" : "folder");
            Check(Listing() == before && Text(Code) == Changed && Has("secret.png"), "nothing is changed by " + bad);
        }
    }

    private static void NeedsPlainCode()
    {
        PutDotMod();
        Put("CWMultiplayer-Backup/Assembly-CSharp.dll", "something else");
        Refused(New().Remove, "Verify integrity");
        Check(Text(Code) == Changed && Has(Assets + "dotmod/data.txt"), "nothing changed");
    }

    private static void Paths()
    {
        foreach (string bad in new[] { "../x", "a/../../x", "..\\x", "/etc/x" })
        {
            Refused(() => game.At(bad), "outside the game folder");
        }
        Refused(() => new GameFolder(Path.GetTempPath()), "ColdWaters.exe");
        Refused(() => new ModFiles(game, Archive("../evil.txt", "x"), true, Said.Add).Install(), "outside the game folder");
    }

    private static void Links()
    {
        string outside = root + "-outside";
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "precious.txt"), "keep");
        try
        {
            Mod(true).Install();
            using (System.Diagnostics.Process link = System.Diagnostics.Process.Start("/bin/ln",
                "-s \"" + outside + "\" \"" + game.At("BepInEx/linked") + "\""))
            {
                link.WaitForExit();
            }
            Refused(() => Mod(true).Remove(), "is a link");
            Refused(() => game.DeleteFolder("BepInEx/linked"), "is a link");
            using (System.Diagnostics.Process link = System.Diagnostics.Process.Start("/bin/ln",
                "-s \"" + outside + "/precious.txt\" \"" + game.At("new.txt.cwmp-new") + "\""))
            {
                link.WaitForExit();
            }
            game.Write("new.txt", new MemoryStream(Encoding.ASCII.GetBytes("new")));
            Check(Text("new.txt") == "new" && File.ReadAllText(Path.Combine(outside, "precious.txt")) == "keep",
                "a planted link does not redirect a new file");
            Check(File.Exists(Path.Combine(outside, "precious.txt")), "the other folder is untouched");
        }
        finally
        {
            File.Delete(game.At("BepInEx/linked"));
            Directory.Delete(outside, true);
        }
    }

    private static void SteamLibraries()
    {
        List<string> found = GameFolder.Libraries("\"libraryfolders\"\n{\n \"0\"\n {\n  \"path\"\t\t\"C:\\\\Program Files (x86)\\\\Steam\"\n"
            + "  \"apps\" { \"541210\" \"123\" }\n }\n \"1\" { \"path\" \"E:\\\\SteamLibrary\" }\n \"2\" \"D:\\\\Old\"\n}");
        Check(string.Join("|", found.ToArray()) == @"C:\Program Files (x86)\Steam|E:\SteamLibrary|D:\Old", string.Join("|", found.ToArray()));
    }

    private static ModFiles Mod(bool logging)
    {
        return new ModFiles(game, Archive("winhttp.dll", "loader", "CWMultiplayer-README.txt", "read me",
            "BepInEx/core/BepInEx.dll", "core", Plugin, "new mod"), logging, Said.Add);
    }

    private static DotMod New()
    {
        return new DotMod(game, Hash(Plain), Said.Add);
    }

    private static Stream Archive(params string[] parts)
    {
        MemoryStream stream = new MemoryStream();
        using (ZipArchive archive = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            for (int i = 0; i < parts.Length; i += 2)
            {
                using (StreamWriter writer = new StreamWriter(archive.CreateEntry(parts[i]).Open()))
                {
                    writer.Write(parts[i + 1]);
                }
            }
        }
        stream.Position = 0;
        return stream;
    }

    private static string Hash(string text)
    {
        return GameFolder.Hash(new MemoryStream(Encoding.UTF8.GetBytes(text)));
    }

    private static void Put(string name, string text)
    {
        string path = Path.Combine(root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, text);
    }

    private static bool Has(string name)
    {
        return File.Exists(Path.Combine(root, name));
    }

    private static string Text(string name)
    {
        return File.ReadAllText(Path.Combine(root, name));
    }

    private static string Listing()
    {
        string[] files = Directory.GetFileSystemEntries(root, "*", SearchOption.AllDirectories);
        Array.Sort(files, string.CompareOrdinal);
        return string.Join("\n", files).Replace(root, string.Empty);
    }

    private static void Check(bool condition, string what)
    {
        if (!condition)
        {
            throw new Exception(what);
        }
    }

    private static void Refused(Action action, string reason)
    {
        try
        {
            action();
        }
        catch (SetupException e)
        {
            Check(e.Message.Contains(reason), "other reason: " + e.Message);
            return;
        }
        throw new Exception("was not refused: " + reason);
    }
}
