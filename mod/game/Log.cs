using System;
using BepInEx.Logging;

namespace CWMultiplayer.Game
{
    /// <summary>
    /// The mod's log. This line is the only difference between the branches: dev has logging on, public has it
    /// off. With it off nothing is written, not even errors. Messages on the screen do not depend on it.
    /// </summary>
    internal static class Log
    {
        internal static readonly bool On = false;

        internal static ManualLogSource Target;

        internal static void Info(object text)
        {
            Write(LogLevel.Info, text);
        }

        internal static void Warning(object text)
        {
            Write(LogLevel.Warning, text);
        }

        internal static void Error(object text)
        {
            Write(LogLevel.Error, text);
        }

        private static void Write(LogLevel level, object text)
        {
            if (On && Target != null)
            {
                Target.Log(level, text);
            }
        }
    }
}
