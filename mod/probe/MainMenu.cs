using System;
using System.Collections.Generic;
using CWMultiplayer.Net;
using UnityEngine;
using UnityEngine.UI;

namespace CWMultiplayer.Probe
{
    /// <summary>Adds a Multiplayer entry to the game's main menu and draws the page it opens.</summary>
    internal sealed class MainMenu
    {
        private const string EntryName = "CW Multiplayer";
        private const string TemplateName = "Single Mission";
        private const float DesignHeight = 720f;

        private readonly Multiplayer match;
        private readonly Func<string> status;
        private GameObject builtFor;
        private bool wasShown;
        private bool wasInSession;
        private string codeToJoin = string.Empty;
        private string publicAddress = string.Empty;
        private string code = string.Empty;
        private float codeUntil;

        internal MainMenu(Multiplayer match, Func<string> status)
        {
            this.match = match;
            this.status = status;
        }

        /// <summary>
        /// Checked every frame instead of hooked, because the game rebuilds its menu each time it
        /// returns from a mission. The work is done once per menu.
        /// </summary>
        internal void Update()
        {
            UIFunctions ui = UIFunctions.globaluifunctions;
            if (ui == null || ui.menuSystem == null || ui.menuSystem.Length == 0 || ui.menuSystem[0] == null)
            {
                return;
            }
            if (ui.menuSystem[0] != builtFor)
            {
                builtFor = ui.menuSystem[0];
                match.PageOpen = wasShown = false;
                AddEntry(builtFor.transform);
            }
            // Back from a mission, or just accepted an invite: go to the lobby without being asked.
            bool shown = builtFor.activeInHierarchy;
            bool inSession = match.Friend != null || match.Joining;
            if (shown && inSession && (!wasShown || !wasInSession))
            {
                Open();
                shown = false;
            }
            wasShown = shown;
            wasInSession = inSession;
        }

        internal void Draw()
        {
            if (!match.PageOpen || builtFor == null)
            {
                return;
            }
            Matrix4x4 previous = GUI.matrix;
            float scale = Screen.height / DesignHeight;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            float width = Screen.width / scale;
            GUILayout.BeginArea(new Rect((width - 560f) / 2f, 130f, 560f, 470f), "Multiplayer (test version)", GUI.skin.window);
            GUILayout.Space(10f);
            if (match.Friend != null)
            {
                DrawConnected();
            }
            else if (match.Hosting)
            {
                DrawHosting();
            }
            else if (match.Joining)
            {
                GUILayout.Label("Connecting to the host.");
                DrawLeave("Cancel");
            }
            else
            {
                DrawStart();
            }
            GUILayout.FlexibleSpace();
            GUILayout.Label(status());
            if (GUILayout.Button("Back", GUILayout.Height(30f)))
            {
                Close();
            }
            GUILayout.EndArea();
            GUI.matrix = previous;
        }

        private void DrawStart()
        {
            if (GUILayout.Button("Host a session", GUILayout.Height(36f)))
            {
                publicAddress = string.Empty;
                codeUntil = 0f;
                match.Host();
            }
            GUILayout.Space(16f);
            GUILayout.Label("To join a friend, accept their Steam invite, or type their join code here:");
            GUILayout.BeginHorizontal();
            codeToJoin = GUILayout.TextField(codeToJoin, 60, GUILayout.Height(26f), GUILayout.Width(400f));
            if (GUILayout.Button("Join", GUILayout.Height(26f)))
            {
                match.Join(codeToJoin);
            }
            GUILayout.EndHorizontal();
        }

        private void DrawHosting()
        {
            if (match.SteamReady)
            {
                if (GUILayout.Button("Invite a Steam friend", GUILayout.Height(36f)))
                {
                    match.Invite();
                }
                GUILayout.Label("Easiest way: Steam connects you, and no port has to be opened.");
            }
            else
            {
                GUILayout.Label("Steam is not available, so use the join code.");
            }
            GUILayout.Space(8f);
            DrawCode();
            GUILayout.Space(8f);
            GUI.enabled = !match.Simulating && match.Port != 0;
            if (GUILayout.Button("Test alone with a simulated friend", GUILayout.Height(28f)))
            {
                match.Simulate();
            }
            GUI.enabled = true;
            DrawLeave("Stop hosting");
        }

