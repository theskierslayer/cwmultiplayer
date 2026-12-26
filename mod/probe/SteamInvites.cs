using System;
using System.IO;
using System.Runtime.InteropServices;

namespace CWMultiplayer.Probe
{
    // The game has its own class called Environment.
    using Environment = System.Environment;

    /// <summary>
    /// Smallest use of Steam that answers one question: can this mod open a lobby and the friend
    /// invite window under Cold Waters' own app ID? It talks to steam_api.dll (Steamworks SDK 1.57)
    /// directly because the ready-made C# wrapper needs a newer .NET than the game has.
    /// No Steam IDs are logged.
    /// </summary>
    internal sealed class SteamInvites
    {
        private const string ColdWatersAppId = "541210";
        private const string ConnectLobbyArgument = "+connect_lobby";
        private const int LobbyTypeFriendsOnly = 1;
        private const int MaxPlayers = 2;
        private const int ResultOk = 1;
        private const int LobbyEnterSuccess = 1;

        private const int CallbackOverlayActivated = 331;
        private const int CallbackJoinRequested = 333;
        private const int CallbackLobbyEnter = 504;
        private const int CallbackLobbyChatUpdate = 506;
        private const int CallbackLobbyCreated = 513;
        private const int CallbackApiCallCompleted = 703;

        private readonly Action<string> report;
        private bool ready;
        private int pipe;
        private IntPtr friends;
        private IntPtr matchmaking;
        private IntPtr utils;
        private ulong lobby;
        private bool lobbyPending;

        internal SteamInvites(Action<string> report)
        {
            this.report = report;
        }

        internal void Start(string pluginFolder)
        {
            string library = Path.Combine(pluginFolder, "steam_api.dll");
            // Loading by full path first makes the DllImports below use this copy.
            if (LoadLibrary(library) == IntPtr.Zero)
            {
                report("Steam: could not load steam_api.dll, error " + Marshal.GetLastWin32Error());
                return;
            }
            // Steam sets this when it starts the game. It is only missing when the exe is started directly.
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SteamAppId")))
            {
                Environment.SetEnvironmentVariable("SteamAppId", ColdWatersAppId);
            }
            if (!SteamAPI_Init())
            {
                report("Steam: not available. Is Steam running?");
                return;
            }
            SteamAPI_ManualDispatch_Init();
            pipe = SteamAPI_GetHSteamPipe();
            friends = SteamAPI_SteamFriends_v017();
            matchmaking = SteamAPI_SteamMatchmaking_v009();
            utils = SteamAPI_SteamUtils_v010();
            if (friends == IntPtr.Zero || matchmaking == IntPtr.Zero || utils == IntPtr.Zero)
            {
                report("Steam: this Steam client does not offer the expected functions");
                SteamAPI_Shutdown();
                return;
            }
            ready = true;
            report("Steam: connected, app ID " + SteamAPI_ISteamUtils_GetAppID(utils));
            JoinFromCommandLine(Environment.GetCommandLineArgs());
        }

        /// <summary>Opens the invite window, creating the lobby first if there is none.</summary>
        internal void Invite()
        {
            if (!ready)
            {
                report("Steam: not available");
            }
            else if (lobby != 0)
            {
                OpenInviteWindow();
            }
            else if (!lobbyPending)
            {
                lobbyPending = true;
                report("Steam: creating lobby");
                SteamAPI_ISteamMatchmaking_CreateLobby(matchmaking, LobbyTypeFriendsOnly, MaxPlayers);
            }
        }

        internal void Update()
        {
            if (!ready)
            {
                return;
            }
            SteamAPI_ManualDispatch_RunFrame(pipe);
            CallbackMessage message;
            while (SteamAPI_ManualDispatch_GetNextCallback(pipe, out message))
            {
                try
                {
                    Handle(message);
                }
                finally
                {
                    SteamAPI_ManualDispatch_FreeLastCallback(pipe);
                }
            }
        }

