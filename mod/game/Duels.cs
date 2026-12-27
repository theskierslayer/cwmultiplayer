using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using CWMultiplayer.Net;
using UnityEngine;

namespace CWMultiplayer.Game
{
    /// <summary>
    /// What a duel can be made of, and how to start one. The maps are the places of the game's own single
    /// missions, and the subs are the ones its mission editor offers, so both players' games have them.
    /// </summary>
    internal static class Duels
    {
        internal sealed class Map
        {
            public int Number; // From 1, as in the game's list of single missions.
            public string Name;
            public string[] Lines; // The lines of the mission file that describe the place.
        }

        internal sealed class Sub
        {
            public string Prefab;
            public string Name;
            public string Navy;
            public float Noise; // How loud the game makes it. Newer subs are quieter.
        }

        private static readonly string[] PlaceKeys =
        {
            "LoadoutType", // DotMod needs this one before PlayerVessels.
            "UseTerrain", "MapCoordinates", "MapNavigationData", "MapElevationData", "WorldObjectsData",
            "Date", "Hemisphere", "CommanderName", "CommanderFleetName",
        };

        internal static readonly string[] Times = { "Dawn", "Day", "Dusk", "Night" };
        private static readonly string[] Hours = { "0800", "1200", "1700", "0000" };

        private static List<Map> maps;
        private static List<Sub> subs;
        private static int oceanSeed;

        /// <summary>Set from the start button until the mission is loaded, otherwise 0.</summary>
        internal static int Loading { get; private set; }

        internal static List<Map> Maps { get { Load(); return maps; } }

        internal static List<Sub> Subs { get { Load(); return subs; } }

        internal static string[] Weathers { get { return Sensors.weather; } }

        internal static string[] Seas { get { return Sensors.seaStates; } }

        internal static string[] Layers { get { return Sensors.strengthTypes; } }

        internal static Map Find(BattleSettings duel)
        {
            return Maps.Find(map => map.Number == duel.Map);
        }

        /// <summary>Whether this game has everything the duel names. A faulty friend could send anything.</summary>
        internal static bool IsKnown(BattleSettings duel)
        {
            return Find(duel) != null && Subs.Count > 0
                && (duel.IsDuel || Array.TrueForAll(duel.Enemies, enemy => enemy < Subs.Count)) && duel.Time < Times.Length && duel.Weather < Weathers.Length
                && duel.Sea < Seas.Length && duel.Layer < Layers.Length;
        }

        internal static Sub SubAt(int place)
        {
            return Subs[place < Subs.Count ? place : 0];
        }

        /// <summary>What each side starts with: the pair the game's own duel is known for, if it is there.</summary>
        internal static int DefaultSub(bool host)
        {
            string wanted = host ? "ssn_los_angeles" : "ssn_victor3";
            int place = Subs.FindIndex(sub => sub.Prefab.EndsWith(wanted, StringComparison.Ordinal));
            return place < 0 ? 0 : place;
        }

        internal static BattleSettings Default()
        {
            Map first = Maps.Find(map => map.Name.StartsWith("The Duel", StringComparison.Ordinal))
                ?? (Maps.Count > 0 ? Maps[0] : null);
            return new BattleSettings
            {
                Map = (ushort)(first == null ? 0 : first.Number),
                Time = 1,
                Layer = (byte)(Layers.Length / 2),
                Seed = BitConverter.ToInt32(Wire.RandomBytes(4), 0) | 1, // Never 0, which means none.
            };
        }

        /// <summary>Takes the same steps as the game's mission editor does when its player presses start.</summary>
        internal static void Start(BattleSettings duel, string mySub, params string[] enemies)
        {
            UIFunctions ui = UIFunctions.globaluifunctions;
            MissionManager manager = ui.missionmanager;
            LevelLoadData level = ui.levelloadmanager.levelloaddata;
            manager.InitialiseMissionList("SINGLE");
            manager.currentMissionID = 0;
            ui.selectionGroupText.text = null;
            // Whales, merchants and fishing boats would be different ones in each game.
            level.noOtherVessels = true;
            ui.textparser.PopulateLevelLoadData(string.Empty,
                Compose(duel, mySub, enemies));
            level.combatLocation = string.Empty;
            Loading = duel.Map;
            oceanSeed = duel.Seed;
            manager.SelectShip(); // Accepts the sub by itself, because there is only one.
            manager.SelectShipAccept();
        }