        private void DrawCode()
        {
            if (match.Port == 0)
            {
                GUILayout.Label("Windows did not let the game open a port, so only Steam invites work.");
                return;
            }
            // The page is drawn many times a second, and working out the code asks Windows for the address.
            if (Time.realtimeSinceStartup >= codeUntil)
            {
                codeUntil = Time.realtimeSinceStartup + 0.5f;
                code = match.Code(publicAddress);
            }
            GUILayout.BeginHorizontal();
            GUILayout.TextField(code, GUILayout.Height(26f), GUILayout.Width(400f));
            if (GUILayout.Button("Copy code", GUILayout.Height(26f)))
            {
                GUIUtility.systemCopyBuffer = code;
            }
            GUILayout.EndHorizontal();
            switch (match.Router)
            {
                case PortOpener.Result.Working:
                    GUILayout.Label("Asking your router to open port " + match.Port + " for the join code.");
                    break;
                case PortOpener.Result.Open:
                    GUILayout.Label("Your router opened port " + match.Port + ". A friend anywhere can use this code.");
                    break;
                case PortOpener.Result.NotReachable:
                    GUILayout.Label("Your internet connection cannot be reached directly, so this code only works on "
                        + "your own network. Use a Steam invite for friends elsewhere.");
                    break;
                default:
                    GUILayout.Label("Your router did not open the port, so this code only works on your own network. "
                        + "Use a Steam invite, or forward TCP port " + match.Port + " to this PC and type your public address:");
                    publicAddress = GUILayout.TextField(publicAddress, 15, GUILayout.Width(160f));
                    break;
            }
        }

        private void DrawConnected()
        {
            Lobby lobby = match.Lobby;
            LobbyState mine = lobby.Mine;
            LobbyState theirs = match.Friend.PeerLobby;
            Missions.Entry mission = Missions.Find(mine.Mission);
            GUILayout.Label("LOBBY");
            GUILayout.Box("You" + (match.Hosting ? " (host)" : "") + ": " + Status(mission, mine));
            GUILayout.Box(match.Friend.Peer.Name + (match.Hosting ? "" : " (host)") + ": "
                + (match.Friend.PeerMission != 0 ? "in a mission" : Status(mission, theirs)));
            GUILayout.Space(8f);
            if (mission != null)
            {
                DrawChoices(lobby, mission, mine);
            }
            else
            {
                GUILayout.Label(match.Hosting ? "No single mission here suits two players."
                    : "Waiting for the host to pick a mission.");
            }
            GUILayout.Space(8f);
            if (match.Hosting)
            {
                GUI.enabled = lobby.CanStart && match.Friend.PeerMission == 0;
                if (GUILayout.Button(GUI.enabled ? "Start game" : "Start game (waiting for "
                    + match.Friend.Peer.Name + " to be ready)", GUILayout.Height(36f)))
                {
                    match.StartGame();
                }
                GUI.enabled = true;
            }
            else
            {
                GUI.enabled = mission != null;
                if (GUILayout.Button(mine.Ready ? "Not ready" : "Ready", GUILayout.Height(36f)))
                {
                    lobby.SetReady(!mine.Ready);
                }
                GUI.enabled = true;
            }
            GUILayout.Space(8f);
            GUILayout.Label("Torpedoes, noisemakers, active sonar and damage are shared. Not shared yet: missiles, weather "
                + "and the kind of sub you see.");
            DrawLeave("Leave session");
        }

        private void DrawChoices(Lobby lobby, Missions.Entry mission, LobbyState mine)
        {
            List<Missions.Entry> all = Missions.All;
            int place = all.IndexOf(mission);
            int picked = DrawPicker("Mission", mission.Name, place, all.Count, match.Hosting);
            if (picked != place)
            {
                lobby.PickMission(all[picked].Number);
                return;
            }
            int sub = DrawPicker("Your sub", mission.SubName(mine.Sub), mine.Sub, mission.Subs.Length, true);
            if (sub != mine.Sub)
            {
                lobby.PickSub(sub);
            }
        }