        internal void Stop()
        {
            if (!ready)
            {
                return;
            }
            ready = false;
            if (lobby != 0)
            {
                SteamAPI_ISteamMatchmaking_LeaveLobby(matchmaking, lobby);
            }
            SteamAPI_Shutdown();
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

        private void JoinFromCommandLine(string[] arguments)
        {
            ulong id;
            if (TryParseLobby(arguments, out id))
            {
                Join(id);
            }
        }

        private void Join(ulong id)
        {
            if (lobby != 0 && lobby != id)
            {
                SteamAPI_ISteamMatchmaking_LeaveLobby(matchmaking, lobby);
                lobby = 0;
            }
            report("Steam: joining a friend's lobby");
            SteamAPI_ISteamMatchmaking_JoinLobby(matchmaking, id);
        }

        private void OpenInviteWindow()
        {
            if (!SteamAPI_ISteamUtils_IsOverlayEnabled(utils))
            {
                report("Steam: lobby is open, but the Steam overlay is off, so the invite window cannot show");
                return;
            }
            report("Steam: opening the invite window");
            SteamAPI_ISteamFriends_ActivateGameOverlayInviteDialog(friends, lobby);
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
                case CallbackLobbyChatUpdate:
                    if (lobby != 0)
                    {
                        report("Steam: players in lobby: "
                            + SteamAPI_ISteamMatchmaking_GetNumLobbyMembers(matchmaking, lobby));
                    }
                    break;
                case CallbackOverlayActivated:
                    if (message.Size >= 1)
                    {
                        report("Steam: overlay " + (Marshal.ReadByte(message.Data) != 0 ? "opened" : "closed"));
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
                bool failed;
                bool ok = SteamAPI_ManualDispatch_GetAPICallResult(pipe, (ulong)call, buffer, size, type, out failed)
                    && !failed;
                if (type == CallbackLobbyCreated)
                {
                    lobbyPending = false;
                    int result = ok ? Marshal.ReadInt32(buffer) : 0;
                    if (result != ResultOk)
                    {
                        report("Steam: lobby refused, code " + result);
                        return;
                    }
                    lobby = (ulong)Marshal.ReadInt64(buffer, 8);
                    report("Steam: lobby created");
                    OpenInviteWindow();
                }
                else if (ok && Marshal.ReadInt32(buffer, 16) == LobbyEnterSuccess)
                {
                    lobby = (ulong)Marshal.ReadInt64(buffer);
                    report("Steam: joined the lobby");
                }
                else
                {
                    report("Steam: could not join the lobby");
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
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

        private const string Dll = "steam_api";
        private const CallingConvention Cdecl = CallingConvention.Cdecl;

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibrary(string path);

        [DllImport(Dll, CallingConvention = Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        private static extern bool SteamAPI_Init();

        [DllImport(Dll, CallingConvention = Cdecl)]
        private static extern void SteamAPI_Shutdown();

        [DllImport(Dll, CallingConvention = Cdecl)]
        private static extern int SteamAPI_GetHSteamPipe();

        [DllImport(Dll, CallingConvention = Cdecl)]
        private static extern void SteamAPI_ManualDispatch_Init();

        [DllImport(Dll, CallingConvention = Cdecl)]
        private static extern void SteamAPI_ManualDispatch_RunFrame(int pipe);

        [DllImport(Dll, CallingConvention = Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        private static extern bool SteamAPI_ManualDispatch_GetNextCallback(int pipe, out CallbackMessage message);

        [DllImport(Dll, CallingConvention = Cdecl)]
        private static extern void SteamAPI_ManualDispatch_FreeLastCallback(int pipe);

        [DllImport(Dll, CallingConvention = Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        private static extern bool SteamAPI_ManualDispatch_GetAPICallResult(int pipe, ulong call, IntPtr buffer,
            int size, int expectedType, [MarshalAs(UnmanagedType.I1)] out bool failed);

        [DllImport(Dll, CallingConvention = Cdecl)]
        private static extern IntPtr SteamAPI_SteamFriends_v017();

        [DllImport(Dll, CallingConvention = Cdecl)]
        private static extern IntPtr SteamAPI_SteamMatchmaking_v009();

        [DllImport(Dll, CallingConvention = Cdecl)]
        private static extern IntPtr SteamAPI_SteamUtils_v010();

        [DllImport(Dll, CallingConvention = Cdecl)]
        private static extern uint SteamAPI_ISteamUtils_GetAppID(IntPtr self);

        [DllImport(Dll, CallingConvention = Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        private static extern bool SteamAPI_ISteamUtils_IsOverlayEnabled(IntPtr self);

        [DllImport(Dll, CallingConvention = Cdecl)]
        private static extern void SteamAPI_ISteamFriends_ActivateGameOverlayInviteDialog(IntPtr self, ulong lobby);

        [DllImport(Dll, CallingConvention = Cdecl)]
        private static extern ulong SteamAPI_ISteamMatchmaking_CreateLobby(IntPtr self, int type, int maxMembers);

        [DllImport(Dll, CallingConvention = Cdecl)]
        private static extern ulong SteamAPI_ISteamMatchmaking_JoinLobby(IntPtr self, ulong lobby);

        [DllImport(Dll, CallingConvention = Cdecl)]
        private static extern void SteamAPI_ISteamMatchmaking_LeaveLobby(IntPtr self, ulong lobby);

        [DllImport(Dll, CallingConvention = Cdecl)]
        private static extern int SteamAPI_ISteamMatchmaking_GetNumLobbyMembers(IntPtr self, ulong lobby);
    }
}
