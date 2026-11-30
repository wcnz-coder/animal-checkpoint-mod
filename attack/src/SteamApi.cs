using System;
using System.Runtime.InteropServices;

namespace ClimberAttack;

// The game strips unused Steamworks.NET methods. Bind the documented flat exports from
// its own SDK DLL, using the interfaces initialized by the game; never initialize Steam here.
internal sealed class SteamApi
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate nint Interface();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate ulong UserId(nint self);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate ulong Id(nint self, ulong room);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate ulong MemberId(nint self, ulong room, int index);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int CountFn(nint self, ulong room);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)]
    private delegate bool LobbyTypeFn(nint self, ulong room, int type);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate nint LobbyRead(nint self, ulong room, [MarshalAs(UnmanagedType.LPUTF8Str)] string key);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)]
    private delegate bool LobbyWrite(nint self, ulong room, [MarshalAs(UnmanagedType.LPUTF8Str)] string key, [MarshalAs(UnmanagedType.LPUTF8Str)] string value);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate nint MemberRead(nint self, ulong room, ulong member, [MarshalAs(UnmanagedType.LPUTF8Str)] string key);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void MemberWrite(nint self, ulong room, [MarshalAs(UnmanagedType.LPUTF8Str)] string key, [MarshalAs(UnmanagedType.LPUTF8Str)] string value);

    private readonly Interface _match, _user;
    private readonly UserId _self;
    private readonly Id _owner;
    private readonly MemberId _member;
    private readonly CountFn _count;
    private readonly LobbyTypeFn _type;
    private readonly LobbyRead _get;
    private readonly LobbyWrite _set;
    private readonly MemberRead _memberGet;
    private readonly MemberWrite _memberSet;

    internal SteamApi(string fullSdkPath)
    {
        nint dll = NativeLibrary.Load(fullSdkPath);
        T Export<T>(string entry) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(dll, "SteamAPI_" + entry));
        _match = Export<Interface>("SteamMatchmaking_v009");
        _user = Export<Interface>("SteamUser_v023");
        _self = Export<UserId>("ISteamUser_GetSteamID");
        _owner = Export<Id>("ISteamMatchmaking_GetLobbyOwner");
        _member = Export<MemberId>("ISteamMatchmaking_GetLobbyMemberByIndex");
        _count = Export<CountFn>("ISteamMatchmaking_GetNumLobbyMembers");
        _type = Export<LobbyTypeFn>("ISteamMatchmaking_SetLobbyType");
        _get = Export<LobbyRead>("ISteamMatchmaking_GetLobbyData");
        _set = Export<LobbyWrite>("ISteamMatchmaking_SetLobbyData");
        _memberGet = Export<MemberRead>("ISteamMatchmaking_GetLobbyMemberData");
        _memberSet = Export<MemberWrite>("ISteamMatchmaking_SetLobbyMemberData");
    }

    private nint Match => _match() is var p && p != 0 ? p : throw new InvalidOperationException("Steam matchmaking is not initialized.");
    internal ulong Self() => _user() is var p && p != 0 ? _self(p) : 0;
    internal ulong Owner(ulong room) => _owner(Match, room);
    internal int Count(ulong room) => _count(Match, room);
    internal ulong Member(ulong room, int i) => _member(Match, room, i);
    internal bool MakePrivate(ulong room) => _type(Match, room, 0); // ELobbyType.k_ELobbyTypePrivate
    internal string? GetData(ulong room, string key) => Marshal.PtrToStringUTF8(_get(Match, room, key));
    internal bool SetData(ulong room, string key, string value) => _set(Match, room, key, value);
    internal string? MemberData(ulong room, ulong member, string key) => Marshal.PtrToStringUTF8(_memberGet(Match, room, member, key));
    internal void SetMemberData(ulong room, string key, string value) => _memberSet(Match, room, key, value);
}
