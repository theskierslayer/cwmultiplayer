using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using CWMultiplayer.Net;

namespace CWMultiplayer.Game
{
    /// <summary>
    /// Invites through a Steam lobby, and a link that Steam carries between the two players, through its
    /// own relays when needed, so that nobody has to open a port. The session's secret travels in the
    /// lobby, which only invited players can enter. No Steam IDs are logged.
    /// </summary>
    internal sealed class SteamFriends
    {
        private const string ColdWatersAppId = "541210";
        private const string ConnectLobbyArgument = "+connect_lobby";
        private const string SecretKey = "cwmp_secret";
        private const int LobbyTypePrivate = 0; // By invitation. Type 1 lets every Steam friend walk in and take the seat.
        private const int MaxPlayers = 2;
        private const int ResultOk = 1;
        private const int LobbyEnterSuccess = 1;
        private const int EnteredLobby = 1;
        private const int LostConnection = 4; // To Steam. The link between the players may still work.
        private const int SendReliable = 2;
        private const int PacketsPerUpdate = 200;
        private const float ForgetSeconds = 2f;

        private const int CallbackJoinRequested = 333;
        private const int CallbackLobbyEnter = 504;
        private const int CallbackLobbyChatUpdate = 506;
        private const int CallbackLobbyCreated = 513;
        private const int CallbackApiCallCompleted = 703;
        private const int CallbackPacketsWaiting = 1202;
        private const int CallbackConnectFailed = 1203;

        private readonly Action<string> report;
        private readonly Func<float> clock;
        private readonly Dictionary<ulong, SteamLink> links = new Dictionary<ulong, SteamLink>();
        // Links closed a moment ago. Steam gets time to deliver the last message before the session ends.
        private readonly Dictionary<ulong, float> closing = new Dictionary<ulong, float>();
        // Everyone who was in the lobby. Steam takes players out when it loses its own connection, and they may call again.
        private readonly HashSet<ulong> entered = new HashSet<ulong>();
        private SteamApi api;
        private IntPtr message;
        private IntPtr packet;
        private int pipe;
        private IntPtr friends;
        private IntPtr matchmaking;
        private IntPtr utils;
        private IntPtr networking;
        private ulong lobby;
        private byte[] hostedSecret;
        private bool lobbyPending;
        private bool inviteWhenReady;

        /// <summary>A friend entered our lobby and wants to talk.</summary>
        internal Action<ILink> FriendArrived;

        /// <summary>We accepted an invite: the link to the host, the session's secret, and how to call the host again.</summary>
        internal Action<ILink, byte[], Func<ILink>> InviteAccepted;

        internal bool Ready { get; private set; }

        internal string MyName { get; private set; }

        internal SteamFriends(Action<string> report, Func<float> clock)
        {
            this.report = report;
            this.clock = clock;
        }

