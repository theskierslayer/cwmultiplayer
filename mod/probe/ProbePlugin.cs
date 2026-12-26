using System;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace CWMultiplayer.Probe
{
    /// <summary>
    /// Feasibility test, not the multiplayer mod. In the real game it checks that we can take an
    /// enemy sub away from the AI and drive it (F11), that Steam invites open (Ctrl+F11), and
    /// where fired torpedoes are aimed.
    /// </summary>
    [BepInPlugin("theskierslayer.cwmultiplayer.probe", "CW Multiplayer Probe", "0.2.0")]
    public class ProbePlugin : BaseUnityPlugin
    {
        internal static ManualLogSource Log;

        // About 1500 yards to starboard (one world unit is roughly 75 yards). Closer than 1000 yards
        // the game shortens the waypoint of a selected contact to 100 yards.
        private const float SideOffset = 20f;
        private const float MessageSeconds = 6f;

        private SteamInvites steam;
        private string message = string.Empty;
        private float messageUntil;

        private float logTimer;

        private void Awake()
        {
            Log = Logger;
            string dotMod = Path.Combine(Application.streamingAssetsPath, "dotmod");
            Log.LogInfo("Game " + GameDataManager.gameVersion
                + ", Unity " + Application.unityVersion
                + ", code id " + typeof(Vessel).Module.ModuleVersionId
                + ", DotMod folder present: " + Directory.Exists(dotMod));
            int failed = Hooks.Install(new Harmony("theskierslayer.cwmultiplayer.probe"), Log.LogInfo, Log.LogError);
            Log.LogInfo(failed == 0 ? "PROBE READY" : "PROBE LOADED WITH " + failed + " FAILED HOOKS");

            steam = new SteamInvites(Show);
            try
            {
                steam.Start(Path.GetDirectoryName(Info.Location));
            }
            catch (Exception e)
            {
                // Steam is optional: the rest of the test must still run without it.
                Log.LogError("Steam: failed to start: " + e);
            }
        }

        private void OnApplicationQuit()
        {
            steam.Stop();
        }

        private void OnGUI()
        {
            if (Time.realtimeSinceStartup < messageUntil)
            {
                GUI.Box(new Rect(10f, 10f, 620f, 26f), message);
            }
        }

        private void Show(string text)
        {
            Log.LogInfo(text);
            message = "CW Multiplayer test: " + text;
            messageUntil = Time.realtimeSinceStartup + MessageSeconds;
        }

        private void Update()
        {
            steam.Update();
            if (Input.GetKeyDown(KeyCode.F11))
            {
                if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl))
                {
                    steam.Invite();
                }
                else
                {
                    TogglePuppet();
                }
            }
        }

        private void FixedUpdate()
        {
            TorpedoTrace.Tick(Time.deltaTime);
            Vessel puppet = Puppet.Current;
            Vessel player = Puppet.Player;
            if (puppet == null || player == null)
            {
                return;
            }
            Puppet.CopyFrom(player, SideOffset);

            logTimer += Time.deltaTime;
            if (logTimer >= 5f)
            {
                logTimer = 0f;
                Log.LogInfo("player " + Puppet.Describe(player) + " | puppet " + Puppet.Describe(puppet));
            }
        }

        private void TogglePuppet()
        {
            if (Puppet.Current != null)
            {
                Puppet.Release();
                Show("Puppet released, AI is back in control");
                return;
            }
            Show(Puppet.TakeFirstEnemySub()
                ? "PUPPET ON: the enemy sub now copies your course, speed and depth"
                : "No living enemy submarine in this mission");
        }
    }

    /// <summary>An enemy vessel whose movement comes from us instead of from the AI.</summary>
    internal static class Puppet
    {
        internal static Vessel Current;

        internal static Vessel Player
        {
            get
            {
                Vessel[] list = GameDataManager.playervesselsonlevel;
                return list != null && list.Length > 0 ? list[0] : null;
            }
        }

        internal static bool Is(VesselMovement movement)
        {
            return Current != null && movement.parentVessel == Current;
        }

        internal static bool TakeFirstEnemySub()
        {
            Vessel[] enemies = GameDataManager.enemyvesselsonlevel;
            if (Player == null || enemies == null)
            {
                return false;
            }
            foreach (Vessel enemy in enemies)
            {
                if (enemy != null && !enemy.isSinking && enemy.databaseshipdata.shipType == "SUBMARINE")
                {
                    enemy.vesselai.enabled = false;
                    enemy.vesselmovement.isCruising = false;
                    Current = enemy;
                    return true;
                }
            }
            return false;
        }

        internal static void Release()
        {
            if (Current != null && !Current.isSinking)
            {
                Current.vesselai.enabled = true;
            }
            Current = null;
        }

        internal static void CopyFrom(Vessel player, float sideOffset)
        {
            if (Current.isSinking)
            {
                Current = null;
                return;
            }
            Transform source = player.transform;
            Vector3 side = Quaternion.Euler(0f, source.eulerAngles.y, 0f) * Vector3.right;
            Current.transform.position = source.position + side * sideOffset;
            Current.transform.rotation = source.rotation;
            // The sonar model reads these, so the puppet also sounds right.
            Current.vesselmovement.shipSpeed.z = player.vesselmovement.shipSpeed.z;
            Current.vesselmovement.telegraphValue = player.vesselmovement.telegraphValue;
            Current.vesselmovement.isCavitating = player.vesselmovement.isCavitating;
        }

        internal static string Describe(Vessel v)
        {
            float depth = (1000f - v.transform.position.y) * GameDataManager.unitsToFeet;
            return v.databaseshipdata.shipPrefabName
                + " x=" + v.transform.position.x.ToString("0.00")
                + " z=" + v.transform.position.z.ToString("0.00")
                + " depth=" + depth.ToString("0") + "ft"
                + " hdg=" + v.transform.eulerAngles.y.ToString("0")
                + " kts=" + (v.vesselmovement.shipSpeed.z * 10f).ToString("0.0");
        }
    }

    /// <summary>
    /// Hooks are attached by name at run time, one at a time, so the same file works with the
    /// plain game and with mods that replace Assembly-CSharp.dll, and a miss is reported.
    /// </summary>
    public static class Hooks
    {
        private static readonly string[][] Table =
        {
            // type, method, hook, kind
            new[] { "LevelLoadManager", "LoadLevel", "MissionLoaded", "postfix" },
            new[] { "VesselMovement", "MoveVessel", "SkipForPuppet", "prefix" },
            new[] { "VesselMovement", "TranslateShipForward", "SkipForPuppet", "prefix" },
            new[] { "PlayerFunctions", "SetTimeCompression", "BlockTimeCompression", "prefix" },
            new[] { "WeaponSource", "SetWeaponWaypointData", "WeaponAimed", "postfix" },
            new[] { "WeaponSource", "DropNoisemaker", "PlayerNoisemaker", "postfix" },
            new[] { "Enemy_Torpedo", "FireTorpedo", "EnemyFired", "prefix" },
            new[] { "Torpedo", "DestroyTorpedo", "TorpedoGone", "prefix" },
            new[] { "Compartment", "SinkShip", "VesselSunk", "postfix" },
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
            Puppet.Current = null;
            Vessel player = Puppet.Player;
            ProbePlugin.Log.LogInfo("mission loaded, player " + (player == null ? "none" : Puppet.Describe(player)));
            foreach (Vessel enemy in GameDataManager.enemyvesselsonlevel)
            {
                if (enemy != null)
                {
                    ProbePlugin.Log.LogInfo("  other vessel " + Puppet.Describe(enemy));
                }
            }
        }

        private static bool SkipForPuppet(VesselMovement __instance)
        {
            return !Puppet.Is(__instance);
        }

        // Only refuses to switch compression on; the game must still be able to switch it off.
        private static bool BlockTimeCompression(PlayerFunctions __instance)
        {
            if (Puppet.Current == null || __instance.timeCompressionToggle != 0)
            {
                ProbePlugin.Log.LogInfo("time compression switched "
                    + (__instance.timeCompressionToggle == 0 ? "on" : "off"));
                return true;
            }
            ProbePlugin.Log.LogInfo("time compression blocked");
            return false;
        }

        private static bool EnemyFired(Enemy_Torpedo __instance)
        {
            bool puppet = Puppet.Is(__instance.vesselmovement);
            ProbePlugin.Log.LogInfo(puppet ? "puppet launch blocked" : "enemy launch requested");
            return !puppet;
        }

        private static void WeaponAimed(Torpedo torpedo)
        {
            TorpedoTrace.Launched(torpedo);
        }

        private static void PlayerNoisemaker()
        {
            ProbePlugin.Log.LogInfo("player noisemaker key");
        }

        private static void TorpedoGone(Torpedo __instance)
        {
            ProbePlugin.Log.LogInfo("weapon ended: " + __instance.databaseweapondata.weaponName
                + ", fired by side " + __instance.whichNavy);
        }

        private static void VesselSunk(Vessel vesselToSink)
        {
            ProbePlugin.Log.LogInfo("vessel sunk: " + Puppet.Describe(vesselToSink));
        }
    }
}
