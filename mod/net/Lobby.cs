using System;

namespace CWMultiplayer.Net
{
    /// <summary>The duel the host has set up. The numbers are places in lists that both games have.</summary>
    public struct DuelSettings
    {
        public const int Size = 2 + 4 + 4;

        public ushort Map; // From 1. 0 while the host has not picked one.
        public byte Time, Weather, Sea, Layer;
        public int Seed;   // So that both games roll the same sonar conditions.

        public bool Same(DuelSettings other)
        {
            return Map == other.Map && Time == other.Time && Weather == other.Weather && Sea == other.Sea
                && Layer == other.Layer && Seed == other.Seed;
        }
    }

    /// <summary>What one player shows the other while both are in the menu.</summary>
    public struct LobbyState
    {
        public const int Size = DuelSettings.Size + 2;

        public DuelSettings Duel; // The guest sends back what the host set, to show what it agrees to.
        public byte Sub;          // Place in the list of subs.
        public bool Ready;

        public byte[] Pack()
        {
            return Wire.Join(BitConverter.GetBytes(Duel.Map),
                new[] { Duel.Time, Duel.Weather, Duel.Sea, Duel.Layer }, BitConverter.GetBytes(Duel.Seed),
                new[] { Sub, (byte)(Ready ? 1 : 0) });
        }

        public static LobbyState Unpack(byte[] body)
        {
            if (body.Length != Size)
            {
                throw new ProtocolException("lobby message has the wrong size");
            }
            LobbyState state = new LobbyState();
            state.Duel.Map = BitConverter.ToUInt16(body, 0);
            state.Duel.Time = body[2];
            state.Duel.Weather = body[3];
            state.Duel.Sea = body[4];
            state.Duel.Layer = body[5];
            state.Duel.Seed = BitConverter.ToInt32(body, 6);
            state.Sub = body[10];
            state.Ready = Wire.YesNo(body, 11);
            return state;
        }

        public bool Same(LobbyState other)
        {
            return Duel.Same(other.Duel) && Sub == other.Sub && Ready == other.Ready;
        }
    }

    /// <summary>
    /// The rules of the lobby. The host sets up the duel and starts it; the guest has to be ready for exactly
    /// that duel first, so nobody's game loads something its player has not agreed to.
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
                return isHost && present && friend != null && friend.Connected && mine.Duel.Map != 0
                    && friend.PeerLobby.Ready && friend.PeerLobby.Duel.Same(mine.Duel);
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
            if (!isHost && !friend.PeerLobby.Duel.Same(mine.Duel))
            {
                mine.Duel = friend.PeerLobby.Duel;
                mine.Ready = false;
            }
            mine.Ready = present && (isHost || mine.Ready);
            Send();
        }

        public void SetUp(DuelSettings duel)
        {
            if (isHost)
            {
                mine.Duel = duel;
            }
        }

        public void PickSub(int sub)
        {
            mine.Sub = (byte)sub;
        }

        public void SetReady(bool ready)
        {
            mine.Ready = ready && mine.Duel.Map != 0;
        }

        /// <summary>For the host. Returns true when both games are to load the duel now.</summary>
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

        /// <summary>For the guest. Returns true when the host started the duel this player is ready for.</summary>
        public bool TakeStart()
        {
            DuelSettings started;
            return !isHost && friend != null && friend.TryTakeStart(out started)
                && present && mine.Ready && started.Same(mine.Duel);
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
