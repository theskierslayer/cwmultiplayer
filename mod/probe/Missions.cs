using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace CWMultiplayer.Probe
{
    /// <summary>The single missions that work for two players, and how to start one without the game's menus.</summary>
    internal static class Missions
    {
        internal sealed class Entry
        {
            public int Number; // From 1, as in the game's list and file names.
            public string Name;
            public int[] Subs; // The ship numbers a player can choose from.

            internal string SubName(int choice)
            {
                return UIFunctions.globaluifunctions.database.databaseshipdata[Ship(choice)].shipclass;
            }

            /// <summary>The first one stands in for a choice that does not exist, which only a faulty friend sends.</summary>
            internal int Ship(int choice)
            {
                return Subs[choice < Subs.Length ? choice : 0];
            }
        }

        private static List<Entry> list;

        internal static List<Entry> All
        {
            get { return list ?? (list = Load()); }
        }

        internal static Entry Find(int number)
        {
            return All.Find(entry => entry.Number == number);
        }

        /// <summary>
        /// Takes the same steps as a player who clicks through the menus: pick the mission, pick the sub, accept.
        /// </summary>
        internal static void Start(Entry mission, int choice)
        {
            UIFunctions ui = UIFunctions.globaluifunctions;
            MissionManager manager = ui.missionmanager;
            manager.InitialiseMissionList("SINGLE");
            manager.SetMissionNumber(mission.Number - 1);
            manager.SelectShip();
            if (!manager.assignedShip) // The game assigns it by itself when there is only one.
            {
                ui.levelloadmanager.currentMuseumItem = mission.Ship(choice);
                manager.SelectShipAccept();
            }
            manager.SelectShipAccept();
        }

        private static List<Entry> Load()
        {
            List<Entry> found = new List<Entry>();
            TextParser parser = UIFunctions.globaluifunctions.textparser;
            // DotMod keeps the missions in a folder of their own.
            string folder = typeof(Vessel).Assembly.GetType("DotModMenuController") == null ? "" : "missions/single/";
            string[] names = parser.OpenTextDataFile(parser.GetFilePathFromString("language/mission/missions_single"));
            for (int i = 0; names != null && i < names.Length; i++)
            {
                string name = Regex.Replace(names[i], "<[^>]*>", string.Empty).Trim().Trim('\uFEFF');
                if (name.Length == 0)
                {
                    continue;
                }
                try
                {
                    string[] lines = parser.OpenTextDataFile(folder + "single" + (i + 1).ToString("000"));
                    int[] subs = lines == null ? null : SubsForTwo(lines);
                    if (subs != null)
                    {
                        found.Add(new Entry { Number = i + 1, Name = name, Subs = subs });
                    }
                }
                catch (Exception e)
                {
                    ProbePlugin.Log.LogWarning("mission " + (i + 1) + " cannot be read: " + e.Message);
                }
            }
            ProbePlugin.Log.LogInfo("missions for two: "
                + string.Join(", ", found.ConvertAll(entry => entry.Number + " " + entry.Name).ToArray()));
            return found;
        }

        /// <summary>
        /// The player's subs, or null when the mission does not suit two players: there must be exactly one enemy,
        /// always a submarine, because each game would run any other ship or aircraft in its own way.
        /// </summary>
        private static int[] SubsForTwo(string[] lines)
        {
            Dictionary<string, string> values = new Dictionary<string, string>();
            foreach (string line in lines)
            {
                string[] parts = line.Split('=');
                if (parts.Length == 2)
                {
                    values[parts[0].Trim()] = parts[1].Trim();
                }
            }
            string enemies, aircraft, helicopters, players;
            if (!values.TryGetValue("NumberOfEnemyUnits", out enemies) || enemies != "1-1"
                || values.TryGetValue("NumberOfAircraft", out aircraft) && aircraft != "0"
                || values.TryGetValue("NumberOfHelicopters", out helicopters) && helicopters != "0"
                || !values.TryGetValue("EnemyShipClasses", out enemies)
                || !values.TryGetValue("PlayerVessels", out players))
            {
                return null;
            }
            int[] ships = Submarines(players.Split(','));
            // The game takes the first group when there are more groups than units.
            return ships != null && Submarines(enemies.Split(',')[0].Split('|')) != null ? ships : null;
        }

        /// <summary>The ship numbers, or null if one of them is unknown or not a submarine.</summary>
        private static int[] Submarines(string[] names)
        {
            DatabaseShipData[] ships = UIFunctions.globaluifunctions.database.databaseshipdata;
            int[] numbers = new int[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                numbers[i] = Array.FindIndex(ships, ship => ship != null && ship.shipPrefabName == names[i].Trim());
                if (numbers[i] < 0 || ships[numbers[i]].shipType != "SUBMARINE")
                {
                    return null;
                }
            }
            return numbers;
        }
    }
}
