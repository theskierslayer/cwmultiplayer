using System;
using CWMultiplayer.Net;
using UnityEngine;

namespace CWMultiplayer.Game
{
    /// <summary>
    /// Suggestions that two players on the same side put on each other's tactical map: point at a place and press
    /// Ctrl and 1, 2 or 3. Each player has at most one marker of each kind, so nobody can fill the map.
    /// </summary>
    internal static class MapMarkers
    {
        private const int Ideas = 3;
        private const float ShownSeconds = 180f;
        private const float NewsSeconds = 20f;
        private const float SnapPixels = 30f;
        private const float QuietSeconds = 1f; // So that a friend who sends markers all the time cannot fill the log.

        private static readonly string[] Texts = { "go here", "attack this", "watch out" };

        private struct Marker
        {
            public CombatEvent What;
            public float Until; // 0 when there is none.
        }

        private static readonly Marker[] Mine = new Marker[Ideas];
        private static readonly Marker[] Theirs = new Marker[Ideas];
        private static int latest = -1;

        internal static void Forget()
        {
            Array.Clear(Mine, 0, Ideas);
            Array.Clear(Theirs, 0, Ideas);
            latest = -1;
        }

        /// <summary>Takes in a marker from the friend. Returns false when one of its kind came just before.</summary>
        internal static bool Receive(CombatEvent marker)
        {
            latest = (int)marker.Idea;
            bool news = Theirs[latest].Until - ShownSeconds + QuietSeconds < Time.realtimeSinceStartup;
            Put(Theirs, marker);
            return news;
        }

        /// <summary>Returns true when the player has just placed a marker.</summary>
        internal static bool TryPlace(out CombatEvent marker)
        {
            marker = new CombatEvent { Kind = Kind.Marker };
            if (!Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl))
            {
                return false;
            }
            int idea = Input.GetKeyDown(KeyCode.Alpha1) ? 0 : Input.GetKeyDown(KeyCode.Alpha2) ? 1
                : Input.GetKeyDown(KeyCode.Alpha3) ? 2 : -1;
            TacticalMap map = VisibleMap();
            if (idea < 0 || map == null || !map.tacMapCamera.pixelRect.Contains(Input.mousePosition))
            {
                return false;
            }
            marker.Idea = (Idea)idea;
            // The game places its own waypoints in the same way.
            RectTransform canvas = map.tacmapCanvas.transform as RectTransform;
            Vector2 point;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(canvas, Input.mousePosition,
                map.tacmapCanvas.worldCamera, out point))
            {
                return false;
            }
            Vector3 place = Layer(map).InverseTransformPoint(canvas.TransformPoint(point)) / map.zoomFactor;
            if (marker.Idea == Idea.Attack)
            {
                FindContact(map, ref place, out marker.Enemy);
            }
            marker.X = Mathf.Clamp(place.x, -5000f, 5000f);
            marker.Z = Mathf.Clamp(place.y, -5000f, 5000f);
            Put(Mine, marker);
            return true;
        }

        /// <summary>Draws the markers over the map, and below this height the help or the friend's newest marker.</summary>
        internal static void Draw(string friend, float top)
        {
            Rect line = new Rect(10f, top, 460f, 26f);
            TacticalMap map = VisibleMap();
            if (map != null)
            {
                DrawAll(map, Mine, "You: ");
                DrawAll(map, Theirs, friend + ": ");
            }
            if (latest >= 0 && Theirs[latest].Until - ShownSeconds + NewsSeconds > Time.realtimeSinceStartup)
            {
                CombatEvent news = Theirs[latest].What;
                Vector3 player = RemoteSub.Player.transform.position;
                float x = news.X - player.x;
                float z = news.Z - player.z;
                float bearing = (Mathf.Atan2(x, z) * Mathf.Rad2Deg + 360f) % 360f;
                GUI.Box(line, friend + " suggests: " + Texts[latest] + NameOf(news.Enemy) + ", bearing " + bearing.ToString("000")
                    + ", " + (Mathf.Sqrt(x * x + z * z) * GameDataManager.yardsScale).ToString("0") + " yards");
            }
            else if (map != null)
            {
                GUI.Box(line, "Point at the map: Ctrl+1 go here, Ctrl+2 attack this, Ctrl+3 watch out");
            }
        }

        private static void Put(Marker[] markers, CombatEvent marker)
        {
            markers[(int)marker.Idea] = new Marker { What = marker, Until = Time.realtimeSinceStartup + ShownSeconds };
        }

        private static void DrawAll(TacticalMap map, Marker[] markers, string who)
        {
            foreach (Marker marker in markers)
            {
                if (marker.Until <= Time.realtimeSinceStartup)
                {
                    continue;
                }
                Vector3 at = OnScreen(map, new Vector3(marker.What.X, marker.What.Z) * map.zoomFactor);
                if (map.tacMapCamera.pixelRect.Contains(at))
                {
                    float y = Screen.height - at.y;
                    GUI.Box(new Rect(at.x - 4f, y - 4f, 8f, 8f), GUIContent.none);
                    GUI.Label(new Rect(at.x + 8f, y - 11f, 300f, 22f), who + Texts[(int)marker.What.Idea]);
                }
            }
        }

        /// <summary>The map, large or small, or null while neither can be seen.</summary>
        private static TacticalMap VisibleMap()
        {
            TacticalMap map = UIFunctions.globaluifunctions.playerfunctions.sensormanager.tacticalmap;
            // The game hides the map behind the view of the sea by giving its camera a depth below 0.
            return map.tacMapCamera != null && map.tacMapCamera.isActiveAndEnabled && map.tacMapCamera.depth >= 0f
                && map.playerMapObject != null && map.zoomFactor > 0f ? map : null;
        }

        private static Transform Layer(TacticalMap map)
        {
            return map.playerMapObject.transform.parent;
        }

        private static Vector3 OnScreen(TacticalMap map, Vector3 place)
        {
            return map.tacMapCamera.WorldToScreenPoint(Layer(map).TransformPoint(place));
        }

        /// <summary>Moves the place to the enemy contact next to it, if there is one.</summary>
        private static void FindContact(TacticalMap map, ref Vector3 place, out byte enemy)
        {
            enemy = 0;
            float nearest = SnapPixels;
            for (int i = 0; i < EnemySubs.Count && i < map.mapObjects.Length; i++)
            {
                if (map.mapObjects[i] == null || !map.mapObjects[i].activeInHierarchy || NameOf((byte)(i + 1)).Length == 0)
                {
                    continue;
                }
                Vector3 contact = map.mapObjects[i].transform.localPosition;
                float distance = Vector2.Distance(OnScreen(map, contact), Input.mousePosition);
                if (distance < nearest)
                {
                    nearest = distance;
                    place = contact / map.zoomFactor;
                    enemy = (byte)(i + 1);
                }
            }
        }

        /// <summary>What this player's sonar calls the enemy, because each game counts its contacts in its own order.</summary>
        private static string NameOf(byte enemy)
        {
            string[] names = UIFunctions.globaluifunctions.playerfunctions.sensormanager.initialDetectedByPlayerName;
            return enemy == 0 || enemy > EnemySubs.Count || names == null || enemy > names.Length
                || string.IsNullOrEmpty(names[enemy - 1]) ? string.Empty : " (your contact " + names[enemy - 1] + ")";
        }
    }
}
