using System;
using UnityEngine;

namespace CWMultiplayer.Probe
{
    /// <summary>Shows who won for a few seconds, then leaves the battle the way the game itself does.</summary>
    internal sealed class MatchEnd
    {
        private const float ShowSeconds = 8f;

        private enum Step
        {
            None,
            Showing,
            LeaveBattle,
            LoadMenu,
        }

        private Step step;
        private string title;
        private string detail;
        private Color color;
        private float leaveAt;
        private GUIStyle big;
        private GUIStyle small;

        /// <summary>From the moment the result is known until the game is on its way to the menu.</summary>
        internal bool Active { get { return step != Step.None; } }

        internal void Begin(bool won, string headline, string explanation)
        {
            if (Active)
            {
                return; // The first result counts: a torpedo that was still running changes nothing.
            }
            step = Step.Showing;
            title = headline;
            detail = explanation;
            color = won ? new Color(0.4f, 1f, 0.4f) : new Color(1f, 0.35f, 0.3f);
            leaveAt = Time.realtimeSinceStartup + ShowSeconds;
            ProbePlugin.Log.LogInfo("match over: " + headline + " " + explanation);
        }

        internal void Cancel()
        {
            step = Step.None;
        }

        /// <summary>Returns true in the frame that ends the battle, while its subs still exist.</summary>
        internal bool Update()
        {
            switch (step)
            {
                case Step.Showing:
                    if (Time.realtimeSinceStartup < leaveAt)
                    {
                        return false;
                    }
                    step = Step.LeaveBattle;
                    return true;
                case Step.LeaveBattle:
                    // Whatever goes wrong here, the last step still loads a fresh menu.
                    step = Step.LoadMenu;
                    LeaveBattle();
                    return false;
                case Step.LoadMenu:
                    step = Step.None;
                    Time.timeScale = 1f;
                    UIFunctions.globaluifunctions.missionmanager.BackToMain();
                    return false;
                default:
                    return false;
            }
        }

        internal void Draw()
        {
            if (step == Step.None)
            {
                return;
            }
            if (big == null)
            {
                big = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
                small = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter };
            }
            float scale = Screen.height / 720f;
            Rect box = new Rect(Screen.width / 2f - 280f * scale, 180f * scale, 560f * scale, 170f * scale);
            big.fontSize = Mathf.RoundToInt(54f * scale);
            big.normal.textColor = color;
            small.fontSize = Mathf.RoundToInt(18f * scale);
            GUI.Box(box, string.Empty);
            GUI.Box(box, string.Empty); // Twice, because one box is too clear to read on.
            GUI.Label(new Rect(box.x, box.y + 12f * scale, box.width, 76f * scale), title, big);
            GUI.Label(new Rect(box.x, box.y + 88f * scale, box.width, 30f * scale), detail, small);
            int left = Mathf.Max(0, Mathf.CeilToInt(leaveAt - Time.realtimeSinceStartup));
            GUI.Label(new Rect(box.x, box.y + 124f * scale, box.width, 30f * scale),
                "Back to the lobby in " + left, small);
        }

        private static void LeaveBattle()
        {
            UIFunctions ui = UIFunctions.globaluifunctions;
            try
            {
                bool inReport = ui.menuSystem[ui.database.GetMenuSystemPageIndex("ACTIONREPORT")].activeInHierarchy;
                if (inReport)
                {
                    ui.CloseActionReport(); // The player already left the battle and is reading the report.
                }
                else if (GameDataManager.HUDActive)
                {
                    ui.missionmanager.QuitCombat();
                }
            }
            catch (Exception e)
            {
                ProbePlugin.Log.LogError("match over: could not close the battle cleanly: " + e);
            }
        }
    }
}