        internal static void Loaded()
        {
            Loading = 0;
            oceanSeed = 0;
            UIFunctions.globaluifunctions.levelloadmanager.levelloaddata.noOtherVessels = false;
        }

        /// <summary>Called around the game's own dice rolls for the sonar layer and convergence zones.</summary>
        internal static void BeforeOcean()
        {
            if (oceanSeed != 0)
            {
                UnityEngine.Random.InitState(oceanSeed);
            }
        }

        internal static void AfterOcean()
        {
            if (oceanSeed != 0)
            {
                UnityEngine.Random.InitState(System.Environment.TickCount);
            }
        }

        private static SensorManager Sensors
        {
            get { return UIFunctions.globaluifunctions.playerfunctions.sensormanager; }
        }

        private static string[] Compose(BattleSettings duel, string mine, string[] enemies)
        {
            List<string> lines = new List<string>(Find(duel).Lines);
            lines.AddRange(new[]
            {
                "Time=" + Hours[duel.Time],
                "UsePresetEnvironment=TRUE",
                "Weather=" + Weathers[duel.Weather],
                "SeaState=" + Seas[duel.Sea],
                "DuctStrength=" + Layers[Layers.Length / 2],
                "LayerStrength=" + Layers[duel.Layer],
                "ForcePackIce=FALSE", // Only DotMod knows it, and it remembers it from the mission before.
                // One group for each enemy, so that the game makes exactly these.
                "NumberOfEnemyUnits=" + ForEach(enemies, "1-1"),
                "CombatBehaviour=" + ForEach(enemies, "OFFENSIVE"),
                "EnemyUnitMissionCritical=" + ForEach(enemies, "TRUE"),
                "EnemyShipClasses=" + string.Join(",", enemies),
                "FormationCruiseSpeed=5",
                "NumberOfHelicopters=0",
                "NumberOfAircraft=0",
                "PlayerVessels=" + mine,
            });
            return lines.ToArray();
        }

        private static string ForEach(string[] enemies, string value)
        {
            return string.Join(",", Array.ConvertAll(enemies, enemy => value));
        }

        private static void Load()
        {
            if (maps != null)
            {
                return;
            }
            maps = new List<Map>();
            subs = new List<Sub>();
            try
            {
                LoadMaps();
                LoadSubs();
            }
            catch (Exception e)
            {
                Log.Error("duel maker: the game's lists cannot be read: " + e);
            }
            Log.Info("duel maker: " + maps.Count + " maps, " + subs.Count + " subs");
        }

        private static void LoadMaps()
        {
            TextParser parser = UIFunctions.globaluifunctions.textparser;
            // DotMod keeps the missions in a folder of their own.
            string folder = typeof(Vessel).Assembly.GetType("DotModMenuController") == null ? "" : "missions/single/";
            string[] names = parser.OpenTextDataFile(parser.GetFilePathFromString("language/mission/missions_single"));
            List<string> places = new List<string>();
            // A mission can need a sea that is a separate download. The mission editor only has seas that are there.
            List<string> seas = new List<string>();
            foreach (string line in parser.OpenTextDataFile("editor"))
            {
                string[] parts = line.Split('=');
                if (parts.Length == 2 && parts[0].Trim() == "MapElevationData")
                {
                    seas.Add(parts[1].Trim());
                }
            }
            for (int i = 0; i < names.Length; i++)
            {
                string name = Regex.Replace(names[i], "<[^>]*>", string.Empty).Trim().Trim('\uFEFF');
                string[] file = name.Length == 0 ? null
                    : parser.OpenTextDataFile(folder + "single" + (i + 1).ToString("000"));
                if (file == null)
                {
                    continue;
                }
                Dictionary<string, string> values = Values(file);
                string place, sea, depths;
                if (!values.TryGetValue("MapCoordinates", out place) || !values.TryGetValue("MapNavigationData", out sea)
                    || !values.ContainsKey("Date") || !values.ContainsKey("Hemisphere") || places.Contains(sea + place)
                    || folder.Length == 0 && values.TryGetValue("MapElevationData", out depths) && !seas.Contains(depths))
                {
                    continue;
                }
                places.Add(sea + place);
                List<string> lines = new List<string>();
                foreach (string key in PlaceKeys)
                {
                    if (values.ContainsKey(key))
                    {
                        lines.Add(key + "=" + values[key]);
                    }
                }
                maps.Add(new Map { Number = i + 1, Name = name + " (" + SeaName(sea) + ")", Lines = lines.ToArray() });
            }
        }

