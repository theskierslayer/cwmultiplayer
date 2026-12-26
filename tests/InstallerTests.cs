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
            DotModAndBack, SubsFromPlainMod, SubPackAndBack, SubPackPaths, SubPackLeavesFolder, SubPackSizes, BadDownloads, RefusesChangedGame, Paths, Links, SteamLibraries,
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

    private const string Assets = "ColdWaters_Data/StreamingAssets/";

    /// <summary>A tiny DotMod, and a mod for the plain game in the override folder.</summary>
    private static void PutSubPack()
    {
        Put(Assets + "default/vessels/usn_ss_old.txt", "ShipType=SUBMARINE");
        Put(Assets + "dotmod/editor.txt", "VesselsAndTraffic=maps/all\nPlayerVessels=usn_84_ss_old\nPlayerVessels=other");
        Put(Assets + "dotmod/maps/all.txt", "OtherVessels=usn_84_ss_old,");
        Put(Assets + "dotmod/weapons/a/weapon_wide.txt", "WeaponObjectReference=wide\nSize=650");
        Put(Assets + "dotmod/weapons/countermeasure_noise.txt", "CountermeasureObjectReference=noise");
        Put(Assets + "dotmod/sensors/sensor_known.txt", "SonarModel=known");
        Put(Assets + "dotmod/language_en/x.txt", "");
        Put(Assets + "dotmod/language_ru/x.txt", "");
        Put(Assets + "dotmod/vessels/profile/1WIP_profile.png", "profile");
        Put(Assets + "override/config.txt", "clashes");
        Put(Assets + "override/weapons.txt", "[Torpedoes and Missiles]\n// WeaponObjectReference=no\n"
            + "WeaponObjectReference=torp\nWeaponType=TORPEDO\nRangeInYards=100\nRunSpeed=40\nActiveRunSpeed=50\nSwimOut=TRUE\n"
            + "HomeSettings=PASSIVE\n[Model]\nMaterialTextures=pics/torp.png\n[/Model]\n"
            + "WeaponObjectReference=rocket\nWeaponType=MISSILE\nMissilePayload=torp\nRangeInYards=900\nRunSpeed=30\n"
            + "CruiseAltitude=5\nMissileFiringRange=10,800\nHomeSettings=FALSE\n[Model]\n[/Model]\n"
            + "[Depth Charges, Mortars and Shells]\nDepthWeaponObjectReference=torp\n");
        Put(Assets + "override/sensors.txt", "[Sonar]\nSonarModel=ears\nSonarOutput=1\n[Radar]\nRADARModel=eyes\nRADARRange=2\n");
        Put(Assets + "override/pics/torp.png", "picture");
        Put(Assets + "override/language_en/sensor/sensor_display_names.txt", "ears=Ears=Good ears");
        Put(Assets + "override/language_en/weapon/torp_description.txt", "WeaponName=Torp");
        Put(Assets + "override/vessels/_vessel_list.txt", "new_ss_sub");
        Put(Assets + "override/vessels/usn_ss_old.txt", Sub("torp"));
        Put(Assets + "override/vessels/new_ss_sub.txt", Sub("wide, rocket"));
        Put(Assets + "override/vessels/new_ss_bad.txt", Sub("nowhere"));
        Put(Assets + "override/vessels/new_ff_ship.txt", "ShipType=ESCORT\n[Model]");
    }

    private static string Sub(string weapon)
    {
        return "ShipType=SUBMARINE\nPlayerHUD=hud/russian\nPropRotationSpeed=1,2\nActiveSonarModel=known\nPassiveSonarModel=ears\n"
            + "RADAR=eyes\nTowedArrayModel=FALSE\nTorpedoTypes=" + weapon + "\nTorpedoNumbers=" + (weapon.Contains(",") ? "1,2" : "1")
            + "\nTorpedoTubes=3\nTorpedoTubeSize=21\nNoisemakerName=noise\nTowedArrayPosition=\n[Model]\nMeshProp=a\n";
    }

    private static void SubsFromPlainMod()
    {
        PutSubPack();
        SubPack pack = new SubPack(game, Said.Add);
        Check(pack.Found, "the mod is found");
        pack.Install();
        string sub = Text(Assets + "override/vessels/new_ss_sub.txt");
        foreach (string line in new[]
        {
            "PlayerHUD=hud/default", "PropRotationSpeed=1", "TorpedoTypes=wide,rocket", "TorpedoTubeSize=650,650,533", "MeshProp=a",
        })
        {
            Check(sub.Contains(line + "\r\n"), line + " in " + sub);
        }
        Check(!sub.Contains("TowedArrayPosition"), "no empty values");
        string torp = Text(Assets + "override/weapons/weapon_torp.txt");
        Check(torp.StartsWith("WeaponObjectReference=torp\r\nSpecial=SwimOut\r\n", StringComparison.Ordinal)
            && torp.Contains("WeaponRanges=100\r\nWeaponSpeed=40,50\r\n"), torp);
        string rocket = Text(Assets + "override/weapons/weapon_rocket.txt");
        Check(rocket.Contains("WeaponPayload=torp\r\nWeaponRanges=10,800\r\nWeaponSpeed=30,30\r\nWeaponAltitudes=5\r\nHomeSettings=SUBMARINE"), rocket);
        Check(Text(Assets + "override/sensors/sensor_ears.txt") == "SonarModel=ears\r\nSonarOutput=1\r\n", "sonar");
        Check(Text(Assets + "override/sensors/sensor_eyes.txt") == "RADARModel=eyes\r\nRADARRange=2\r\n", "radar");
        Check(Text(Assets + "override/language_ru/sensor/description_ears.txt") == "ears=Ears=Good ears\r\n", "sensor text");
        Check(Text(Assets + "override/language_ru/weapon/torp_description.txt") == "WeaponName=Torp", "weapon text");
        Check(Text(Assets + "override/pics/torp.png") == "picture", "picture");
        Check(Text(Assets + "override/vessels/profile/new_ss_sub_profile.png") == "profile", "a stand-in for a missing picture");
        Check(Text(Assets + "override/editor.txt").Contains("PlayerVessels=usn_84_ss_old,new_ss_sub\r\nPlayerVessels=other"), "editor");
        Check(Text(Assets + "override/maps/all.txt") == "OtherVessels=usn_84_ss_old,new_ss_sub\r\n", "opponents");
        Check(Directory.GetFiles(game.At(Assets + "override/vessels"), "*.txt").Length == 1, "only the new submarine");
        Check(!Has(Assets + "override/config.txt") && !Has(Assets + "override/weapons.txt"), "nothing that clashes");
        Check(Said.Exists(line => line.Contains("new_ss_bad") && line.Contains("nowhere")), "says what was left out");
    }

    private static void SubPackAndBack()
    {
        PutSubPack();
        string before = Listing();
        SubPack pack = new SubPack(game, Said.Add);
        pack.Install();
        string converted = Listing();
        pack.Install(); // An update makes the files again from the kept mod.
        Check(Listing() == converted, "the same files: " + Listing());
        pack.Remove();
        Check(Listing() == before, "as before: " + Listing());
        pack.Install();
        Put(Assets + "override/mine.txt", "mine");
        pack.Remove();
        Check(Text(Assets + "override/mine.txt") == "mine" && Has("CWMultiplayer-Backup/override/config.txt"), "keeps the player's file");
    }

    private static void SubPackPaths()
    {
        PutSubPack();
        Put("secret.png", "secret");
        Put(Assets + "override/vessels/new_ss_sub.txt", Sub("torp") + "MaterialTextures=../../../secret.png,/etc/x.png\n");
        Put(Assets + "override/weapons.txt", Text(Assets + "override/weapons.txt").Replace("rocket", "../rocket"));
        Put(Assets + "override/vessels/new_ss_bad.txt", Sub("../rocket"));
        SubPack pack = new SubPack(game, Said.Add);
        pack.Install();
        Check(Said.Exists(line => line.Contains("../rocket")), "refuses a name with a path");
        Check(Directory.GetFiles(root, "*secret*", SearchOption.AllDirectories).Length == 1, "copies nothing from outside the mod");
        File.AppendAllText(game.At(Assets + "override/CWMultiplayer-files.txt"), "../../../secret.png\n");
        Refused(pack.Remove, "wrong folder");
        Check(Has("secret.png"), "deletes nothing outside the override folder");
    }

    private static void SubPackLeavesFolder()
    {
        PutSubPack();
        Put(Assets + "outside.txt", Text(Assets + "dotmod/maps/all.txt"));
        Put(Assets + "dotmod/editor.txt", "VesselsAndTraffic=../outside\nPlayerVessels=a");
        SubPack pack = new SubPack(game, Said.Add);
        Refused(pack.Install, "wrong folder");
        Check(Text(Assets + "outside.txt") == "OtherVessels=usn_84_ss_old," && Has(Assets + "override/config.txt"), "nothing is changed");

        Put(Assets + "dotmod/editor.txt", "VesselsAndTraffic=maps/all\nPlayerVessels=a");
        pack.Install();
        Directory.CreateDirectory(game.At(Assets + "empty"));
        string list = Assets + "override/CWMultiplayer-files.txt";
        File.AppendAllText(game.At(list), "../empty/../override/x.txt\n");
        Refused(pack.Remove, "wrong folder");
        Check(Directory.Exists(game.At(Assets + "empty")), "an empty folder elsewhere stays");
        Check(Has(Assets + "override/vessels/new_ss_sub.txt"), "the whole list is checked before the first file is deleted");
    }

    private static void SubPackSizes()
    {
        PutSubPack();
        SubPack pack = new SubPack(game, Said.Add);
        string weapons = Text(Assets + "override/weapons.txt");

        Put(Assets + "override/weapons.txt", weapons.Replace("RangeInYards=900\n",
            "RangeInYards=900\nMissileFiringRange=1," + new string('8', 100000) + "\n"));
        Refused(pack.Install, "too long");
        StringBuilder many = new StringBuilder();
        for (int i = 0; i < 100000; i++)
        {
            many.Append("RangeInYards=900\n");
        }
        Put(Assets + "override/weapons.txt", weapons.Replace("RangeInYards=900\n", many.ToString()));
        Refused(pack.Install, "too long");
        Put(Assets + "override/weapons.txt", weapons + new string(' ', 9000000));
        Refused(pack.Install, "too large");

        // One picture named very often is read once.
        many.Length = 0;
        for (int i = 0; i < 20000; i++)
        {
            many.Append("pics/torp.png,");
        }
        Put(Assets + "override/weapons.txt", weapons);
        Put(Assets + "override/pics/torp.png", new string('p', 4000000));
        Put(Assets + "override/vessels/new_ss_sub.txt", Sub("torp") + "MaterialTextures=" + many + "\n");
        System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
        pack.Install();
        Check(watch.Elapsed.TotalSeconds < 10, "took " + watch.Elapsed.TotalSeconds + " seconds");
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
