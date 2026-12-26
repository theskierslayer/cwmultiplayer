using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using CWMultiplayer.Net;

namespace CWMultiplayer.Probe
{
    /// <summary>
    /// The player's custom campaign: what it is made of, which battle comes next, and who won. Kept in the
    /// plugin's settings file, so that it can be continued another day.
    /// </summary>
    internal sealed class Campaign
    {
        private sealed class Opponents
        {
            public string Name;
            public Predicate<Duels.Sub> Includes;
        }

        private readonly ConfigEntry<string> saved;
        private readonly Action<string> report;
        private List<Opponents> choices;
        private bool loading;
        private bool comeBack;
        private int sub = -1;
        private string savedSub; // By name, because the game's lists are not loaded yet when this is read.

        internal CampaignSettings Settings = new CampaignSettings { Battles = 5, Enemies = 1, Difficulty = 1, Growing = true };

        internal Campaign(ConfigFile file, Action<string> report)
        {
            this.report = report;
            saved = file.Bind("Campaign", "Progress", string.Empty,
                "Written by the mod: your custom campaign and how far you have got.");
            Read(saved.Value);
        }

        /// <summary>A campaign has been started and not given up. It may be finished.</summary>
        internal bool Started { get; private set; }

        /// <summary>The player is in one of its battles.</summary>
        internal bool Fighting { get; private set; }

        /// <summary>What happened in the last battle, for the campaign's page.</summary>
        internal string LastResult { get; private set; }

        internal int Sub
        {
            get
            {
                if (sub < 0)
                {
                    sub = Duels.Subs.FindIndex(known => known.Prefab == savedSub);
                    sub = sub < 0 ? Duels.DefaultSub(true) : sub;
                }
                return sub;
            }
            set { sub = value; Save(); }
        }

        internal List<string> OpponentNames { get { return Choices.ConvertAll(choice => choice.Name); } }

        internal string OpponentName { get { return Choice.Name; } }

        internal string MapName(int number)
        {
            Duels.Map map = Duels.Maps.Find(known => known.Number == number);
            return map == null ? "Another one in each battle" : map.Name;
        }

        internal void Begin()
        {
            Settings.Cleared = 0;
            Settings.Seed = BitConverter.ToInt32(Wire.RandomBytes(4), 0);
            Started = true;
            LastResult = null;
            Save();
        }

        internal void GiveUp()
        {
            Started = false;
            Settings.Cleared = 0;
            LastResult = null;
            Save();
        }

        internal BattlePlan NextBattle()
        {
            CampaignSettings settings = Settings;
            settings.Map = (ushort)(Duels.Maps.Exists(map => map.Number == settings.Map) ? settings.Map : 0);
            List<int> pool = new List<int>();
            for (int i = 0; i < Duels.Subs.Count; i++)
            {
                if (Choice.Includes(Duels.Subs[i]))
                {
                    pool.Add(i);
                }
            }
            // The loudest are the easiest to find. Equal ones keep a fixed order.
            pool.Sort((a, b) => Duels.Subs[a].Noise != Duels.Subs[b].Noise
                ? Duels.Subs[b].Noise.CompareTo(Duels.Subs[a].Noise) : a.CompareTo(b));
            return BattlePlan.For(settings, settings.Cleared, Duels.Maps.ConvertAll(map => (ushort)map.Number).ToArray(),
                pool.ToArray(), Duels.Times.Length, Duels.Weathers.Length, Duels.Seas.Length, Duels.Layers.Length);
        }

        internal void StartBattle()
        {
            if (!Started || Settings.Finished || Duels.Maps.Count == 0 || Duels.Subs.Count == 0)
            {
                return;
            }
            try
            {
                BattlePlan plan = NextBattle();
                report("Battle " + (Settings.Cleared + 1) + " of " + Settings.Battles + ": "
                    + Count(plan.Enemies.Length) + ", " + Difficulty.Names[Settings.Difficulty] + ", "
                    + MapName(plan.Scene.Map) + ".");
                Difficulty.Use(Settings.Difficulty);
                loading = true;
                Duels.Start(plan.Scene, Duels.Subs[Sub].Prefab,
                    Array.ConvertAll(plan.Enemies, enemy => Duels.Subs[enemy].Prefab));
            }
            catch (Exception e)
            {
                ProbePlugin.Log.LogError("campaign: could not start the battle: " + e);
                report("The battle could not be started.");
                CancelLoading();
            }
        }

