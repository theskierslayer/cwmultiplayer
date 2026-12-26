using System.Collections.Generic;
using UnityEngine;

namespace CWMultiplayer.Probe
{
    /// <summary>
    /// Published diving depths in place of the game's own. Real figures are secret or disputed, so these are
    /// the best public estimates: docs/depths.md names the source and the reasoning for each class. The game's
    /// files are not changed, and there is no luck in the crush depth any more, so both players get the same.
    /// </summary>
    internal static class Depths
    {
        private struct Limit
        {
            public float Test, Crush; // feet
        }

        // By class, without navy, year and hull type: usn_99_ssn_seawolf is "seawolf".
        private static readonly Dictionary<string, Limit> Known = new Dictionary<string, Limit>();

        private static DatabaseShipData[] done;

        static Depths()
        {
            // United States
            Add(400, 600, "guppy_2a", "guppy", "guppy_tench");
            Add(700, 1050, "barbel", "nautilus", "skipjack", "george_washington");
            Add(1300, 1950, "permit", "narwhal", "ohio");
            Add(1320, 1980, "sturgeon");
            Add(950, 1475, "los_angeles", "los_angeles_flt2", "los_angeles_flt3");
            Add(1600, 2400, "seawolf", "virginia");
            // Soviet Union, Russia and China
            Add(656, 853, "whiskey", "zulu");
            Add(919, 1194, "foxtrot");
            Add(984, 1280, "romeo", "tango", "kilo", "juliet", "golf", "november", "echo2", "charlie1", "charlie2",
                "ming", "song", "han", "xia");
            Add(1312, 1706, "victor1", "victor2", "victor3", "alfa", "yankee", "delta3", "delta4");
            Add(1312, 1804, "papa");
            Add(1640, 2133, "oscar", "typhoon");
            Add(1969, 2559, "sierra", "akula1", "yasen");
            Add(4101, 4921, "mike");
            // United Kingdom
            Add(650, 1138, "oberon");
            Add(755, 1321, "dreadnought", "valiant", "churchill", "resolution");
            Add(1125, 1969, "trafalgar");
            // Others
            Add(590, 1181, "kobben");
            Add(722, 1083, "zwaardvis");
            Add(984, 1476, "dolfijn");
        }

        /// <summary>The game reads its ship list again each time it goes back to the main menu.</summary>
        internal static void Update()
        {
            UIFunctions ui = UIFunctions.globaluifunctions;
            DatabaseShipData[] ships = ui == null || ui.database == null ? null : ui.database.databaseshipdata;
            if (ships == null || ships == done || ships.Length == 0
                || System.Array.Exists(ships, ship => ship == null || ship.shipType == null))
            {
                return;
            }
            done = ships;
            int changed = 0;
            List<string> unknown = new List<string>();
            foreach (DatabaseShipData ship in ships)
            {
                Limit limit;
                if (ship.shipType != "SUBMARINE")
                {
                    continue;
                }
                if (!Known.TryGetValue(ClassOf(ship.shipPrefabName), out limit))
                {
                    unknown.Add(ship.shipPrefabName);
                    continue;
                }
                ship.testDepth = limit.Test;
                ship.actualTestDepth = 1000f - limit.Test / GameDataManager.unitsToFeet;
                changed++;
            }
            ProbePlugin.Log.LogInfo("depths: published figures for " + changed + " subs, the game's own for "
                + (unknown.Count == 0 ? "none" : string.Join(", ", unknown.ToArray())));
        }

        /// <summary>The game rolls a crush depth for each sub as it places it. This replaces the roll.</summary>
        internal static void Apply(Vessel sub)
        {
            Limit limit;
            if (sub != null && sub.databaseshipdata.shipType == "SUBMARINE"
                && Known.TryGetValue(ClassOf(sub.databaseshipdata.shipPrefabName), out limit))
            {
                sub.vesselmovement.crushDepth = 1000f - limit.Crush / GameDataManager.unitsToFeet;
                sub.vesselmovement.currentCrushDepth = sub.vesselmovement.crushDepth;
            }
        }

        private static void Add(float test, float crush, params string[] classes)
        {
            foreach (string name in classes)
            {
                Known.Add(name, new Limit { Test = test, Crush = crush });
            }
        }

        internal static string ClassOf(string prefab)
        {
            string[] parts = prefab.Split('_');
            List<string> name = new List<string>();
            for (int i = 1; i < parts.Length; i++)
            {
                int year;
                bool hullType = parts[i].StartsWith("ss", System.StringComparison.Ordinal) && parts[i].Length <= 4;
                if (!hullType && !int.TryParse(parts[i], out year))
                {
                    name.Add(parts[i]);
                }
            }
            return string.Join("_", name.ToArray());
        }
    }
}
