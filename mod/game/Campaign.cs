using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using CWMultiplayer.Net;

namespace CWMultiplayer.Game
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
        private List<Opponents> choices;
        private BattleSettings next; // Worked out once, because the lobby asks for it all the time.
        private Suggestion changed;  // The friend's idea for one battle, which the player accepted.
        private int changedBattle;
        private int sub = -1;
        private string savedSub; // By name, because the game's lists are not loaded yet when this is read.

        internal CampaignSettings Settings = new CampaignSettings { Battles = 5, Enemies = 1, Difficulty = 1, Growing = true };

        internal Campaign(ConfigFile file)
        {
            saved = file.Bind("Campaign", "Progress", string.Empty,
                "Written by the mod: your custom campaign and how far you have got.");
            Read(saved.Value);
        }

        /// <summary>A campaign has been started and not given up. It may be finished.</summary>
        internal bool Started { get; private set; }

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
            changedBattle = 0;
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

        /// <summary>The battle to fight next, or one without a map when there is none.</summary>
        internal BattleSettings NextBattle()
        {
            if (!Started || Settings.Finished || Duels.Maps.Count == 0 || Duels.Subs.Count == 0)
            {
                return new BattleSettings();
            }
            if (next.Map == 0)
            {
                CampaignSettings settings = Settings;
                settings.Map = (ushort)(Duels.Maps.Exists(map => map.Number == settings.Map) ? settings.Map : 0);
                List<byte> pool = new List<byte>();
                for (int i = 0; i < Duels.Subs.Count; i++)
                {
                    if (Choice.Includes(Duels.Subs[i]))
                    {
                        pool.Add((byte)i);
                    }
                }
                // The loudest are the easiest to find. Equal ones keep a fixed order.
                pool.Sort((a, b) => Duels.Subs[a].Noise != Duels.Subs[b].Noise
                    ? Duels.Subs[b].Noise.CompareTo(Duels.Subs[a].Noise) : a.CompareTo(b));
                next = settings.NextBattle(Duels.Maps.ConvertAll(map => (ushort)map.Number).ToArray(), pool.ToArray(),
                    Duels.Times.Length, Duels.Weathers.Length, Duels.Seas.Length, Duels.Layers.Length);
            }
            return next.Battle == changedBattle ? changed.In(next) : next;
        }

        /// <summary>Fights the next battle on this map and in these conditions. Later battles stay as they are.</summary>
        internal void Change(Suggestion wanted)
        {
            changed = wanted;
            changedBattle = Settings.Cleared + 1;
        }

        /// <summary>Counts a battle as won. Returns false if it was counted before or is not the next one.</summary>
        internal bool Won(int battle)
        {
            if (!Started || Settings.Finished || battle != Settings.Cleared + 1)
            {
                return false;
            }
            Settings.Cleared++;
            LastResult = Settings.Finished ? "Every enemy is sunk. You won the campaign!"
                : "Battle " + battle + " of " + Settings.Battles + " is won. All enemies are sunk.";
            Save();
            return true;
        }

        /// <param name="friend">The friend who is still fighting it, or null.</param>
        internal void Lost(int battle, string friend)
        {
            LastResult = friend != null
                ? "You were sunk in battle " + battle + ". It is won if " + friend + " sinks the remaining enemies."
                : "Battle " + battle + " of " + Settings.Battles + " was lost. You can try it again.";
        }

        internal static string Count(int enemies)
        {
            return enemies == 1 ? "1 enemy sub" : enemies + " enemy subs";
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
            next = new BattleSettings();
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
                Log.Warning("campaign: the saved one cannot be read: " + e.Message);
            }
        }
    }
}
