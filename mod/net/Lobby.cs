using System;

namespace CWMultiplayer.Net
{
    /// <summary>
    /// The duel or campaign battle the host has set up. The numbers are places in lists that both games have.
    /// </summary>
    public struct BattleSettings
    {
        public const int MaxEnemies = 8;
        public const int Difficulties = 4; // The game's own: easy, normal, hard and elite.
        public const int Size = 2 + 4 + 4 + 4 + MaxEnemies;

        public ushort Map; // From 1. 0 while the host has not picked one.
        public byte Time, Weather, Sea, Layer;
        public int Seed;   // So that both games roll the same sonar conditions.

        // Only for a battle of a campaign, in which both players are on the same side.
        public byte Battle; // From 1. 0 in a duel.
        public byte Battles;
        public byte Difficulty;
        public byte[] Enemies; // Places in the list of subs. Null in a duel.

        public bool IsDuel { get { return Battle == 0; } }

        public bool Same(BattleSettings other)
        {
            return Wire.SameBytes(Pack(), other.Pack());
        }

        public byte[] Pack()
        {
            byte[] enemies = new byte[MaxEnemies];
            int count = Enemies == null ? 0 : Enemies.Length;
            for (int i = 0; i < count; i++)
            {
                enemies[i] = Enemies[i];
            }
            return Wire.Join(BitConverter.GetBytes(Map), new[] { Time, Weather, Sea, Layer }, BitConverter.GetBytes(Seed),
                new[] { Battle, Battles, Difficulty, (byte)count }, enemies);
        }

        /// <summary>Reads the first bytes of a message that is long enough.</summary>
        public static BattleSettings Unpack(byte[] body)
        {
            BattleSettings battle = new BattleSettings();
            battle.Map = BitConverter.ToUInt16(body, 0);
            battle.Time = body[2];
            battle.Weather = body[3];
            battle.Sea = body[4];
            battle.Layer = body[5];
            battle.Seed = BitConverter.ToInt32(body, 6);
            battle.Battle = body[10];
            battle.Battles = body[11];
            battle.Difficulty = body[12];
            int count = body[13];
            if (battle.Battle > battle.Battles || battle.Battles > CampaignSettings.MaxBattles
                || battle.Difficulty >= Difficulties || count > MaxEnemies || count == 0 != battle.IsDuel)
            {
                throw new ProtocolException("lobby message has a bad battle");
            }
            battle.Enemies = battle.IsDuel ? null : Wire.Slice(body, 14, count);
            return battle;
        }
    }

    /// <summary>The map and conditions that the guest would like to play. The host decides about them.</summary>
    public struct Suggestion
    {
        public const int Size = 2 + 4;

        public ushort Map; // From 1. 0 when there is no suggestion.
        public byte Time, Weather, Sea, Layer;

        public static Suggestion From(BattleSettings battle)
        {
            return new Suggestion
            {
                Map = battle.Map, Time = battle.Time, Weather = battle.Weather, Sea = battle.Sea, Layer = battle.Layer,
            };
        }

        /// <summary>The same battle with the suggested map and conditions.</summary>
        public BattleSettings In(BattleSettings battle)
        {
            battle.Map = Map;
            battle.Time = Time;
            battle.Weather = Weather;
            battle.Sea = Sea;
            battle.Layer = Layer;
            return battle;
        }

        public byte[] Pack()
        {
            return Wire.Join(BitConverter.GetBytes(Map), new[] { Time, Weather, Sea, Layer });
        }

        public static Suggestion Unpack(byte[] body)
        {
            if (body.Length != Size)
            {
                throw new ProtocolException("suggestion has the wrong size");
            }
            Suggestion s = new Suggestion
            {
                Map = BitConverter.ToUInt16(body, 0), Time = body[2], Weather = body[3], Sea = body[4], Layer = body[5],
            };
            if (s.Map == 0)
            {
                throw new ProtocolException("suggestion has no map");
            }
            return s;
        }
    }

    /// <summary>What one player shows the other while both are in the menu.</summary>
    public struct LobbyState
    {
        public const int Size = BattleSettings.Size + 2;

        public BattleSettings Battle; // The guest sends back what the host set, to show what it agrees to.
        public byte Sub;          // Place in the list of subs.
        public bool Ready;

        public byte[] Pack()
        {
            return Wire.Join(Battle.Pack(), new[] { Sub, (byte)(Ready ? 1 : 0) });
        }

        public static LobbyState Unpack(byte[] body)
        {
            if (body.Length != Size)
            {
                throw new ProtocolException("lobby message has the wrong size");
            }
            LobbyState state = new LobbyState();
            state.Battle = BattleSettings.Unpack(body);
            state.Sub = body[BattleSettings.Size];
            state.Ready = Wire.YesNo(body, BattleSettings.Size + 1);
            return state;
        }

        public bool Same(LobbyState other)
        {
            return Battle.Same(other.Battle) && Sub == other.Sub && Ready == other.Ready;
        }
    }

    /// <summary>
    /// The rules of the lobby. The host sets up the battle and starts it; the guest has to be ready for exactly
    /// that battle first, so nobody's game loads something its player has not agreed to.
    /// </summary>
    public sealed class Lobby
    {
        private readonly bool isHost;
        private Session friend;
        private LobbyState mine;
        private LobbyState sent;
        private bool present;

        public Lobby(bool isHost)
        {
            this.isHost = isHost;
        }

        public LobbyState Mine { get { return mine; } }

        public bool CanStart
        {
            get
            {
                return isHost && present && friend != null && friend.Connected && mine.Battle.Map != 0
                    && friend.PeerLobby.Ready && friend.PeerLobby.Battle.Same(mine.Battle);
            }
        }

        /// <param name="friend">The other player, or null.</param>
        /// <param name="present">Whether this player is looking at the lobby.</param>
        public void Update(Session friend, bool present)
        {
            if (friend != this.friend)
            {
                this.friend = friend;
                sent = new LobbyState(); // What a new session starts with on both sides.
                mine.Ready = false;
            }
            this.present = present;
            if (friend == null)
            {
                return;
            }
            if (!isHost && !friend.PeerLobby.Battle.Same(mine.Battle))
            {
                mine.Battle = friend.PeerLobby.Battle;
                mine.Ready = false;
            }
            mine.Ready = present && (isHost || mine.Ready);
            Send();
        }

        public void SetUp(BattleSettings duel)
        {
            if (isHost)
            {
                mine.Battle = duel;
            }
        }

        /// <summary>A guest who picks another sub has to say again that they are ready.</summary>
        public void PickSub(int sub)
        {
            mine.Ready &= isHost || sub == mine.Sub;
            mine.Sub = (byte)sub;
        }

        public void SetReady(bool ready)
        {
            mine.Ready = ready && mine.Battle.Map != 0;
        }

        /// <summary>For the host. Returns true when both games are to load the battle now.</summary>
        public bool Start()
        {
            if (!CanStart)
            {
                return false;
            }
            Send(); // The guest's game has to know the host's last choice of sub.
            friend.SendStart();
            return true;
        }

        /// <summary>For the guest. Returns true when the host started the battle this player is ready for.</summary>
        public bool TakeStart()
        {
            BattleSettings started;
            return !isHost && friend != null && friend.TryTakeStart(out started)
                && present && mine.Ready && started.Same(mine.Battle);
        }

        private void Send()
        {
            if (!mine.Same(sent))
            {
                sent = mine;
                friend.SendLobby(mine);
            }
        }
    }
}