        /// <summary>The player went back to the menu before the battle began.</summary>
        internal void CancelLoading()
        {
            if (loading)
            {
                loading = false;
                Duels.Loaded();
                Difficulty.GiveBack();
            }
        }

        /// <summary>A mission has loaded. Returns true if it is this campaign's battle.</summary>
        internal bool BattleLoaded()
        {
            Fighting = comeBack = loading;
            loading = false;
            return Fighting;
        }

        /// <summary>Watches the battle, and says so when it is decided.</summary>
        internal void Update(MatchEnd ending)
        {
            Vessel player = RemoteSub.Player;
            if (!Fighting || ending.Active || player == null)
            {
                return;
            }
            string battle = "Battle " + (Settings.Cleared + 1) + " of " + Settings.Battles;
            if (player.isSinking)
            {
                LastResult = battle + " was lost. You can try it again.";
                ending.Begin(false, "YOU SUNK", LastResult);
            }
            else if (AllEnemiesSunk())
            {
                Settings.Cleared++;
                Save();
                LastResult = Settings.Finished ? "Every enemy is sunk. You won the campaign!"
                    : battle + " is won. All enemies are sunk.";
                ending.Begin(true, Settings.Finished ? "CAMPAIGN WON" : "YOU WIN", LastResult);
            }
        }

        internal void LeaveBattle()
        {
            Fighting = false;
            Difficulty.GiveBack();
        }

        /// <summary>True once after a battle, when the menu should open the campaign's page by itself.</summary>
        internal bool TakeComeBack()
        {
            bool back = comeBack;
            comeBack = false;
            return back;
        }

        internal static string Count(int enemies)
        {
            return enemies == 1 ? "1 enemy sub" : enemies + " enemy subs";
        }

        private static bool AllEnemiesSunk()
        {
            bool any = false;
            foreach (Vessel vessel in GameDataManager.enemyvesselsonlevel)
            {
                // A sunk sub stays in the list. One that is gone means that the game is clearing the battle away.
                if (vessel == null || vessel.whichNavy == 1 && !vessel.isSinking)
                {
                    return false;
                }
                any |= vessel.whichNavy == 1;
            }
            return any;
        }

        private Opponents Choice { get { return Choices[Settings.Opponents < Choices.Count ? Settings.Opponents : 0]; } }

        /// <summary>Every navy together, each navy, and each sub by itself.</summary>
        private List<Opponents> Choices
        {
            get
            {
                if (choices != null)
                {
                    return choices;
                }
                choices = new List<Opponents> { new Opponents { Name = "Subs of every navy", Includes = any => true } };
                List<string> navies = new List<string>();
                foreach (Duels.Sub known in Duels.Subs)
                {
                    string navy = known.Navy;
                    if (!navies.Contains(navy))
                    {
                        navies.Add(navy);
                        choices.Add(new Opponents { Name = "Subs of navy " + navy, Includes = other => other.Navy == navy });
                    }
                }
                foreach (Duels.Sub known in Duels.Subs)
                {
                    Duels.Sub only = known;
                    choices.Add(new Opponents { Name = "Only " + only.Name, Includes = other => other == only });
                }
                return choices;
            }
        }

        private void Save()
        {
            saved.Value = !Started ? string.Empty
                : BitConverter.ToString(Settings.Pack()).Replace("-", string.Empty) + " " + Duels.Subs[Sub].Prefab;
        }

        /// <summary>Anyone can edit the file, so a value that makes no sense only means there is no campaign.</summary>
        private void Read(string text)
        {
            string[] parts = text.Split(' ');
            if (parts.Length != 2 || parts[0].Length != 2 * CampaignSettings.Size)
            {
                return;
            }
            try
            {
                byte[] bytes = new byte[CampaignSettings.Size];
                for (int i = 0; i < bytes.Length; i++)
                {
                    bytes[i] = Convert.ToByte(parts[0].Substring(2 * i, 2), 16);
                }
                Settings = CampaignSettings.Unpack(bytes);
                savedSub = parts[1];
                Started = true;
            }
            catch (Exception e)
            {
                ProbePlugin.Log.LogWarning("campaign: the saved one cannot be read: " + e.Message);
            }
        }
    }
}
