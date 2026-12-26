using System.Collections.Generic;
using UnityEngine;

namespace CWMultiplayer.Probe
{
    /// <summary>Records where the player's weapons are pointed and aimed. It never steers them.</summary>
    internal static class TorpedoTrace
    {
        private const float LogEverySeconds = 2f;
        private const float StopAfterSeconds = 30f;

        private sealed class Entry
        {
            public Torpedo Weapon;
            public float Age;
            public float NextLog;
        }

        private static readonly List<Entry> Active = new List<Entry>();

        internal static void Launched(Torpedo weapon)
        {
            // The game calls this again when a wire-guided weapon gets a new waypoint.
            bool known = Active.Exists(e => e.Weapon == weapon);
            Vessel player = Puppet.Player;
            ProbePlugin.Log.LogInfo((known ? "waypoint changed: " : "launch: ") + weapon.databaseweapondata.weaponName
                + " sub hdg=" + Degrees(player.transform.eulerAngles.y)
                + " weapon hdg=" + Degrees(weapon.transform.eulerAngles.y)
                + " camera hdg=" + Degrees(UIFunctions.globaluifunctions.MainCamera.transform.eulerAngles.y)
                + " waypoint brg=" + Degrees(Bearing(player.transform.position, weapon.initialWaypointPosition))
                + " waypoint range=" + (weapon.distanceToWaypoint * GameDataManager.yardsScale).ToString("0") + "yd"
                + " map open=" + TacticalMap.tacMapEnabled
                + " F11 on=" + (Puppet.Current != null));
            if (!known)
            {
                Active.Add(new Entry { Weapon = weapon });
            }
        }

        internal static void Tick(float seconds)
        {
            for (int i = Active.Count - 1; i >= 0; i--)
            {
                Entry e = Active[i];
                e.Age += seconds;
                if (e.Weapon == null || e.Age > StopAfterSeconds)
                {
                    Active.RemoveAt(i);
                }
                else if (e.Age >= e.NextLog)
                {
                    e.NextLog += LogEverySeconds;
                    ProbePlugin.Log.LogInfo("  weapon after " + e.Age.ToString("0") + "s: hdg="
                        + Degrees(e.Weapon.transform.eulerAngles.y)
                        + " to waypoint=" + Degrees(Bearing(e.Weapon.transform.position, e.Weapon.initialWaypointPosition))
                        + " searching=" + e.Weapon.sensorsActive
                        + " on wire=" + e.Weapon.onWire);
                }
            }
        }

        private static float Bearing(Vector3 from, Vector3 to)
        {
            return Mathf.Repeat(Mathf.Atan2(to.x - from.x, to.z - from.z) * Mathf.Rad2Deg, 360f);
        }

        private static string Degrees(float value)
        {
            return value.ToString("0");
        }
    }
}
