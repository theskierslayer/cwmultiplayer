using System;

namespace CWMultiplayer.Net
{
    /// <summary>What one player shows the other while both are in the menu.</summary>
    public struct LobbyState
    {
        public const int Size = 4;

        public ushort Mission; // As numbered in the game's list, from 1. 0 while there is none.
        public byte Sub;       // Place in the mission's own list of player subs.
        public bool Ready;

        public byte[] Pack()
        {
            byte[] mission = BitConverter.GetBytes(Mission);
            return new[] { mission[0], mission[1], Sub, (byte)(Ready ? 1 : 0) };
        }

        public static LobbyState Unpack(byte[] body)
        {
            if (body.Length != Size)
            {
                throw new ProtocolException("lobby message has the wrong size");
            }
            return new LobbyState
            {
                Mission = BitConverter.ToUInt16(body, 0), Sub = body[2], Ready = Wire.YesNo(body, 3),
            };
        }

        public bool Same(LobbyState other)
        {
            return Mission == other.Mission && Sub == other.Sub && Ready == other.Ready;
        }
    }

    /// <summary>
    /// The rules of the lobby. The host picks the mission and starts it; the guest has to be ready for exactly
    /// that mission first, so nobody's game loads something its player has not agreed to.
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
                return isHost && present && friend != null && friend.Connected && mine.Mission != 0
                    && friend.PeerLobby.Ready && friend.PeerLobby.Mission == mine.Mission;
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
            if (!isHost && friend.PeerLobby.Mission != mine.Mission)
            {
                mine = new LobbyState { Mission = friend.PeerLobby.Mission };
            }
            mine.Ready = present && (isHost || mine.Ready);
            if (!mine.Same(sent))
            {
                sent = mine;
                friend.SendLobby(mine);
            }
        }

        public void PickMission(int mission)
        {
            if (isHost && mission != mine.Mission)
            {
                mine.Mission = (ushort)mission;
                mine.Sub = 0;
            }
        }

        public void PickSub(int sub)
        {
            mine.Sub = (byte)sub;
        }

        public void SetReady(bool ready)
        {
            mine.Ready = ready && mine.Mission != 0;
        }

        /// <summary>For the host. Returns true when both games are to load the mission now.</summary>
        public bool Start()
        {
            if (!CanStart)
            {
                return false;
            }
            friend.SendStart(mine.Mission);
            return true;
        }

        /// <summary>For the guest. Returns true when the host started the mission this player is ready for.</summary>
        public bool TakeStart()
        {
            int mission;
            return !isHost && friend != null && friend.TryTakeStart(out mission)
                && present && mine.Ready && mission == mine.Mission;
        }
    }
}
