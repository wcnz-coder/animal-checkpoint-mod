using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using UnityEngine;

namespace ClimberAnimalMod;

public sealed partial class TransferMod
{
    private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
    private sealed record FriendChoice(ulong Id, string Name);
    private sealed record PresentFriend(ulong Id, string Name, Avatar Avatar);
    private sealed record FriendScan(List<PresentFriend> Players, bool RosterReadable, int Connected, int Ready, int SteamFriends);
    private FriendChoice[] _friendMenu = Array.Empty<FriendChoice>();
    private long _friendCooldown;
    private Func<ulong, string?>? _friendName;
    private static Type? _serverType;
    private static Type? _privateLobbyMod;

    private bool HandleFriendInput(int scene)
    {
        bool opening = Input.GetKeyDown(KeyCode.F6);
        int selected = -1;
        if (!opening)
        {
            for (int i = 0; i < _friendMenu.Length; i++)
                if (Input.GetKeyDown((KeyCode)((int)KeyCode.Alpha1 + i))) { selected = i; break; }
            if (selected < 0) return false;
        }
        try
        {
            if (opening && _friendMenu.Length > 0)
            {
                _friendMenu = Array.Empty<FriendChoice>();
                return true;
            }
            var local = FindLocalAvatar();
            if (local == null)
            {
                _friendMenu = Array.Empty<FriendChoice>();
                Report("Enter the map first", "还没有找到你的角色，请进图后再按 F6。");
                return true;
            }
            if (ReadMember(local.Identity, "isServer") is not true)
            {
                _friendMenu = Array.Empty<FriendChoice>();
                Report("Friend teleport is host-only", "只有当前私房的房主可以使用好友传送。");
                return true;
            }
            if (!TryLobbyRoster(out var members, out bool waiting))
            {
                _friendMenu = Array.Empty<FriendChoice>();
                if (waiting) Report("Waiting for friends to enable the mod", "私房里还有玩家没启用 Attack 私房模组。");
                else Report("Host a ready private mod lobby", "好友传送只在自己开的已就绪私房里可用。");
                return true;
            }
            if (opening)
            {
                var scan = ScanFriends(local, members);
                var choices = new List<FriendChoice>();
                foreach (var player in scan.Players)
                    choices.Add(new FriendChoice(player.Id, player.Name));
                choices.Sort((a, b) =>
                {
                    int order = StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name);
                    return order == 0 ? a.Id.CompareTo(b.Id) : order;
                });
                _friendMenu = choices.ToArray();
                if (_friendMenu.Length == 0) ExplainEmptyMenu(members.Count, scan);
            }
            else
            {
                ulong id = _friendMenu[selected].Id;
                _friendMenu = Array.Empty<FriendChoice>();
                if (Clock.ElapsedMilliseconds < _friendCooldown)
                    Report("Friend teleport cooling down", "好友传送冷却 3 秒，与存档冷却无关。");
                else _teleport = (local, scene, default, id);
            }
            return true;
        }
        catch (Exception ex)
        {
            _friendMenu = Array.Empty<FriendChoice>();
            Report("Friend menu unavailable", "好友菜单暂不可用：" + ex.GetBaseException().Message);
            return true;
        }
    }

    private void DrawFriendMenu()
    {
        if (_friendMenu.Length == 0) return;
        string lines = "Teleport to a Steam friend (F6: close)";
        for (int i = 0; i < _friendMenu.Length; i++)
        {
            var item = _friendMenu[i];
            string id = item.Id.ToString(CultureInfo.InvariantCulture);
            lines += $"\n{i + 1}. {item.Name} (…{id[Math.Max(0, id.Length - 4)..]})";
        }
        float height = 30f + 21f * _friendMenu.Length;
        GUI.Box(new Rect(16f, Math.Max(18f, Checkpoint.HudTop(Screen.height) - height - 8f), 320f, height), lines);
    }

    private bool TryFriendDestination(Avatar local, HostRoute? route, ulong selected, out Vector3 landing)
    {
        landing = default;
        if (route == null || !TryLobbyRoster(out var members, out _))
        {
            Report("Private host sync unavailable", "当前没有可用的私房房主同步路径，未传送。");
            return false;
        }
        foreach (var player in ScanFriends(local, members).Players)
        {
            if (player.Id != selected) continue;
            if (!TryLandingNear(local, player.Avatar, out landing))
            {
                Report("No clear landing near friend", "好友附近没有可落脚的空位，未传送。");
                return false;
            }
            return true;
        }
        Report("Friend no longer on this map", "该好友已不在当前房间或地图，未传送。");
        return false;
    }

    private static bool TryLobbyRoster(out HashSet<ulong> members, out bool waiting)
    {
        members = new HashSet<ulong>();
        waiting = false;
        // This pack already enforces private + opted-in rooms in Climber Attack v0.1.1.
        // Reuse that selection without changing its matchmaking or permission checks.
        var type = _privateLobbyMod ??= FindType("ClimberAttack.AttackMod");
        if (type == null || type.Assembly.GetName().Name != "ClimberAttack") return false;
        var mod = type.GetField("_running", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null);
        if (mod == null || type.GetField("_ownedPrivate", PrivateInstance)?.GetValue(mod) is not ulong room || room == 0)
            return false;
        var gate = type.GetMethod("LobbyGate", PrivateInstance)?.Invoke(mod, null)?.ToString();
        if (gate != "Ready")
        {
            waiting = gate == "Waiting";
            return false;
        }
        object? steam = type.GetField("_steam", PrivateInstance)?.GetValue(mod);
        if (steam == null) return false;
        var steamType = steam.GetType();
        var count = steamType.GetMethod("Count", PrivateInstance);
        var member = steamType.GetMethod("Member", PrivateInstance);
        var self = steamType.GetMethod("Self", PrivateInstance);
        if (count?.Invoke(steam, new object[] { room }) is not int n || n is < 1 or > 8 ||
            self?.Invoke(steam, null) is not ulong myself || myself == 0 || member == null) return false;
        for (int i = 0; i < n; i++)
            if (member.Invoke(steam, new object[] { room, i }) is not ulong id || id == 0 || !members.Add(id)) return false;
        if (count.Invoke(steam, new object[] { room }) is not int last || last != n || !members.Remove(myself)) return false;
        return true;
    }

    private void ExplainEmptyMenu(int roomPeers, FriendScan scan)
    {
        if (roomPeers == 0) Report("No other player in the room", "Steam 房间名单目前只有你。");
        else if (!scan.RosterReadable) Report("Host roster unavailable", "当前游戏版本未能读取房主的连接列表。");
        else if (scan.Connected == 0) Report("No authenticated Steam peers", "房间有人，但房主还没有识别到已验证的 Steam 玩家连接。");
        else if (scan.Ready == 0) Report("Friends are not in the map yet", "已识别房间玩家，但他们还没完成进图。");
        else if (scan.SteamFriends == 0) Report("No Steam friends in the room", "已进图的房间玩家不在你的 Steam 好友列表。");
        else Report("Friends not ready on this map", "已确认 Steam 好友，但还没找到与本机同图的可用角色。");
    }

    private FriendScan ScanFriends(Avatar local, HashSet<ulong> members)
    {
        var players = new List<PresentFriend>();
        if (members.Count == 0) return new FriendScan(players, true, 0, 0, 0);
        var server = _serverType ??= FindType("Il2CppMirror.NetworkServer", "Mirror.NetworkServer");
        var connections = server?.GetProperty("connections", PublicStatic)?.GetValue(null)
            ?? server?.GetField("connections", PublicStatic)?.GetValue(null);
        var values = connections == null ? null : ReadMember(connections, "Values");
        if (!TryReadCollection(values, 16, out var peers)) return new FriendScan(players, false, 0, 0, 0);

        var seen = new HashSet<ulong>();
        int connected = 0, ready = 0, friends = 0;
        foreach (object connection in peers)
        {
            if (ReadMember(connection, "isAuthenticated") is not true || !TrySteamPeer(connection, out ulong id) ||
                !members.Contains(id) || !seen.Add(id)) continue;
            connected++;
            if (ReadMember(connection, "isReady") is not true) continue;
            ready++;
            _friendName ??= new SteamFriendNames().Get;
            string? name = _friendName(id);
            if (name == null) continue;
            friends++;
            var avatar = FindPeerAvatar(local, connection, id);
            if (avatar == null) continue;
            var label = new string(Array.FindAll(name.ToCharArray(), c => !char.IsControl(c) && c != '<' && c != '>')).Trim();
            players.Add(new PresentFriend(id, label.Length == 0 ? "Steam friend" : label[..Math.Min(26, label.Length)], avatar));
        }
        return new FriendScan(players, true, connected, ready, friends);
    }

    private static bool TrySteamPeer(object connection, out ulong id)
    {
        id = 0;
        if (ReadMember(connection, "address") is not string address) return false;
        const string prefix = "steam://";
        if (address.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) address = address[prefix.Length..].TrimEnd('/');
        return ulong.TryParse(address, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id != 0;
    }

    private static Avatar? FindPeerAvatar(Avatar local, object connection, ulong id)
    {
        var primary = ReadMember(connection, "identity");
        var actor = LiveAvatar(primary, local, id, allowRigidbody: true);
        if (actor != null) return actor;
        // During scene transitions the connection's primary object can still be a lobby
        // object. Only consider its own server-spawned movement avatar, not scene-wide objects.
        if (!TryReadCollection(ReadMember(connection, "owned"), 64, out var owned)) return null;
        Avatar? found = null;
        foreach (var candidate in owned)
        {
            var current = LiveAvatar(candidate, local, id, allowRigidbody: false);
            if (current == null) continue;
            if (found != null && found.Owner != current.Owner) return null;
            found = current;
        }
        return found;
    }

    private static Avatar? LiveAvatar(object? value, Avatar local, ulong id, bool allowRigidbody)
    {
        if (value is not Component identity || identity == null || identity.GetInstanceID() == local.Owner ||
            ReadMember(identity, "isServer") is not true) return null;
        var owner = ReadMember(identity, "connectionToClient");
        if (owner == null || !TrySteamPeer(owner, out ulong peer) || peer != id) return null;
        var avatar = FindAvatar(identity);
        if (avatar == null || (!allowRigidbody && avatar.Controller == null && !avatar.Kind.EndsWith(".rb", StringComparison.Ordinal)) ||
            GetLandingCollider(avatar) == null ||
            avatar.Transform.gameObject.scene.handle != local.Transform.gameObject.scene.handle) return null;
        return avatar;
    }

    private static bool TryReadCollection(object? collection, int limit, out List<object> objects)
    {
        objects = new List<object>();
        if (collection == null) return false;
        if (collection is IEnumerable values)
        {
            foreach (object? entry in values)
            {
                if (objects.Count >= limit) return false;
                if (entry != null) objects.Add(entry);
            }
            return true;
        }
        // Il2CppSystem collections expose a generated enumerator, not CLR IEnumerable.
        var iterator = collection.GetType().GetMethod("GetEnumerator", PublicInstance, null, Type.EmptyTypes, null)
            ?.Invoke(collection, null);
        if (iterator == null) return false;
        var moveNext = iterator.GetType().GetMethod("MoveNext", PublicInstance, null, Type.EmptyTypes, null);
        var current = iterator.GetType().GetProperty("Current", PublicInstance);
        if (moveNext == null || current == null) return false;
        for (int i = 0; i <= limit; i++)
        {
            if (moveNext.Invoke(iterator, null) is not true) return true;
            if (i == limit) return false;
            if (current.GetValue(iterator) is object entry) objects.Add(entry);
        }
        return false;
    }

    private static Collider? GetLandingCollider(Avatar avatar)
    {
        Collider? shape = avatar.Controller;
        if (shape == null && avatar.Body != null) shape = avatar.Transform.GetComponent<Collider>();
        return shape != null && shape.enabled && !shape.isTrigger ? shape : null;
    }

    private static bool TryLandingNear(Avatar local, Avatar friend, out Vector3 landing)
    {
        landing = default;
        var localCollider = GetLandingCollider(local);
        var friendCollider = GetLandingCollider(friend);
        if (localCollider == null || friendCollider == null) return false;
        var localBounds = localCollider.bounds;
        var friendBounds = friendCollider.bounds;
        var position = local.Position;
        var extents = localBounds.extents;
        float radius = Math.Max(extents.x, extents.z);
        if (!float.IsFinite(radius) || !float.IsFinite(extents.y) ||
            radius <= 0 || extents.y < radius || extents.y > 3f) return false;
        float spacing = Math.Max(friendBounds.extents.x, friendBounds.extents.z) + radius + 0.65f;
        float feet = friendBounds.min.y;
        float baseOffset = position.y - localBounds.min.y;
        var centerOffset = localBounds.center;
        for (int ring = 0; ring < 2; ring++)
        for (int i = 0; i < 8; i++)
        {
            double angle = i * Math.PI / 4;
            float distance = spacing + ring * .65f;
            var origin = new Vector3(friendBounds.center.x + (float)Math.Cos(angle) * distance,
                feet + 0.85f, friendBounds.center.z + (float)Math.Sin(angle) * distance);
            if (!Physics.Raycast(origin, new Vector3(0, -1, 0), out var hit, 1.7f, ~0, QueryTriggerInteraction.Ignore) ||
                hit.collider == null || hit.normal.y < .65f ||
                IsWithin(local.Identity.transform, hit.collider.transform) ||
                IsWithin(friend.Identity.transform, hit.collider.transform)) continue;
            const float gap = .08f;
            var low = new Vector3(hit.point.x, hit.point.y + gap + radius, hit.point.z);
            var high = new Vector3(hit.point.x, hit.point.y + gap + 2 * extents.y - radius, hit.point.z);
            if (Physics.CheckCapsule(low, high, radius, ~0, QueryTriggerInteraction.Ignore)) continue;
            var next = new Point(hit.point.x + position.x - centerOffset.x, hit.point.y + gap + baseOffset,
                hit.point.z + position.z - centerOffset.z);
            if (!next.IsFinite) continue;
            landing = new Vector3(next.X, next.Y, next.Z);
            return true;
        }
        return false;
    }

    private sealed class SteamFriendNames
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate nint Interface();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)]
        private delegate bool HasFriend(nint self, ulong id, int flags);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate nint Persona(nint self, ulong id);
        private readonly Interface _api;
        private readonly HasFriend _hasFriend;
        private readonly Persona _persona;
        internal SteamFriendNames()
        {
            string game = Path.GetDirectoryName(Environment.ProcessPath) ?? "";
            nint sdk = NativeLibrary.Load(Path.Combine(game, "Climber Animals Together_Data", "Plugins", "x86_64", "steam_api64.dll"));
            T Export<T>(string symbol) where T : Delegate =>
                Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(sdk, symbol));
            _api = Export<Interface>("SteamAPI_SteamFriends_v018");
            _hasFriend = Export<HasFriend>("SteamAPI_ISteamFriends_HasFriend");
            _persona = Export<Persona>("SteamAPI_ISteamFriends_GetFriendPersonaName");
        }
        internal string? Get(ulong id)
        {
            nint steam = _api();
            return steam != 0 && _hasFriend(steam, id, 4)
                ? Marshal.PtrToStringUTF8(_persona(steam, id)) ?? "Steam friend"
                : null;
        }
    }
}
