using System;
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

        private readonly Action invite;
        private readonly Func<string> status;
        private GameObject builtFor;
        private bool open;

        internal MainMenu(Action invite, Func<string> status)
        {
            this.invite = invite;
            this.status = status;
        }

        /// <summary>
        /// Checked every frame instead of hooked, because the game rebuilds its menu each time it
        /// returns from a mission. The work is done once per menu.
        /// </summary>
        internal void Update()
        {
            UIFunctions ui = UIFunctions.globaluifunctions;
            if (ui == null || ui.menuSystem == null || ui.menuSystem.Length == 0 || ui.menuSystem[0] == null
                || ui.menuSystem[0] == builtFor)
            {
                return;
            }
            builtFor = ui.menuSystem[0];
            open = false;
            AddEntry(builtFor.transform);
        }

        internal void Draw()
        {
            if (!open || builtFor == null)
            {
                return;
            }
            Matrix4x4 previous = GUI.matrix;
            float scale = Screen.height / DesignHeight;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            float width = Screen.width / scale;
            GUILayout.BeginArea(new Rect((width - 420f) / 2f, 230f, 420f, 260f), "Multiplayer (test version)", GUI.skin.window);
            GUILayout.Space(10f);
            GUILayout.Label("This version can only test Steam invites. Hosting and joining a match are not built yet.");
            GUILayout.Space(10f);
            if (GUILayout.Button("Invite a Steam friend", GUILayout.Height(36f)))
            {
                invite();
            }
            GUILayout.Label(status());
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Back", GUILayout.Height(30f)))
            {
                Close();
            }
            GUILayout.EndArea();
            GUI.matrix = previous;
        }

        private void Open()
        {
            open = true;
            // Hidden so that clicks on our page cannot also press a game button behind it.
            builtFor.SetActive(false);
        }

        private void Close()
        {
            open = false;
            builtFor.SetActive(true);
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
