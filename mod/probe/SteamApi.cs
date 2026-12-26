using System;
using System.Runtime.InteropServices;

namespace CWMultiplayer.Probe
{
    /// <summary>
    /// The functions we use from steam_api.dll, looked up one by one in the loaded library.
    /// The game's old Mono ignores a library loaded from another folder when it resolves
    /// DllImport("steam_api"), so that shorter way does not work here.
    /// Steam's one-byte bools are kept as bytes.
    /// </summary>
    internal sealed class SteamApi
    {
        internal readonly GetByte Init;
        internal readonly Run Shutdown;
        internal readonly GetInt GetPipe;
        internal readonly Run DispatchInit;
        internal readonly RunOnPipe RunFrame;
        internal readonly NextCallback GetNextCallback;
        internal readonly RunOnPipe FreeLastCallback;
        internal readonly CallResult GetAPICallResult;
        internal readonly GetPointer Friends;
        internal readonly GetPointer Matchmaking;
        internal readonly GetPointer Utils;
        internal readonly SelfToUInt GetAppID;
        internal readonly SelfToByte IsOverlayEnabled;
        internal readonly SelfWithId ActivateGameOverlayInviteDialog;
        internal readonly CreateLobbyCall CreateLobby;
        internal readonly SelfWithIdToId JoinLobby;
        internal readonly SelfWithId LeaveLobby;
        internal readonly SelfWithIdToInt GetNumLobbyMembers;

        private readonly IntPtr library;

        internal SteamApi(IntPtr library)
        {
            this.library = library;
            Init = Find<GetByte>("SteamAPI_Init");
            Shutdown = Find<Run>("SteamAPI_Shutdown");
            GetPipe = Find<GetInt>("SteamAPI_GetHSteamPipe");
            DispatchInit = Find<Run>("SteamAPI_ManualDispatch_Init");
            RunFrame = Find<RunOnPipe>("SteamAPI_ManualDispatch_RunFrame");
            GetNextCallback = Find<NextCallback>("SteamAPI_ManualDispatch_GetNextCallback");
            FreeLastCallback = Find<RunOnPipe>("SteamAPI_ManualDispatch_FreeLastCallback");
            GetAPICallResult = Find<CallResult>("SteamAPI_ManualDispatch_GetAPICallResult");
            Friends = Find<GetPointer>("SteamAPI_SteamFriends_v017");
            Matchmaking = Find<GetPointer>("SteamAPI_SteamMatchmaking_v009");
            Utils = Find<GetPointer>("SteamAPI_SteamUtils_v010");
            GetAppID = Find<SelfToUInt>("SteamAPI_ISteamUtils_GetAppID");
            IsOverlayEnabled = Find<SelfToByte>("SteamAPI_ISteamUtils_IsOverlayEnabled");
            ActivateGameOverlayInviteDialog = Find<SelfWithId>("SteamAPI_ISteamFriends_ActivateGameOverlayInviteDialog");
            CreateLobby = Find<CreateLobbyCall>("SteamAPI_ISteamMatchmaking_CreateLobby");
            JoinLobby = Find<SelfWithIdToId>("SteamAPI_ISteamMatchmaking_JoinLobby");
            LeaveLobby = Find<SelfWithId>("SteamAPI_ISteamMatchmaking_LeaveLobby");
            GetNumLobbyMembers = Find<SelfWithIdToInt>("SteamAPI_ISteamMatchmaking_GetNumLobbyMembers");
        }

        private T Find<T>(string name) where T : class
        {
            IntPtr address = GetProcAddress(library, name);
            if (address == IntPtr.Zero)
            {
                throw new MissingMethodException("steam_api.dll has no " + name);
            }
            return (T)(object)Marshal.GetDelegateForFunctionPointer(address, typeof(T));
        }

        [DllImport("kernel32", CharSet = CharSet.Ansi, ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr GetProcAddress(IntPtr library, string name);

        private const CallingConvention Cdecl = CallingConvention.Cdecl;

        [UnmanagedFunctionPointer(Cdecl)] internal delegate void Run();
        [UnmanagedFunctionPointer(Cdecl)] internal delegate byte GetByte();
        [UnmanagedFunctionPointer(Cdecl)] internal delegate int GetInt();
        [UnmanagedFunctionPointer(Cdecl)] internal delegate IntPtr GetPointer();
        [UnmanagedFunctionPointer(Cdecl)] internal delegate void RunOnPipe(int pipe);
        [UnmanagedFunctionPointer(Cdecl)] internal delegate byte NextCallback(int pipe, IntPtr message);
        [UnmanagedFunctionPointer(Cdecl)] internal delegate byte CallResult(int pipe, ulong call, IntPtr buffer,
            int size, int expectedType, out byte failed);
        [UnmanagedFunctionPointer(Cdecl)] internal delegate uint SelfToUInt(IntPtr self);
        [UnmanagedFunctionPointer(Cdecl)] internal delegate byte SelfToByte(IntPtr self);
        [UnmanagedFunctionPointer(Cdecl)] internal delegate void SelfWithId(IntPtr self, ulong id);
        [UnmanagedFunctionPointer(Cdecl)] internal delegate ulong SelfWithIdToId(IntPtr self, ulong id);
        [UnmanagedFunctionPointer(Cdecl)] internal delegate int SelfWithIdToInt(IntPtr self, ulong id);
        [UnmanagedFunctionPointer(Cdecl)] internal delegate ulong CreateLobbyCall(IntPtr self, int type, int maxMembers);
    }
}
