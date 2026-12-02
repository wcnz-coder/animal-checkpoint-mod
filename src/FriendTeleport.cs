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
    private FriendChoice[] _friendMenu = Array.Empty<FriendChoice>();
    private long _friendCooldown;
    private Func<ulong, string?>? _friendName;
    private static Type? _gamePlayer;
    private static Type? _privateLobbyMod;
    private static MethodInfo? _findInScene;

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
            if (local == null || ReadMember(local.Identity, "isServer") is not true ||
                !TryLobbyRoster(out var members))
            {
                _friendMenu = Array.Empty<FriendChoice>();
                Report("Host a ready private mod lobby", "好友传送只在自己开的已就绪私房里可用。");
                return true;
            }
            if (opening)
            {
                var choices = new List<FriendChoice>();
                foreach (var player in PresentSteamFriends(local, members))
                    choices.Add(new FriendChoice(player.Id, player.Name));
                choices.Sort((a, b) =>
                {
                    int order = StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name);
                    return order == 0 ? a.Id.CompareTo(b.Id) : order;
                });
                _friendMenu = choices.ToArray();
                if (_friendMenu.Length == 0) Report("No Steam friends on this map", "同房同图没有找到可选的 Steam 好友。");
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
        if (route == null || !TryLobbyRoster(out var members))
        {
            Report("Private host sync unavailable", "当前没有可用的私房房主同步路径，未传送。");
            return false;
        }
        foreach (var player in PresentSteamFriends(local, members))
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

    private static bool TryLobbyRoster(out HashSet<ulong> members)
    {
        members = new HashSet<ulong>();
        // This pack already enforces private + opted-in rooms in Climber Attack v0.1.1.
        // Reuse that selection without changing its matchmaking or permission checks.
        var type = _privateLobbyMod ??= FindType("ClimberAttack.AttackMod");
        if (type == null || type.Assembly.GetName().Name != "ClimberAttack") return false;
        var mod = type.GetField("_running", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null);
        if (mod == null || type.GetMethod("LobbyGate", PrivateInstance)?.Invoke(mod, null)?.ToString() != "Ready" ||
            type.GetField("_ownedPrivate", PrivateInstance)?.GetValue(mod) is not ulong room || room == 0) return false;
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

    private IEnumerable<(ulong Id, string Name, Avatar Avatar)> PresentSteamFriends(Avatar local, HashSet<ulong> members)
    {
        var type = _gamePlayer ??= FindType("Il2Cpp.GamePlayer", "GamePlayer");
        if (type == null || members.Count == 0) yield break;
        _findInScene ??= Array.Find(typeof(UnityEngine.Object).GetMethods(PublicStatic),
            m => m.IsGenericMethodDefinition && m.Name == "FindObjectsOfType" && m.GetParameters().Length == 0);
        if (_findInScene?.MakeGenericMethod(type).Invoke(null, null) is not IEnumerable players) yield break;
        var seen = new HashSet<ulong>();
        foreach (object? player in players)
        {
            if (player is not Component component || component == null ||
                ReadMember(component, "playerSteamId") is not ulong id || !members.Contains(id) ||
                ReadMember(component, "netIdentity") is not Component identity || identity == null ||
                identity.GetInstanceID() == local.Owner || ReadMember(identity, "isServer") is not true) continue;
            var connection = ReadMember(identity, "connectionToClient");
            if (connection == null || ReadMember(connection, "address") is not string address ||
                !ulong.TryParse(address, NumberStyles.None, CultureInfo.InvariantCulture, out ulong peer) || peer != id)
                continue;
            var avatar = FindAvatar(identity);
            if (avatar?.Controller == null || !avatar.Controller.enabled ||
                avatar.Transform.gameObject.scene.handle != local.Transform.gameObject.scene.handle) continue;
            _friendName ??= new SteamFriendNames().Get;
            string? name = _friendName(id);
            if (name == null || !seen.Add(id)) continue;
            var label = new string(Array.FindAll(name.ToCharArray(), c => !char.IsControl(c) && c != '<' && c != '>')).Trim();
            yield return (id, label.Length == 0 ? "Steam friend" : label[..Math.Min(26, label.Length)], avatar);
        }
    }

    private static bool TryLandingNear(Avatar local, Avatar friend, out Vector3 landing)
    {
        landing = default;
        if (local.Controller == null || friend.Controller == null) return false;
        var localBounds = local.Controller.bounds;
        var friendBounds = friend.Controller.bounds;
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