        /// <summary>A line with arrows on both sides of a choice. Returns the place after a click.</summary>
        private static int DrawPicker(string label, string choice, int place, int count, bool allowed)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(80f));
            GUI.enabled = allowed && count > 1;
            if (GUILayout.Button("<", GUILayout.Width(36f)))
            {
                place = (place + count - 1) % count;
            }
            GUILayout.Box(choice, GUILayout.Width(340f));
            if (GUILayout.Button(">", GUILayout.Width(36f)))
            {
                place = (place + 1) % count;
            }
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            return place;
        }

        private static string Status(Missions.Entry mission, LobbyState state)
        {
            string sub = mission == null || state.Mission != mission.Number ? "" : mission.SubName(state.Sub) + ", ";
            return sub + (state.Ready ? "ready" : "not ready");
        }

        private void DrawLeave(string label)
        {
            GUILayout.Space(8f);
            if (GUILayout.Button(label, GUILayout.Height(28f)))
            {
                match.Leave();
            }
        }

        private void Open()
        {
            match.PageOpen = true;
            // Hidden so that clicks on our page cannot also press a game button behind it.
            builtFor.SetActive(false);
        }

        private void Close()
        {
            match.PageOpen = false;
            builtFor.SetActive(true);
            wasShown = true; // The player chose to leave the lobby, so do not open it again.
        }

        private void AddEntry(Transform menu)
        {
            Transform template = menu.Find(TemplateName);
            if (template == null || template.GetComponent<Button>() == null)
            {
                ProbePlugin.Log.LogError("menu: no \"" + TemplateName + "\" button to copy, entry not added");
                return;
            }
            RectTransform above = (RectTransform)template;
            float step = StepBelow(menu, above);

            // Make room by moving every button below the template down one place.
            foreach (Transform child in menu)
            {
                RectTransform rect = child as RectTransform;
                if (IsMenuButton(rect, above) && rect.anchoredPosition.y < above.anchoredPosition.y)
                {
                    rect.anchoredPosition -= new Vector2(0f, step);
                }
            }

            GameObject entry = (GameObject)UnityEngine.Object.Instantiate(template.gameObject);
            entry.name = EntryName;
            RectTransform placed = (RectTransform)entry.transform;
            placed.SetParent(menu, false);
            placed.SetSiblingIndex(template.GetSiblingIndex() + 1);
            placed.anchoredPosition = above.anchoredPosition - new Vector2(0f, step);

            // A new event object drops the copied "open single missions" action.
            Button button = entry.GetComponent<Button>();
            button.onClick = new Button.ButtonClickedEvent();
            button.onClick.AddListener(Open);

            // Includes inactive objects: the menu may be hidden while this runs.
            foreach (Text label in entry.GetComponentsInChildren<Text>(true))
            {
                bool capitals = label.text == label.text.ToUpper();
                label.text = capitals ? "MULTIPLAYER" : "Multiplayer";
            }
            ProbePlugin.Log.LogInfo("menu: Multiplayer entry added");
        }

        private static bool IsMenuButton(RectTransform rect, RectTransform template)
        {
            // The publisher logo is also a button, but sits in a different place.
            return rect != null && rect.GetComponent<Button>() != null
                && Mathf.Abs(rect.anchoredPosition.x - template.anchoredPosition.x) < 1f
                && rect.anchorMin == template.anchorMin;
        }

        private static float StepBelow(Transform menu, RectTransform template)
        {
            float step = float.MaxValue;
            foreach (Transform child in menu)
            {
                RectTransform rect = child as RectTransform;
                if (IsMenuButton(rect, template))
                {
                    float gap = template.anchoredPosition.y - rect.anchoredPosition.y;
                    if (gap > 1f && gap < step)
                    {
                        step = gap;
                    }
                }
            }
            return step < float.MaxValue ? step : template.sizeDelta.y;
        }
    }
}