        internal void Start(string pluginFolder)
        {
            IntPtr library = LoadLibrary(Path.Combine(pluginFolder, "steam_api.dll"));
            if (library == IntPtr.Zero)
            {
                report("Steam: could not load steam_api.dll, error " + Marshal.GetLastWin32Error());
                return;
            }
            api = new SteamApi(library);
            // "System." is needed because the game has a class of its own named Environment.
            // Steam sets this when it starts the game. It is only missing when the exe is started directly.
            if (string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("SteamAppId")))
            {
                System.Environment.SetEnvironmentVariable("SteamAppId", ColdWatersAppId);
            }
            if (api.Init() == 0)
            {
                report("Steam: not available. Is Steam running?");
                return;
            }
            api.DispatchInit();
            pipe = api.GetPipe();
            friends = api.Friends();
            matchmaking = api.Matchmaking();
            utils = api.Utils();
            networking = api.Networking();
            if (friends == IntPtr.Zero || matchmaking == IntPtr.Zero || utils == IntPtr.Zero || networking == IntPtr.Zero)
            {
                report("Steam: this Steam client does not offer the expected functions");
                api.Shutdown();
                return;
            }
            message = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(CallbackMessage)));
            packet = Marshal.AllocHGlobal(Wire.MaxMessage);
            MyName = ReadText(api.GetPersonaName(friends));
            Ready = true;
            report("Steam: connected, app ID " + api.GetAppID(utils));
            ulong id;
            if (TryParseLobby(System.Environment.GetCommandLineArgs(), out id))
            {
                Join(id);
            }
        }

        /// <summary>Opens a lobby that friends can be invited to.</summary>
        internal void Host(byte[] secret)
        {
            if (!Ready)
            {
                return;
            }
            LeaveLobby();
            hostedSecret = secret;
            if (!lobbyPending)
            {
                lobbyPending = true;
                api.CreateLobby(matchmaking, LobbyTypePrivate, MaxPlayers);
            }
        }

        internal void Invite()
        {
            if (lobby == 0)
            {
                inviteWhenReady = lobbyPending;
                report(lobbyPending ? "Steam: opening the invite window" : "Steam: no lobby. Stop hosting and try again.");
            }
            else if (api.IsOverlayEnabled(utils) == 0)
            {
                report("The Steam overlay is off. Turn it on in Steam's settings, or give your friend the join code.");
            }
            else
            {
                api.ActivateGameOverlayInviteDialog(friends, lobby);
            }
        }

        internal void LeaveLobby()
        {
            hostedSecret = null;
            inviteWhenReady = false;
            entered.Clear();
            if (Ready && lobby != 0)
            {
                api.LeaveLobby(matchmaking, lobby);
            }
            lobby = 0;
        }

        internal void Update()
        {
            if (!Ready)
            {
                return;
            }
            api.RunFrame(pipe);
            while (api.GetNextCallback(pipe, message) != 0)
            {
                try
                {
                    Handle((CallbackMessage)Marshal.PtrToStructure(message, typeof(CallbackMessage)));
                }
                finally
                {
                    api.FreeLastCallback(pipe);
                }
            }
            ReadPackets();
            FinishClosing(false);
        }

        internal void Stop()
        {
            if (!Ready)
            {
                return;
            }
            LeaveLobby();
            FinishClosing(true);
            Ready = false;
            api.Shutdown();
            Marshal.FreeHGlobal(message);
            Marshal.FreeHGlobal(packet);
        }

        /// <summary>Reads the lobby Steam passes when a friend accepts an invite with the game closed.</summary>
        internal static bool TryParseLobby(string[] arguments, out ulong id)
        {
            id = 0;
            int i = Array.IndexOf(arguments, ConnectLobbyArgument);
            return i >= 0 && i + 1 < arguments.Length
                && ulong.TryParse(arguments[i + 1], System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out id)
                && id != 0;
        }

        private void Join(ulong id)
        {
            LeaveLobby();
            report("Joining your friend through Steam");
            api.JoinLobby(matchmaking, id);
        }

        private void Handle(CallbackMessage message)
        {
            switch (message.Id)
            {
                case CallbackApiCallCompleted:
                    HandleCallResult(message);
                    break;
                case CallbackJoinRequested:
                    if (message.Size >= 8)
                    {
                        Join((ulong)Marshal.ReadInt64(message.Data));
                    }
                    break;
                case CallbackPacketsWaiting:
                    if (message.Size >= 8)
                    {
                        ulong from = (ulong)Marshal.ReadInt64(message.Data);
                        if (links.ContainsKey(from) || MayCall(from))
                        {
                            api.AcceptP2PSessionWithUser(networking, from);
                        }
                    }
                    break;
                case CallbackConnectFailed:
                    if (message.Size >= 8)
                    {
                        Drop((ulong)Marshal.ReadInt64(message.Data));
                    }
                    break;
                case CallbackLobbyChatUpdate:
                    // Layout: lobby, who changed, who caused it, then 1 for entered and other bits for left.
                    if (message.Size >= 28 && (ulong)Marshal.ReadInt64(message.Data) == lobby
                        && (Marshal.ReadInt32(message.Data, 24) & (EnteredLobby | LostConnection)) == 0)
                    {
                        Drop((ulong)Marshal.ReadInt64(message.Data, 8));
                    }
                    break;
            }
        }

        private void HandleCallResult(CallbackMessage message)
        {
            // Layout: 8-byte call handle, 4-byte result type, 4-byte result size.
            if (message.Size < 16)
            {
                return;
            }
            long call = Marshal.ReadInt64(message.Data);
            int type = Marshal.ReadInt32(message.Data, 8);
            int size = Marshal.ReadInt32(message.Data, 12);
            int expected = type == CallbackLobbyCreated ? 16 : type == CallbackLobbyEnter ? 24 : 0;
            if (expected == 0 || size != expected)
            {
                return;
            }
            IntPtr buffer = Marshal.AllocHGlobal(size);
            try
            {
                byte failed;
                bool ok = api.GetAPICallResult(pipe, (ulong)call, buffer, size, type, out failed) != 0
                    && failed == 0;
                if (type == CallbackLobbyCreated)
                {
                    int result = ok ? Marshal.ReadInt32(buffer) : 0;
                    LobbyCreated(result, result == ResultOk ? (ulong)Marshal.ReadInt64(buffer, 8) : 0);
                }
                else if (ok && Marshal.ReadInt32(buffer, 16) == LobbyEnterSuccess)
                {
                    LobbyEntered((ulong)Marshal.ReadInt64(buffer));
                }
                else
                {
                    report("Could not join: the session is full or has ended.");
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        private void LobbyCreated(int result, ulong id)
        {
            lobbyPending = false;
            if (result != ResultOk)
            {
                report("Steam refused to open a lobby, code " + result);
                return;
            }
            if (hostedSecret == null)
            {
                api.LeaveLobby(matchmaking, id); // Hosting was stopped while Steam was working on it.
                return;
            }
            lobby = id;
            api.SetLobbyData(matchmaking, lobby, SecretKey, BitConverter.ToString(hostedSecret));
            report("Steam: ready to invite a friend");
            if (inviteWhenReady)
            {
                inviteWhenReady = false;
                Invite();
            }
        }

        private void LobbyEntered(ulong id)
        {
            lobby = id;
            byte[] secret;
            if (!TryParseSecret(ReadText(api.GetLobbyData(matchmaking, id, SecretKey)), out secret))
            {
                LeaveLobby();
                report("Could not join: that is not a session of this mod.");
                return;
            }
            ulong host = api.GetLobbyOwner(matchmaking, id);
            InviteAccepted(NewLink(host), secret, () => Ready ? NewLink(host) : null);
        }

        private static bool TryParseSecret(string text, out byte[] secret)
        {
            string[] parts = text.Split('-');
            secret = new byte[JoinCode.SecretSize];
            if (parts.Length != secret.Length)
            {
                return false;
            }
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i].Length != 2 || !byte.TryParse(parts[i], System.Globalization.NumberStyles.AllowHexSpecifier,
                    System.Globalization.CultureInfo.InvariantCulture, out secret[i]))
                {
                    return false;
                }
            }
            return true;
        }

        private void ReadPackets()
        {
            uint size;
            for (int i = 0; i < PacketsPerUpdate && api.IsP2PPacketAvailable(networking, out size, 0) != 0; i++)
            {
                uint read;
                ulong from;
                // A packet larger than our buffer is cut off by Steam, never written past the end.
                if (api.ReadP2PPacket(networking, packet, Wire.MaxMessage, out read, out from, 0) == 0)
                {
                    return;
                }
                bool whole = size >= 1 && size <= Wire.MaxMessage && read == size;
                byte[] content = new byte[whole ? read : 0];
                Marshal.Copy(packet, content, 0, content.Length);
                SteamLink link;
                if (!links.TryGetValue(from, out link))
                {
                    // Anything but a greeting is left over from a link that has ended.
                    if (!whole || content[0] != (byte)Kind.Hello || !MayCall(from))
                    {
                        continue;
                    }
                    link = NewLink(from);
                    FriendArrived(link);
                }
                if (whole)
                {
                    link.Received(content);
                }
                else
                {
                    link.Close();
                }
            }
        }

        /// <summary>Whether this player is, or was, in the lobby we host.</summary>
        private bool MayCall(ulong id)
        {
            if (hostedSecret != null && InLobby(id))
            {
                entered.Add(id);
            }
            return hostedSecret != null && entered.Contains(id);
        }

        private bool InLobby(ulong id)
        {
            if (lobby == 0)
            {
                return false;
            }
            int count = Math.Min(api.GetNumLobbyMembers(matchmaking, lobby), MaxPlayers);
            for (int i = 0; i < count; i++)
            {
                if (api.GetLobbyMemberByIndex(matchmaking, lobby, i) == id)
                {
                    return true;
                }
            }
            return false;
        }

        private SteamLink NewLink(ulong id)
        {
            Drop(id);
            closing.Remove(id);
            return links[id] = new SteamLink(this, id);
        }

        private void Drop(ulong id)
        {
            SteamLink link;
            if (links.TryGetValue(id, out link))
            {
                link.Close();
            }
        }

        private void FinishClosing(bool all)
        {
            foreach (ulong id in new List<ulong>(closing.Keys))
            {
                if (all || clock() > closing[id])
                {
                    api.CloseP2PSessionWithUser(networking, id);
                    closing.Remove(id);
                }
            }
        }

        private bool Send(ulong id, byte[] content)
        {
            if (!Ready)
            {
                return false; // Steam is shut down, and calling into it now would crash the game.
            }
            IntPtr buffer = Marshal.AllocHGlobal(content.Length);
            try
            {
                Marshal.Copy(content, 0, buffer, content.Length);
                return api.SendP2PPacket(networking, id, buffer, (uint)content.Length, SendReliable, 0) != 0;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        private static string ReadText(IntPtr text)
        {
            const int limit = 256;
            if (text == IntPtr.Zero)
            {
                return string.Empty;
            }
            int size = 0;
            while (size < limit && Marshal.ReadByte(text, size) != 0)
            {
                size++;
            }
            byte[] bytes = new byte[size];
            Marshal.Copy(text, bytes, 0, size);
            return Encoding.UTF8.GetString(bytes);
        }

        /// <summary>Messages to and from one Steam user. Steam keeps them whole and in order.</summary>
        private sealed class SteamLink : ILink
        {
            private const int MaxWaiting = 4000;

            private readonly SteamFriends steam;
            private readonly ulong id;
            private readonly Queue<byte[]> waiting = new Queue<byte[]>();
            private bool open = true;

            internal SteamLink(SteamFriends steam, ulong id)
            {
                this.steam = steam;
                this.id = id;
            }

            public bool Alive { get { return open || waiting.Count > 0; } }

            public void Send(byte[] message)
            {
                if (open && !steam.Send(id, message))
                {
                    Close();
                }
            }

            public bool TryReceive(out byte[] message)
            {
                message = waiting.Count > 0 ? waiting.Dequeue() : null;
                return message != null;
            }

            public void Close()
            {
                if (open)
                {
                    open = false;
                    steam.links.Remove(id);
                    steam.closing[id] = steam.clock() + ForgetSeconds;
                }
            }

            internal void Received(byte[] message)
            {
                if (waiting.Count >= MaxWaiting)
                {
                    waiting.Clear();
                    Close();
                    return;
                }
                waiting.Enqueue(message);
            }
        }

        [StructLayout(LayoutKind.Sequential, Pack = 8)]
        private struct CallbackMessage
        {
            public int User;
            public int Id;
            public IntPtr Data;
            public int Size;
        }

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibrary(string path);
    }
}
