using System;
using System.IO;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace CWMultiplayer.Game
{
    /// <summary>
    /// Two players meet in a session, and fight each other or the computer in the same mission.
    /// </summary>
    [BepInPlugin(Id, "CW Multiplayer", Version)]
    public class MultiplayerPlugin : BaseUnityPlugin
    {
        internal const string Id = "theskierslayer.cwmultiplayer";
        internal const string Version = "0.17.0";

        internal static Multiplayer Match;

        private const float MessageSeconds = 8f;
        private const float LogSeconds = 5f;

        private SteamFriends steam;
        private MainMenu menu;
        private DepthAlarm alarm;
        private string message = string.Empty;
        private float messageUntil;
        private float nextLog;

        private void Awake()
        {
            Log.Target = Logger;
            string dotMod = Path.Combine(Application.streamingAssetsPath, "dotmod");
            Log.Info("Game " + GameDataManager.gameVersion
                + ", Unity " + Application.unityVersion
                + ", code id " + typeof(Vessel).Module.ModuleVersionId
                + ", DotMod folder present: " + Directory.Exists(dotMod));

            steam = new SteamFriends(Show, () => Time.realtimeSinceStartup);
            Match = new Multiplayer(Show, steam, new Campaign(Config));
            menu = new MainMenu(Match, () => message);
            alarm = new DepthAlarm(gameObject);
            int failed = Hooks.Install(new Harmony(Id), Log.Info, Log.Error);
            Log.Info(failed == 0 ? "MOD READY" : "MOD LOADED WITH " + failed + " FAILED HOOKS");
            try
            {
                steam.Start(Path.GetDirectoryName(Info.Location));
            }
            catch (Exception e)
            {
                // Steam is optional: join codes work without it.
                Log.Error("Steam: failed to start: " + e);
            }
            // Only DotMod's game code has this class, and it cannot work without its folder.
            if (typeof(Vessel).Assembly.GetType("AddFields") != null && !Directory.Exists(dotMod))
            {
                Show("DotMod is only half removed, so the game cannot load. Close it and run the CW Multiplayer installer.");
                messageUntil = float.MaxValue;
            }
        }

        private void OnApplicationQuit()
        {
            Match.Quit();
            steam.Stop();
        }

        private void OnGUI()
        {
            menu.Draw();
            alarm.Draw();
            Match.Draw();
            if (Time.realtimeSinceStartup < messageUntil)
            {
                GUIStyle style = new GUIStyle(GUI.skin.box) { wordWrap = true };
                GUI.Box(new Rect(10f, 10f, 720f, style.CalcHeight(new GUIContent(message), 720f)), message, style);
            }
        }

        private void Show(string text)
        {
            Log.Info(text);
            message = text;
            messageUntil = Time.realtimeSinceStartup + Math.Max(MessageSeconds, text.Length / 12f); // Time to read it.
        }

        private void Update()
        {
            steam.Update();
            Match.Update();
            menu.Update();
            alarm.Update();
            Depths.Update();
            if (Log.On && Time.realtimeSinceStartup >= nextLog)
            {
                nextLog = Time.realtimeSinceStartup + LogSeconds;
                if (Match.Friend != null && RemoteSub.Body != null && RemoteSub.Player != null)
                {
                    string sunkBy = UIFunctions.globaluifunctions.playerfunctions.playerSunkBy;
                    Log.Info("you " + RemoteSub.Describe(RemoteSub.Player)
                        + (string.IsNullOrEmpty(sunkBy) ? string.Empty : " sunk by " + sunkBy)
                        + " | friend " + RemoteSub.Describe(RemoteSub.Body));
                }
            }
        }

        private void FixedUpdate()
        {
            Match.FixedUpdate();
        }
    }

    /// <summary>
    /// Hooks are attached by name at run time, one at a time, so the same file works with the
    /// plain game and with mods that replace Assembly-CSharp.dll, and a miss is reported.
    /// </summary>
    public static class Hooks
    {
        private static string lastMessage;

        private static readonly string[][] Table =
        {
            // type, method, hook, kind
            new[] { "LevelLoadManager", "LoadLevel", "MissionLoaded", "postfix" },
            new[] { "VesselMovement", "MoveVessel", "SkipForPuppet", "prefix" },
            new[] { "VesselMovement", "TranslateShipForward", "SkipForPuppet", "prefix" },
            new[] { "PlayerFunctions", "SetTimeCompression", "BlockTimeCompression", "prefix" },
            new[] { "Enemy_Torpedo", "FireTorpedo", "BlockPuppetTorpedo", "prefix" },
            new[] { "Enemy_Missile", "LaunchMissile", "BlockPuppetMissile", "prefix" },
            new[] { "Torpedo", "SetTorpedoTargetsList", "SpareComrade", "postfix" },
            new[] { "Compartment", "SinkShip", "VesselSunk", "postfix" },
            new[] { "Compartment", "OnTriggerEnter", "DecideHit", "prefix" },
            new[] { "Torpedo", "FixedUpdate", "StepCopy", "prefix" },
            new[] { "Torpedo", "TranslateTorpedoForward", "SkipForCopy", "prefix" },
            new[] { "SensorManager", "InitialiseOceanCharacteristics", "BeforeOcean", "prefix" },
            new[] { "SensorManager", "InitialiseOceanCharacteristics", "AfterOcean", "postfix" },
            new[] { "PlayerFunctions", "PlayerMessage", "GameMessage", "prefix" },
            new[] { "SensorManager", "AddNoiseMakerToArray", "CountermeasureMade", "postfix" },
        };

        public static int Install(Harmony harmony, Action<object> info, Action<object> error)
        {
            int failed = 0;
            foreach (string[] row in Table)
            {
                string name = row[0] + "." + row[1];
                try
                {
                    Type type = typeof(Vessel).Assembly.GetType(row[0], true);
                    MethodInfo target = AccessTools.Method(type, row[1], null, null);
                    if (target == null)
                    {
                        throw new MissingMethodException(row[0], row[1]);
                    }
                    HarmonyMethod hook = new HarmonyMethod(typeof(Hooks).GetMethod(row[2],
                        BindingFlags.Static | BindingFlags.NonPublic));
                    bool prefix = row[3] == "prefix";
                    harmony.Patch(target, prefix ? hook : null, prefix ? null : hook, null, null, null);
                    info("hook ok: " + name);
                }
                catch (Exception e)
                {
                    failed++;
                    error("hook FAILED: " + name + ": " + e);
                }
            }
            return failed;
        }

        private static void MissionLoaded()
        {
            foreach (Vessel[] side in new[] { GameDataManager.playervesselsonlevel, GameDataManager.enemyvesselsonlevel })
            {
                foreach (Vessel vessel in side)
                {
                    Depths.Apply(vessel);
                }
            }
            MultiplayerPlugin.Match.MissionLoaded();
            Vessel player = RemoteSub.Player;
            Log.Info("mission loaded, you " + (player == null ? "none" : RemoteSub.Describe(player)));
            foreach (Vessel enemy in GameDataManager.enemyvesselsonlevel)
            {
                if (enemy != null)
                {
                    Log.Info("  other vessel " + RemoteSub.Describe(enemy));
                }
            }
        }

        private static bool SkipForPuppet(VesselMovement __instance)
        {
            return !IsPuppet(__instance.parentVessel);
        }

        /// <summary>Whether the friend's game moves this sub: the friend's own, or an enemy it commands.</summary>
        private static bool IsPuppet(Vessel vessel)
        {
            return vessel != null && (vessel == RemoteSub.Vessel || EnemySubs.IsPuppet(vessel));
        }

        // Only refuses to switch compression on; the game must still be able to switch it off.
        private static bool BlockTimeCompression(PlayerFunctions __instance)
        {
            return RemoteSub.Vessel == null || __instance.timeCompressionToggle != 0;
        }

        private static bool BlockPuppetTorpedo(Enemy_Torpedo __instance)
        {
            return !IsPuppet(__instance.vesselmovement.parentVessel);
        }

        private static bool BlockPuppetMissile(Enemy_Missile __instance)
        {
            return !IsPuppet(__instance.vesselmovement.parentVessel);
        }

        /// <summary>In a campaign the player's own torpedoes do not go after the friend's sub.</summary>
        private static void SpareComrade(Torpedo __instance)
        {
            if (EnemySubs.Any && RemoteSub.Body != null && __instance.vesselFiredFrom == RemoteSub.Player)
            {
                __instance.targetsList.Remove(RemoteSub.Body.transform);
            }
        }

        /// <summary>
        /// Only the game that commands a sub works out its damage. Here, torpedoes therefore pass through the
        /// subs of the friend's game, and hits by copies on the subs of this game are noted for their owner.
        /// </summary>
        private static bool DecideHit(Compartment __instance, Collider otherObject)
        {
            Torpedo weapon = otherObject.GetComponent<Torpedo>();
            if (weapon == null || MultiplayerPlugin.Match.Friend == null)
            {
                return true;
            }
            Vessel struck = __instance.activeVessel;
            if (IsPuppet(struck) || struck == RemoteSub.Player && SharedWeapons.IsFriendly(weapon))
            {
                return false;
            }
            if (struck == RemoteSub.Player || EnemySubs.Any)
            {
                SharedWeapons.Struck(weapon);
            }
            return true;
        }

        private static bool StepCopy(Torpedo __instance)
        {
            try
            {
                return !SharedWeapons.Step(__instance, Time.realtimeSinceStartup, Time.deltaTime);
            }
            catch (Exception problem)
            {
                // Otherwise the same error would come back many times a second. The game now ends this weapon.
                Log.Error("friend's weapon cannot be moved: " + problem);
                __instance.destroyMe = true;
                return true;
            }
        }

        private static bool SkipForCopy(Torpedo __instance)
        {
            return !SharedWeapons.IsCopy(__instance);
        }

        private static void CountermeasureMade(Noisemaker objectToAdd)
        {
            MultiplayerPlugin.Match.CountermeasureMade(objectToAdd);
        }

        private static void BeforeOcean()
        {
            Duels.BeforeOcean();
        }

        private static void AfterOcean()
        {
            Duels.AfterOcean();
        }

        /// <summary>Copies the game's own message log, which has the torpedo warnings, into ours.</summary>
        private static void GameMessage(string message)
        {
            if (Log.On && message != lastMessage)
            {
                lastMessage = message;
                Log.Info("game message: " + message);
            }
        }

        private static void VesselSunk(Vessel vesselToSink)
        {
            Log.Info("vessel sunk: " + RemoteSub.Describe(vesselToSink));
        }
    }
}
