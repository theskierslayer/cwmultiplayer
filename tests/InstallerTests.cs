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
            DotModAndBack, BadDownloads, RefusesChangedGame, Paths, Links, SteamLibraries,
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
        Mod(false).Install(); // Again, as an update to the public version.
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

    private static void DotModAndBack()
    {
        DotMod dotMod = New();
        Check(!dotMod.Installed && !dotMod.CanRemove, "not there yet");
        Put("CWMultiplayer-Backup/Assembly-CSharp.dll", Plain);
        dotMod.Expand(Zip("StreamingAssets/dotmod/data.txt", "data"));
        Check(dotMod.Installed && dotMod.CanRemove && Text("ColdWaters_Data/StreamingAssets/dotmod/data.txt") == "data", "installed");
        dotMod.Install(); // Already there: must not download anything.
        dotMod.Remove();
        Check(Text(Code) == Plain && !Directory.Exists(game.At("ColdWaters_Data/StreamingAssets/dotmod")), "plain again");
        Check(!Directory.Exists(game.At("CWMultiplayer-Backup")), "no backup left behind");
    }

    private static void BadDownloads()
    {
        string before = Listing();
        foreach (string name in new[]
        {
            "Managed/Extra.dll", "Managed/Extra.DLL", "run.exe", "a/b.bat", "Managed/Extra.dll.", "Managed/x.txt:a.dll",
            "../outside.txt", "../../outside.txt", "Managed/../../winhttp.txt",
        })
        {
            Refused(() => New().Expand(Zip(name, "bad")), "");
            Check(Listing() == before && Text(Code) == Plain, "nothing changed by " + name);
        }
        // These end in something harmless, but Windows makes a program out of them.
        foreach (string name in new[] { "Managed/evil.dll/.", "Managed/evil.dll/x/..", "Managed/evil.dll/ ", "Managed/evil.dll\\.", "Managed/evil.dll. ./." })
        {
            Refused(() => New().Expand(Zip(name, "bad")), "not the checked one");
        }
        Refused(() => New().Expand(Zip("one.txt", "1", "two.txt", "2")), "files instead of");
        Refused(() => New().Expand(Zip("one.txt", "1", CodeText: "other code")), "not the checked one");
        Refused(() => New().Expand(new MemoryStream(new byte[100])), "damaged");
        Check(Listing() == before && Text(Code) == Plain, "nothing changed");
    }

    private static void RefusesChangedGame()
    {
        Put(Code, "another mod");
        Refused(() => New().Install(), "not the plain version");
        Check(Text(Code) == "another mod", "nothing changed");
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
        return new DotMod(game, new DotMod.Release
        {
            Url = "https://example.invalid/", Prefix = "DotMod/ColdWaters_Data/", Files = 2, PlainHash = Hash(Plain),
            CodeFiles = new Dictionary<string, string> { { DotMod.CodeName, Hash(Changed) } },
        }, Said.Add, done => { });
    }

    private static Stream Zip(string name, string text, string name2 = null, string text2 = null, string CodeText = Changed)
    {
        List<string> parts = new List<string> { "DotMod/readme.txt", "x", "DotMod/ColdWaters_Data/" + DotMod.CodeName, CodeText,
            "DotMod/ColdWaters_Data/" + name, text };
        if (name2 != null)
        {
            parts.Add("DotMod/ColdWaters_Data/" + name2);
            parts.Add(text2);
        }
        return Archive(parts.ToArray());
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
