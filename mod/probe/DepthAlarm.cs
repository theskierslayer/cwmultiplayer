using UnityEngine;

namespace CWMultiplayer.Probe
{
    /// <summary>
    /// Warns the player who dives too deep. The game crushes a sub at a depth it picks for each mission, less
    /// what the damage has weakened, and says nothing beforehand. It works in every kind of mission.
    /// </summary>
    internal sealed class DepthAlarm
    {
        private enum Level
        {
            Safe,
            BelowTestDepth,
            NearCrushDepth,
        }

        private const float MarginFeet = 150f;    // Room to stop a dive.
        private const float WarningSeconds = 20f; // Or this long at the present rate of descent.
        private const float RepeatSeconds = 2f;
        private const float RateSeconds = 0.5f;
        private const int SoundRate = 22050;

        private readonly GameObject owner;
        private AudioSource speaker;
        private AudioClip horn;
        private Level level;
        private Vessel sub;
        private float lastDepth;
        private float lastTime;
        private float feetPerSecond;
        private float nextHorn;
        private GUIStyle style;

        internal DepthAlarm(GameObject owner)
        {
            // No sound is made here: the plugin wakes on Unity's loading thread, and using audio there
            // stops the game from starting.
            this.owner = owner;
        }

        internal void Update()
        {
            Vessel player = GameDataManager.HUDActive ? RemoteSub.Player : null;
            Level now = Level.Safe;
            if (player != null && !player.isSinking && player.databaseshipdata.shipType == "SUBMARINE")
            {
                now = Judge(player);
            }
            else
            {
                sub = null;
            }
            if (now != level)
            {
                if (now > level)
                {
                    ProbePlugin.Log.LogInfo("depth warning: " + now + ", " + RemoteSub.Describe(player)
                        + " crush depth=" + Feet(player.vesselmovement.currentCrushDepth).ToString("0") + "ft");
                    nextHorn = 0f;
                }
                level = now;
            }
            if (level == Level.NearCrushDepth && Time.realtimeSinceStartup >= nextHorn)
            {
                nextHorn = Time.realtimeSinceStartup + RepeatSeconds;
                SoundHorn();
            }
        }

        /// <summary>Called from Update only, which runs on the main thread.</summary>
        private void SoundHorn()
        {
            if (horn == null)
            {
                speaker = owner.AddComponent<AudioSource>();
                speaker.spatialBlend = 0f;
                speaker.playOnAwake = false;
                horn = MakeHorn();
            }
            speaker.PlayOneShot(horn, 0.5f);
        }

        internal void Draw()
        {
            if (level == Level.Safe)
            {
                return;
            }
            if (style == null)
            {
                style = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            }
            bool danger = level == Level.NearCrushDepth;
            float scale = Screen.height / 720f;
            style.fontSize = Mathf.RoundToInt((danger ? 24f : 16f) * scale);
            bool bright = !danger || Time.realtimeSinceStartup % 1f < 0.6f;
            style.normal.textColor = danger ? (bright ? Color.red : Color.white) : Color.yellow;
            float width = (danger ? 520f : 300f) * scale;
            GUI.Box(new Rect((Screen.width - width) / 2f, 60f * scale, width, (danger ? 44f : 30f) * scale),
                danger ? "CRUSH DEPTH NEAR - COME UP NOW" : "Below test depth", style);
        }

        private Level Judge(Vessel player)
        {
            float depth = Feet(player.transform.position.y);
            float time = Time.time;
            if (player != sub)
            {
                sub = player;
                feetPerSecond = 0f;
                lastDepth = depth;
                lastTime = time;
            }
            else if (time - lastTime >= RateSeconds)
            {
                feetPerSecond = (depth - lastDepth) / (time - lastTime);
                lastDepth = depth;
                lastTime = time;
            }
            // How much deeper the hull can go. Damage has already been taken off by the game.
            float room = Feet(player.vesselmovement.currentCrushDepth) - depth;
            if (room < MarginFeet || room < feetPerSecond * WarningSeconds)
            {
                return Level.NearCrushDepth;
            }
            return depth > Feet(player.databaseshipdata.actualTestDepth) ? Level.BelowTestDepth : Level.Safe;
        }

        private static float Feet(float height)
        {
            return (1000f - height) * GameDataManager.unitsToFeet;
        }

        /// <summary>Two short falling tones, made here so that no sound file has to be installed.</summary>
        private static AudioClip MakeHorn()
        {
            float[] samples = new float[SoundRate * 8 / 10];
            float phase = 0f;
            for (int i = 0; i < samples.Length; i++)
            {
                float part = i * 2f / samples.Length % 1f;
                phase += 2f * Mathf.PI * Mathf.Lerp(760f, 480f, part) / SoundRate;
                samples[i] = Mathf.Sin(phase) * Mathf.Sin(Mathf.PI * part);
            }
            AudioClip clip = AudioClip.Create("CW Multiplayer depth alarm", samples.Length, 1, SoundRate, false);
            clip.SetData(samples, 0);
            return clip;
        }
    }
}
