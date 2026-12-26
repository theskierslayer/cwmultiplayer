using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace CWMultiplayer.Setup
{
    /// <summary>
    /// A mod for the plain game in the "override" folder, next to DotMod. DotMod reads that folder too, but it writes
    /// weapons and submarines in another way and stops with an error. This takes the submarines that the plain game
    /// lacks out of such a mod, with the weapons and sensors they need, and rewrites them for DotMod. Everything is
    /// read from the player's own copy, which is kept as it was, so two players with the same mod get the same files.
    /// </summary>
    public sealed class SubPack
    {
        private const string Assets = "ColdWaters_Data/StreamingAssets/";
        private const string Target = Assets + "override/";
        private const string DotMod = Assets + "dotmod/";
        private const string Plain = Assets + "default/";
        private const string BackupFolder = "CWMultiplayer-Backup";
        private const string Backup = BackupFolder + "/override";
        private const string List = Target + "CWMultiplayer-files.txt";
        private const string Editor = "editor.txt";
        private const int MostWeapons = 6; // DotMod stops the game when a submarine has more.
        private const string NormalTube = "533";

        // Far more than any real mod has. They keep a broken or hostile one from filling the memory.
        private const long MostText = 8 << 20;       // Bytes in one text file.
        private const long MostOutput = 1L << 30;    // Bytes in all new files, which are held in memory.
        private const int MostLines = 2000;          // In the description of one weapon or sensor.
        private const int LongestLine = 4000;

        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
        private static readonly Regex GoodName = new Regex(@"^[A-Za-z0-9_-]+(\.[A-Za-z0-9_-]+)*$");
        private static readonly Regex Media = new Regex(@"^[A-Za-z0-9_ /.()-]+\.(png|jpg|dds|ogg|wav)$", RegexOptions.IgnoreCase);

        /// <summary>The part of a data file that describes one thing: its lines, without comments.</summary>
        private sealed class Part
        {
            public readonly List<string> Lines = new List<string>();

            public string this[string key]
            {
                get
                {
                    string line = Lines.Find(l => Key(l) == key);
                    return line == null ? null : Value(line);
                }
            }

            public void Set(string key, string value)
            {
                int at = Lines.FindIndex(l => Key(l) == key);
                Lines[at] = key + "=" + value;
            }
        }

        private readonly GameFolder game;
        private readonly Action<string> report;

        private Dictionary<string, Part> weapons;
        private Dictionary<string, Part> sensors;
        private Dictionary<string, string> sensorTexts;
        private Dictionary<string, string> knownWeapons; // DotMod's own, with their size in millimetres.
        private HashSet<string> knownSensors;
        private HashSet<string> knownDecoys;
        private string source;
        private SortedDictionary<string, byte[]> output;
        private long outputSize;

        public SubPack(GameFolder game, Action<string> report)
        {
            this.game = game;
            this.report = report;
        }

        /// <summary>Whether the override folder holds a mod for the plain game, which DotMod cannot read.</summary>
        public bool Found { get { return IsPlainMod(Target); } }

        public bool Converted { get { return File.Exists(game.At(List)); } }

        /// <summary>Changes nothing until every new file is ready.</summary>
        public void Install()
        {
            bool found = Found;
            if (!found && !(Converted && LastBackup() != null))
            {
                return;
            }
            source = found ? Target : LastBackup() + "/";
            game.RefuseLinksIn(source);
            Convert();
            foreach (string name in output.Keys)
            {
                RefuseOutside(name);
            }
            string backup = FreeBackup();
            if (found)
            {
                game.MoveFolder(Target, backup);
            }
            else
            {
                DeleteOurs();
            }
            // The list goes first, so that a half-finished folder can still be taken away again.
            string[] names = new string[output.Count];
            output.Keys.CopyTo(names, 0);
            try
            {
                game.Write(List, new MemoryStream(Utf8.GetBytes(string.Join("\r\n", names) + "\r\n")));
            }
            catch
            {
                if (found)
                {
                    // Without the list, the mod would stay in the backup folder for good.
                    game.DeleteFolderIfEmpty(Target);
                    game.MoveFolder(backup, Target);
                }
                throw;
            }
            foreach (KeyValuePair<string, byte[]> file in output)
            {
                game.Write(Target + file.Key, new MemoryStream(file.Value));
            }
            if (found)
            {
                report("The rest of that mod stays out, because it clashes with DotMod. The whole mod is kept in "
                    + BackupFolder + ".");
            }
        }

        /// <summary>Puts the mod back the way the player had it.</summary>
        public void Remove()
        {
            string backup = LastBackup();
            if (!Converted || backup == null)
            {
                return;
            }
            DeleteOurs();
            if (Directory.Exists(game.At(Target)))
            {
                report("The override folder has other files in it, so your other mod stays in " + backup + ".");
                return;
            }
            game.MoveFolder(backup, Target);
            game.DeleteFolderIfEmpty(BackupFolder);
            report("Your other mod is back in the override folder.");
        }

        private bool IsPlainMod(string folder)
        {
            string file = game.At(folder + "weapons.txt");
            return File.Exists(file) && File.Exists(game.At(folder + "vessels/_vessel_list.txt"))
                && Array.Exists(ReadLines(file), line => Key(line) == "RangeInYards");
        }

        private string LastBackup()
        {
            string last = null;
            for (int i = 1; Directory.Exists(game.At(Numbered(i))); i++)
            {
                last = Numbered(i);
            }
            return last;
        }

        private string FreeBackup()
        {
            int i = 1;
            while (Directory.Exists(game.At(Numbered(i))))
            {
                i++;
            }
            return Numbered(i);
        }

        private static string Numbered(int i)
        {
            return i == 1 ? Backup : Backup + "-" + i;
        }

        private void DeleteOurs()
        {
            List<string> names = new List<string>(Array.ConvertAll(Lines(List), line => line.Trim()));
            names.RemoveAll(name => name.Length == 0);
            names.ForEach(RefuseOutside);
            List<string> folders = new List<string>();
            foreach (string name in names)
            {
                game.Delete(Target + name);
                for (int slash = name.LastIndexOf('/'); slash > 0; slash = name.LastIndexOf('/', slash - 1))
                {
                    folders.Add(name.Substring(0, slash));
                }
            }
            game.Delete(List);
            folders.Sort((a, b) => b.Length.CompareTo(a.Length)); // The inner folders first.
            foreach (string folder in folders)
            {
                game.DeleteFolderIfEmpty(Target + folder);
            }
            game.DeleteFolderIfEmpty(Target);
        }

        /// <summary>Stops at a name that is not plainly inside the override folder.</summary>
        private void RefuseOutside(string name)
        {
            if (!IsPlainPath(name) || !game.At(Target + name).StartsWith(game.At(Target), StringComparison.OrdinalIgnoreCase))
            {
                throw new SetupException("A converted file would be in the wrong folder: " + name + ".");
            }
        }

        /// <summary>Whether no part of the path is empty or only dots and spaces, which can lead to another folder.</summary>
        private static bool IsPlainPath(string name)
        {
            return Array.TrueForAll(name.Split('/', '\\'), part => part.Trim('.', ' ').Length > 0);
        }

        private void Convert()
        {
            outputSize = 0;
            output = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
            ReadDotMod();
            weapons = Parts(source + "weapons.txt", "[Depth Charges, Mortars and Shells]", "WeaponObjectReference");
            sensors = Parts(source + "sensors.txt", null, "SonarModel", "RADARModel");
            sensorTexts = new Dictionary<string, string>();
            foreach (string line in Lines(source + "language_en/sensor/sensor_display_names.txt"))
            {
                if (line.Contains("=") && !sensorTexts.ContainsKey(Key(line)))
                {
                    sensorTexts.Add(Key(line), line.Trim());
                }
            }
            List<string> added = new List<string>();
            string[] files = Directory.GetFiles(game.At(source + "vessels"), "*.txt");
            Array.Sort(files, string.CompareOrdinal);
            foreach (string file in files)
            {
                string name = Path.GetFileNameWithoutExtension(file);
                if (File.Exists(game.At(Plain + "vessels/" + name + ".txt")) || !GoodName.IsMatch(name))
                {
                    continue; // DotMod has its own versions of the plain game's submarines.
                }
                string[] lines = ReadLines(file);
                if (Array.Exists(lines, line => Key(line) == "ShipType" && Value(line) == "SUBMARINE"))
                {
                    string problem = AddSub(name, lines);
                    if (problem == null)
                    {
                        added.Add(name);
                    }
                    else
                    {
                        report("Left out " + name + ": " + problem);
                    }
                }
            }
            if (added.Count == 0)
            {
                throw new SetupException("The mod in the override folder does not work with DotMod, and has no submarines that can "
                    + "be used. Move the folder ColdWaters_Data\\StreamingAssets\\override somewhere else and try again.");
            }
            Offer(added);
            report("Added " + added.Count + " submarines from the mod in the override folder to DotMod.");
        }

        private void ReadDotMod()
        {
            knownWeapons = new Dictionary<string, string>();
            knownSensors = new HashSet<string>();
            knownDecoys = new HashSet<string>();
            foreach (string file in DotModFiles("weapons"))
            {
                string name = null;
                string size = NormalTube;
                foreach (string line in ReadLines(file))
                {
                    switch (Key(line))
                    {
                        case "WeaponObjectReference": name = name ?? Value(line); break;
                        case "Size": size = Value(line); break;
                        case "CountermeasureObjectReference": knownDecoys.Add(Value(line)); break;
                    }
                }
                if (name != null)
                {
                    knownWeapons[name] = size;
                }
            }
            foreach (string file in DotModFiles("sensors"))
            {
                foreach (string line in ReadLines(file))
                {
                    if (Key(line) == "SonarModel" || Key(line) == "RADARModel")
                    {
                        knownSensors.Add(Value(line));
                    }
                }
            }
        }

        private string[] DotModFiles(string folder)
        {
            return Directory.GetFiles(game.At(DotMod + folder), "*.txt", SearchOption.AllDirectories);
        }

        /// <summary>Returns why the submarine cannot be used, or null when it was added.</summary>
        private string AddSub(string name, string[] text)
        {
            int model = Array.FindIndex(text, line => line.Trim() == "[Model]");
            if (model < 0)
            {
                return "it has no model.";
            }
            Part sub = new Part();
            for (int i = 0; i < model; i++)
            {
                // DotMod stops at a number that is not there.
                if (!IsComment(text[i]) && !(text[i].Contains("=") && Value(text[i]).Length == 0))
                {
                    sub.Lines.Add(text[i].TrimEnd());
                }
            }
            int tubes;
            string[] carried = Names(sub["TorpedoTypes"]);
            if (sub["TorpedoTubeSize"] == null || !int.TryParse(sub["TorpedoTubes"], out tubes) || tubes < 1 || tubes > 20
                || carried.Length == 0 || carried.Length > MostWeapons || Names(sub["TorpedoNumbers"]).Length != carried.Length)
            {
                return "its torpedo tubes are written in a way that DotMod does not read.";
            }
            List<string> needed = new List<string>(carried);
            needed.AddRange(Names(sub["VLSTorpedoTypes"]));
            needed.AddRange(Names(sub["MissileType"]));
            foreach (string weapon in needed)
            {
                if (!CanAddWeapon(weapon))
                {
                    return "it needs the weapon " + weapon + ", which is missing.";
                }
            }
            List<string> looking = new List<string>();
            foreach (string key in new[] { "ActiveSonarModel", "PassiveSonarModel", "TowedArrayModel", "RADAR" })
            {
                string sensor = sub[key];
                if (sensor != null && sensor != "FALSE")
                {
                    looking.Add(sensor);
                    if (!knownSensors.Contains(sensor) && !(sensors.ContainsKey(sensor) && GoodName.IsMatch(sensor)))
                    {
                        return "it needs the sensor " + sensor + ", which is missing.";
                    }
                }
            }
            string decoy = sub["NoisemakerName"];
            if (decoy != null && !knownDecoys.Contains(decoy))
            {
                return "it needs the noisemaker " + decoy + ", which is missing.";
            }

            needed.ForEach(AddWeapon);
            looking.ForEach(AddSensor);
            foreach (string key in new[] { "TorpedoTypes", "VLSTorpedoTypes" })
            {
                if (sub[key] != null)
                {
                    sub.Set(key, string.Join(",", Names(sub[key])));
                }
            }
            sub.Set("TorpedoTubeSize", TubeSizes(tubes, carried));
            if (sub["PlayerHUD"] != null)
            {
                sub.Set("PlayerHUD", "hud/default"); // DotMod does not have the other screens.
            }
            int propellers = Array.FindAll(text, line => Key(line) == "MeshProp").Length;
            string[] speeds = Names(sub["PropRotationSpeed"]);
            if (propellers > 0 && speeds.Length > propellers)
            {
                sub.Set("PropRotationSpeed", string.Join(",", speeds, 0, propellers));
            }
            for (int i = model; i < text.Length; i++)
            {
                if (!IsComment(text[i]))
                {
                    sub.Lines.Add(text[i].TrimEnd());
                }
            }
            Put("vessels/" + name + ".txt", sub.Lines);
            CopyMedia(sub.Lines);
            Copy("vessels/profile/" + name + "_profile.png", DotMod + "vessels/profile/1WIP_profile.png");
            Copy("vessels/signature/" + name + "_sig.png", DotMod + "vessels/signature/1WIP_sig.png");
            Copy("hud/damage_control/" + name + ".png", null);
            Copy("hud/damage_control/" + name + "_mask.png", null);
            Describe("vessel/" + name + "_description.txt", new List<string> { "[Unit Reference]", "ShipClass=" + name, "Description=" + name });
            return null;
        }

        /// <summary>
        /// DotMod gives every tube its own size, and a tube only takes weapons of exactly that size. Submarines with
        /// wide torpedoes get two wide tubes, as DotMod's own have.
        /// </summary>
        private string TubeSizes(int tubes, string[] carried)
        {
            string[] sizes = new string[tubes];
            for (int i = 0; i < tubes; i++)
            {
                sizes[i] = NormalTube;
            }
            foreach (string weapon in carried)
            {
                string size;
                if (knownWeapons.TryGetValue(weapon, out size) && size != NormalTube)
                {
                    for (int i = 0; i < Math.Min(2, tubes - 1); i++)
                    {
                        sizes[i] = size;
                    }
                }
            }
            return string.Join(",", sizes);
        }

        private bool CanAddWeapon(string name)
        {
            if (knownWeapons.ContainsKey(name))
            {
                return true;
            }
            Part weapon;
            if (!GoodName.IsMatch(name) || !weapons.TryGetValue(name, out weapon) || !weapon.Lines.Contains("[Model]"))
            {
                return false;
            }
            string dropped = weapon["MissilePayload"];
            return dropped == null || knownWeapons.ContainsKey(dropped)
                || weapons.ContainsKey(dropped) && weapons[dropped]["MissilePayload"] == null && CanAddWeapon(dropped);
        }

        private void AddWeapon(string name)
        {
            string file = "weapons/weapon_" + name + ".txt";
            if (knownWeapons.ContainsKey(name) || output.ContainsKey(file))
            {
                return;
            }
            Part weapon = weapons[name];
            if (weapon["MissilePayload"] != null)
            {
                AddWeapon(weapon["MissilePayload"]);
            }
            List<string> lines = ConvertWeapon(weapon);
            Put(file, lines);
            CopyMedia(lines);
            Describe("weapon/" + name + "_description.txt", new List<string>
            {
                "[Weapon Reference]", "WeaponName=" + name, "WeaponDescriptiveName=" + name, "WeaponDescription=" + name,
            });
        }

        private static List<string> ConvertWeapon(Part weapon)
        {
            bool missile = weapon["WeaponType"] == "MISSILE";
            bool land = weapon["LandAttack"] == "TRUE";
            string payload = weapon["MissilePayload"];
            List<string> special = new List<string>();
            List<string> lines = new List<string>();
            bool model = false;
            foreach (string line in weapon.Lines)
            {
                string value = Value(line);
                model |= line == "[Model]";
                switch (model ? string.Empty : Key(line))
                {
                    case "RangeInYards":
                        // A missile has its nearest and its farthest target here. DotMod lets it fly just as far.
                        string[] range = Names(weapon["MissileFiringRange"]);
                        lines.Add("WeaponRanges=" + (missile && range.Length == 2
                            ? range[0] + "," + (land ? value : range[1]) : value));
                        break;
                    case "RunSpeed":
                        lines.Add("WeaponSpeed=" + value + "," + (weapon["ActiveRunSpeed"] ?? value));
                        break;
                    case "CruiseAltitude":
                        lines.Add("WeaponAltitudes=" + (land ? value + "," + value + "," + value : value));
                        break;
                    case "MissilePayload":
                        lines.Add("WeaponPayload=" + value);
                        break;
                    case "LandAttack":
                    case "SurfaceLaunched":
                    case "SwimOut":
                        if (value == "TRUE")
                        {
                            special.Add(Key(line));
                        }
                        break;
                    case "HomeSettings":
                        // What DotMod's missiles aim at. The plain game knows it from the kind of missile.
                        lines.Add("HomeSettings=" + (!missile ? value : land ? "LAND" : payload != null ? "SUBMARINE" : "SHIP"));
                        break;
                    case "ActiveRunSpeed":
                    case "MissileFiringRange":
                        break; // Part of the lines above.
                    default:
                        if (model || !line.Contains("=") || value.Length > 0)
                        {
                            lines.Add(line);
                        }
                        break;
                }
            }
            if (special.Count > 0)
            {
                lines.Insert(1, "Special=" + string.Join(",", special.ToArray()));
            }
            return lines;
        }

        private void AddSensor(string name)
        {
            string file = "sensors/sensor_" + name + ".txt";
            if (knownSensors.Contains(name) || output.ContainsKey(file))
            {
                return;
            }
            Put(file, sensors[name].Lines);
            string text;
            text = sensorTexts.TryGetValue(name, out text) ? text : name + "=" + name + "=" + name;
            foreach (string language in Languages())
            {
                Put(language + "/sensor/description_" + name + ".txt", new List<string> { text });
            }
        }

        /// <summary>Lets the player choose the new submarines, in DotMod's mission editor and in the duel maker.</summary>
        private void Offer(List<string> added)
        {
            string names = string.Join(",", added.ToArray());
            string[] editor = Lines(DotMod + Editor);
            string traffic = null;
            for (int i = 0; i < editor.Length; i++)
            {
                if (Key(editor[i]) == "VesselsAndTraffic" && traffic == null)
                {
                    traffic = Value(editor[i]) + ".txt"; // The first map offers everything.
                }
                else if (Key(editor[i]) == "PlayerVessels")
                {
                    editor[i] = editor[i].TrimEnd(',', ' ') + "," + names;
                    break;
                }
            }
            if (traffic == null || !File.Exists(game.At(DotMod + traffic)))
            {
                throw new SetupException("DotMod's mission editor list is not as expected. Nothing was changed.");
            }
            string[] others = Lines(DotMod + traffic);
            int at = Array.FindIndex(others, line => Key(line) == "OtherVessels");
            if (at < 0)
            {
                throw new SetupException("DotMod's list of vessels is not as expected. Nothing was changed.");
            }
            others[at] = others[at].TrimEnd(',', ' ') + "," + names;
            Put(Editor, new List<string>(editor));
            Put(traffic, new List<string>(others));
        }

        /// <summary>Splits a file into its parts. Each part starts with a line that has one of the keys.</summary>
        private Dictionary<string, Part> Parts(string file, string end, params string[] keys)
        {
            Dictionary<string, Part> parts = new Dictionary<string, Part>();
            Part part = null;
            foreach (string line in Lines(file))
            {
                if (end != null && line.Trim() == end)
                {
                    break;
                }
                if (Array.IndexOf(keys, Key(line)) >= 0)
                {
                    part = new Part();
                    if (!parts.ContainsKey(Value(line)))
                    {
                        parts.Add(Value(line), part);
                    }
                }
                else if (line.Trim() == "[Radar]" || line.Trim() == "[RADAR]")
                {
                    part = null;
                }
                if (part != null && !IsComment(line) && line.Trim().Length > 0)
                {
                    if (line.Length > LongestLine || part.Lines.Count == MostLines)
                    {
                        throw new SetupException("The mod in the override folder has a description that is too long, in " + file + ".");
                    }
                    part.Lines.Add(line.Trim());
                }
            }
            return parts;
        }

        private void Describe(string name, List<string> fallback)
        {
            foreach (string language in Languages())
            {
                string own = source + language + "/" + name;
                string english = source + "language_en/" + name;
                string file = File.Exists(game.At(own)) ? own : english;
                if (File.Exists(game.At(file)))
                {
                    Keep(language + "/" + name, file);
                }
                else
                {
                    Put(language + "/" + name, fallback);
                }
            }
        }

        private List<string> Languages()
        {
            List<string> languages = new List<string>();
            foreach (string folder in Directory.GetDirectories(game.At(DotMod), "language_*"))
            {
                languages.Add(Path.GetFileName(folder));
            }
            return languages;
        }

        /// <summary>Copies the pictures and sounds that these lines name, if the mod brings them itself.</summary>
        private void CopyMedia(List<string> lines)
        {
            foreach (string line in lines)
            {
                if (!line.Contains("="))
                {
                    continue;
                }
                foreach (string value in Value(line).Split(',', '|'))
                {
                    string name = value.Trim();
                    if (Media.IsMatch(name) && IsPlainPath(name))
                    {
                        Copy(name, null);
                    }
                }
            }
        }

        private void Copy(string name, string instead)
        {
            if (output.ContainsKey(name))
            {
                return; // Many lines can name the same picture.
            }
            string from = File.Exists(game.At(source + name)) ? source + name : instead;
            if (from != null && File.Exists(game.At(from)))
            {
                Keep(name, from);
            }
        }

        private void Keep(string name, string from)
        {
            string path = game.At(from);
            Count(new FileInfo(path).Length); // Before it is read.
            output[name] = File.ReadAllBytes(path);
        }

        private void Put(string name, List<string> lines)
        {
            byte[] content = Utf8.GetBytes(string.Join("\r\n", lines.ToArray()) + "\r\n");
            Count(content.Length);
            output[name] = content;
        }

        private void Count(long bytes)
        {
            outputSize += bytes;
            if (outputSize > MostOutput)
            {
                throw new SetupException("The mod in the override folder is too large to convert. Nothing was changed.");
            }
        }

        private string[] Lines(string name)
        {
            string path = game.At(name);
            return File.Exists(path) ? ReadLines(path) : new string[0];
        }

        private static string[] ReadLines(string path)
        {
            if (new FileInfo(path).Length > MostText)
            {
                throw new SetupException("This file is too large to be read: " + path + ".");
            }
            return File.ReadAllLines(path, Encoding.UTF8);
        }

        private static bool IsComment(string line)
        {
            return line.TrimStart().StartsWith("//", StringComparison.Ordinal);
        }

        private static string Key(string line)
        {
            int at = line.IndexOf('=');
            return at < 0 ? string.Empty : line.Substring(0, at).Trim();
        }

        private static string Value(string line)
        {
            return line.Substring(line.IndexOf('=') + 1).Trim();
        }

        private static string[] Names(string list)
        {
            return list == null ? new string[0] : Array.ConvertAll(list.Split(','), name => name.Trim());
        }
    }
}