        /// <summary>Submarines that the mission editor offers both to the player and as an opponent.</summary>
        private static void LoadSubs()
        {
            TextParser parser = UIFunctions.globaluifunctions.textparser;
            List<string> mine = new List<string>();
            List<string> opponents = new List<string>();
            foreach (string line in parser.OpenTextDataFile("editor"))
            {
                string[] parts = line.Split('=');
                if (parts.Length != 2)
                {
                    continue;
                }
                if (parts[0].Trim() == "PlayerVessels")
                {
                    AddNames(mine, parts[1]);
                }
                else if (parts[0].Trim() == "VesselsAndTraffic")
                {
                    string others;
                    string[] file = parser.OpenTextDataFile(parser.GetFilePathFromString(parts[1].Trim()));
                    if (file != null && Values(file).TryGetValue("OtherVessels", out others))
                    {
                        AddNames(opponents, others);
                    }
                }
            }
            foreach (DatabaseShipData ship in UIFunctions.globaluifunctions.database.databaseshipdata)
            {
                if (ship != null && ship.shipType == "SUBMARINE" && subs.Count < byte.MaxValue
                    && mine.Contains(ship.shipPrefabName) && opponents.Contains(ship.shipPrefabName))
                {
                    subs.Add(new Sub
                    {
                        Prefab = ship.shipPrefabName,
                        Name = NameOf(ship),
                        Navy = ship.shipPrefabName.Split('_')[0].ToUpper(),
                        Noise = ship.selfnoise,
                    });
                }
            }
            subs.Sort((a, b) => string.CompareOrdinal(a.Prefab, b.Prefab)); // Keeps each navy together.
        }

        private static void AddNames(List<string> list, string names)
        {
            foreach (string name in names.Split(','))
            {
                list.Add(name.Trim());
            }
        }

        private static Dictionary<string, string> Values(string[] lines)
        {
            Dictionary<string, string> values = new Dictionary<string, string>();
            foreach (string line in lines)
            {
                string[] parts = line.Split('=');
                if (parts.Length == 2)
                {
                    values[parts[0].Trim().Trim('\uFEFF')] = parts[1].Trim();
                }
            }
            return values;
        }

        /// <summary>For example "USN Los Angeles 1984". File names carry the navy and often the year.</summary>
        private static string NameOf(DatabaseShipData ship)
        {
            StringBuilder name = new StringBuilder();
            string[] parts = ship.shipPrefabName.Split('_');
            name.Append(parts[0].ToUpper()).Append(' ').Append(ship.shipclass);
            foreach (string part in parts)
            {
                int year;
                if (part.Length == 2 && int.TryParse(part, out year))
                {
                    name.Append(' ').Append(year < 50 ? 2000 + year : 1900 + year);
                }
            }
            return name.ToString();
        }

        private static string SeaName(string path)
        {
            string[] words = path.Substring(path.LastIndexOf('/') + 1).Replace("_navmap", string.Empty).Split('_');
            return string.Join(" ", Array.ConvertAll(words,
                word => word.Length == 0 ? word : char.ToUpper(word[0]) + word.Substring(1)));
        }
    }
}
