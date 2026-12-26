using System;
using System.Reflection;
using HarmonyLib;

namespace CWMultiplayer.Probe
{
    /// <summary>
    /// The game's own Easy, Normal, Hard and Elite setting, borrowed for the length of a battle. The plain
    /// game and DotMod keep it in different places, and neither has the other's, so both are found by name.
    /// </summary>
    internal static class Difficulty
    {
        internal static readonly string[] Names = { "Easy", "Normal", "Hard", "Elite" };

        private const int PlainPlace = 3; // in optionsFloatSettings

        private static int before = -1;
        private static int borrowed;

        internal static void Use(int level)
        {
            GiveBack();
            before = Setting;
            borrowed = level;
            Apply(level);
        }

        /// <summary>Puts the player's own setting back, unless they changed it themselves in the meantime.</summary>
        internal static void GiveBack()
        {
            if (before < 0)
            {
                return;
            }
            int level = before;
            before = -1;
            if (Setting == borrowed)
            {
                Apply(level);
            }
        }

        private static void Apply(int level)
        {
            Setting = level;
            UIFunctions.globaluifunctions.textparser.ReadDifficultyData();
            ProbePlugin.Log.LogInfo("difficulty: " + Names[level]);
        }

        private static int Setting
        {
            get
            {
                object options = DotModOptions();
                int level = options == null ? (int)PlainOptions[PlainPlace]
                    : int.Parse((string)Item(options.GetType()).GetValue(options, new object[] { "difficulty" }));
                return Math.Max(0, Math.Min(Names.Length - 1, level));
            }
            set
            {
                object options = DotModOptions();
                if (options == null)
                {
                    PlainOptions[PlainPlace] = value;
                    return;
                }
                Item(options.GetType()).SetValue(options, value.ToString(), new object[] { "difficulty" });
            }
        }

        private static float[] PlainOptions
        {
            get { return (float[])AccessTools.Field(typeof(GameDataManager), "optionsFloatSettings").GetValue(null); }
        }

        /// <summary>DotMod's settingsData["Options"], or null in the plain game.</summary>
        private static object DotModOptions()
        {
            FieldInfo file = AccessTools.Field(typeof(OptionsManager), "settingsData");
            if (file == null)
            {
                return null;
            }
            object data = file.GetValue(AccessTools.Field(typeof(OptionsManager), "Instance").GetValue(null));
            return Item(data.GetType()).GetValue(data, new object[] { "Options" });
        }

        private static PropertyInfo Item(Type type)
        {
            return type.GetProperty("Item", new[] { typeof(string) });
        }
    }
}
