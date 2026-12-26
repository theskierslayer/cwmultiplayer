using System;
using System.Collections.Generic;

namespace CWMultiplayer.Net
{
    /// <summary>A custom campaign: a row of battles against computer submarines, and how far it has got.</summary>
    public struct CampaignSettings
    {
        public const int Size = 1 + 4 + 1 + 2 * 2 + 4;
        public const int MaxBattles = 20;
        public const int MaxEnemies = 8;
        public const int Difficulties = 4; // The game's own: easy, normal, hard and elite.

        private const byte Format = 1;

        public byte Battles;      // From 1.
        public byte Enemies;      // In the first battle, from 1.
        public byte Difficulty;
        public byte Cleared;      // Battles won so far.
        public bool Growing;      // One more enemy in each battle than in the one before.
        public ushort Opponents;  // Place in the list of who to fight.
        public ushort Map;        // 0 for another map in each battle.
        public int Seed;          // The same seed always gives the same battles.

        public bool Finished { get { return Cleared >= Battles; } }

        public int EnemiesIn(int battle)
        {
            return Math.Min(MaxEnemies, Enemies + (Growing ? battle : 0));
        }

        public byte[] Pack()
        {
            return Wire.Join(new[] { Format, Battles, Enemies, Difficulty, Cleared, (byte)(Growing ? 1 : 0) },
                BitConverter.GetBytes(Opponents), BitConverter.GetBytes(Map), BitConverter.GetBytes(Seed));
        }

        public static CampaignSettings Unpack(byte[] body)
        {
            if (body.Length != Size || body[0] != Format)
            {
                throw new ProtocolException("campaign has the wrong size or format");
            }
            CampaignSettings s = new CampaignSettings();
            s.Battles = body[1];
            s.Enemies = body[2];
            s.Difficulty = body[3];
            s.Cleared = body[4];
            s.Growing = Wire.YesNo(body, 5);
            s.Opponents = BitConverter.ToUInt16(body, 6);
            s.Map = BitConverter.ToUInt16(body, 8);
            s.Seed = BitConverter.ToInt32(body, 10);
            if (s.Battles < 1 || s.Battles > MaxBattles || s.Enemies < 1 || s.Enemies > MaxEnemies
                || s.Difficulty >= Difficulties || s.Cleared > s.Battles)
            {
                throw new ProtocolException("campaign has a value out of range");
            }
            return s;
        }
    }

    /// <summary>One battle of a campaign. The numbers are places in lists that both games have.</summary>
    public struct BattlePlan
    {
        public DuelSettings Scene;
        public int[] Enemies;

        /// <param name="maps">The numbers of all maps.</param>
        /// <param name="pool">The subs to choose enemies from, the easiest one first.</param>
        public static BattlePlan For(CampaignSettings campaign, int battle, ushort[] maps, int[] pool,
            int times, int weathers, int seas, int layers)
        {
            BattlePlan plan = new BattlePlan();
            Random random = new Random(campaign.Seed);
            List<ushort> order = new List<ushort>(maps);
            for (int i = order.Count - 1; i > 0; i--)
            {
                int other = random.Next(i + 1);
                ushort swapped = order[i];
                order[i] = order[other];
                order[other] = swapped;
            }
            plan.Scene.Map = campaign.Map != 0 ? campaign.Map : order[battle % order.Count];

            random = new Random(unchecked(campaign.Seed * 31 + battle));
            plan.Scene.Time = (byte)random.Next(times);
            plan.Scene.Weather = (byte)random.Next(weathers);
            plan.Scene.Sea = (byte)random.Next(seas);
            plan.Scene.Layer = (byte)random.Next(layers);
            plan.Scene.Seed = random.Next() | 1; // Never 0, which means none.

            // Half of the subs can appear in a battle. Difficulty and progress move that half to better ones.
            int choice = Math.Max(1, (pool.Length + 1) / 2);
            double progress = campaign.Battles < 2 ? 0 : battle / (double)(campaign.Battles - 1);
            double skill = 0.7 * campaign.Difficulty / (CampaignSettings.Difficulties - 1) + 0.3 * progress;
            int easiest = (int)Math.Round((pool.Length - choice) * Math.Min(1, skill));
            plan.Enemies = new int[campaign.EnemiesIn(battle)];
            for (int i = 0; i < plan.Enemies.Length; i++)
            {
                plan.Enemies[i] = pool[easiest + random.Next(choice)];
            }
            return plan;
        }
    }
}
