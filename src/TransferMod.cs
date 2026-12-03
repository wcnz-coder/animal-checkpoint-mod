using System;
using System.Collections;
using System.Diagnostics;
using System.Reflection;
using MelonLoader;
using UnityEngine;
using UnityEngine.SceneManagement;

[assembly: MelonInfo(typeof(ClimberAnimalMod.TransferMod), "Animal Checkpoint Mod", "1.2.1", "crosakabc / wcnz-coder")]
[assembly: MelonGame("x", "Climber Animals Together")]

namespace ClimberAnimalMod;

public sealed partial class TransferMod : MelonMod
{
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private readonly Checkpoint _checkpoint = new();
    private Run? _activeRun;
    private static Type? _clientType;
    private static MethodInfo? _findChild;
    private static MethodInfo? _findChildren;
    private static Type? _primaryMoverType;
    private static Type? _secondaryMoverType;
    private static Type? _networkTransformType;
    private Pending? _pending;
    private (Avatar Avatar, int Scene, Vector3 Destination, ulong Friend)? _teleport;
    private string _toast = "";
    private long _toastUntil;
    private const BindingFlags PublicStatic = BindingFlags.Public | BindingFlags.Static;
    private const BindingFlags PublicInstance = BindingFlags.Public | BindingFlags.Instance;
    private sealed record Avatar(Component Identity, Transform Transform, Rigidbody? Body, CharacterController? Controller, string Kind)
    {
        internal int Owner => Identity.GetInstanceID();
        internal Vector3 Position => Body != null ? Body.position : Transform.position;
    }
    private sealed record HostRoute(Component NetworkTransform, Transform Target, MethodInfo Notify, MethodInfo Reset);
    private sealed record Pending(Avatar Avatar, Vector3 Destination, long Started, long NextSample, bool Reached, bool ToFriend);

    public override void OnInitializeMelon() =>
        LoggerInstance.Msg("Ctrl+S 存档；Ctrl+Z 回到存档点；自己开的已就绪私房可按 F6 选择好友传送。");

    public override void OnUpdate()
    {
        int scene = SceneManager.GetActiveScene().handle;
        if (_checkpoint.ObserveScene(scene))
        {
            _activeRun = null;
            _pending = null;
            _teleport = null;
            _toastUntil = 0;
            _friendMenu = Array.Empty<FriendChoice>();
            _friendCooldown = 0;
        }
        VerifyReturn();
        if (HandleFriendInput(scene)) return;
        if (!Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl)) return;
        bool save = Input.GetKeyDown(KeyCode.S);
        bool restore = Input.GetKeyDown(KeyCode.Z);
        if (!save && !restore) return;

        try
        {
            var actor = FindLocalAvatar();
            if (actor == null)
            {
                Report("No local player found", "未找到当前本地玩家。");
                return;
            }

            var run = new Run(scene, actor.Owner);
            var checkpoint = _checkpoint;
            if (_activeRun != run) checkpoint.ClearPoint();
            _activeRun = run;

            if (save)
            {
                Vector3 p = actor.Position;
                var outcome = checkpoint.Place(run, new Point(p.x, p.y, p.z),
                    Clock.ElapsedMilliseconds, out long remaining);
                if (outcome == Placement.Saved)
                    Report("Checkpoint saved - Ctrl+Z to return", $"已放置存档点，下次放置需等 5 分钟。角色控制器：{actor.Kind}");
                else if (outcome == Placement.CoolingDown)
                    Report($"Checkpoint cooldown: {(remaining + 999) / 1000}s", $"仍在冷却：{(remaining + 999) / 1000} 秒。原存档点不变。");
                else Report("Invalid position", "当前位置无效，未放置存档点。");
            }
            else if (checkpoint.TryRestore(run, out var p))
            {
                var destination = new Vector3(p.X, p.Y, p.Z);
                if (DistanceSquared(actor.Position, destination) < 0.04f)
                {
                    Report("Already at checkpoint", "当前位置已在存档点附近。");
                    return;
                }
                // Apply once after the game's movement update, not as a series of writes.
                _teleport = (actor, scene, destination, 0);
            }
            else Report("No checkpoint in this run", "当前关卡没有自己的存档点。");
        }
        catch (Exception ex)
        {
            Report("Checkpoint operation failed", "存档操作未完成：" + ex.GetBaseException().Message);
        }
    }

    public override void OnGUI()
    {
        if (Clock.ElapsedMilliseconds < _toastUntil)
            GUI.Box(new Rect(16f, Checkpoint.HudTop(Screen.height), 320f, 33f), _toast);
        DrawFriendMenu();
    }

    public override void OnLateUpdate()
    {
        if (_teleport is not { } request) return;
        _teleport = null;
        try
        {
            if (SceneManager.GetActiveScene().handle != request.Scene) return;
            var actor = FindLocalAvatar();
            if (actor == null || actor.Owner != request.Avatar.Owner ||
                actor.Transform != request.Avatar.Transform) return;

            var route = FindHostRoute(actor);
            Vector3 destination = request.Destination;
            bool toFriend = request.Friend != 0;
            if (toFriend && !TryFriendDestination(actor, route, request.Friend, out destination)) return;
            if (route != null)
            {
                Vector3 a = actor.Position, t = route.Target.position, d = destination;
                var anchorDestination = new Vector3(t.x + d.x - a.x, t.y + d.y - a.y, t.z + d.z - a.z);
                if (route.Target != actor.Transform) route.Target.position = anchorDestination;
                MoveAvatar(actor, d);
                // This build's Mirror uses a server-side reset and the public server-to-clients
                // teleport notification. Never send a client command or modify network authority.
                route.Reset.Invoke(route.NetworkTransform, null);
                route.Notify.Invoke(route.NetworkTransform, new object[] { anchorDestination });
                if (toFriend)
                {
                    _friendCooldown = Clock.ElapsedMilliseconds + 3000;
                    LoggerInstance.Msg("已向同房好友身边传送自己的角色，正在确认位置。");
                }
                else LoggerInstance.Msg("已从本地房主的同步组件传送到自己的存档点。正在确认位置。");
            }
            else
            {
                MoveAvatar(actor, request.Destination);
                LoggerInstance.Msg(ReadMember(actor.Identity, "isServer") is true
                    ? "未找到这个角色的同步组件，已执行本地传送，正在确认位置。"
                    : "已执行本地存档点传送，正在确认位置。");
            }
            long now = Clock.ElapsedMilliseconds;
            _pending = new Pending(actor, destination, now, now + 60, false, toFriend);
        }
        catch (Exception ex)
        {
            Report(request.Friend != 0 ? "Friend teleport failed" : "Checkpoint teleport failed",
                (request.Friend != 0 ? "好友传送未完成：" : "存档点传送未完成：") + ex.GetBaseException().Message);
        }
    }

    private static HostRoute? FindHostRoute(Avatar actor)
    {
        if (ReadMember(actor.Identity, "isServer") is not true ||
            ReadMember(actor.Identity, "isLocalPlayer") is not true) return null;
        var type = _networkTransformType ??= FindType("Il2CppMirror.NetworkTransformBase", "Mirror.NetworkTransformBase");
        if (type == null) return null;
        var notify = type.GetMethod("RpcTeleport", PublicInstance, null, new[] { typeof(Vector3) }, null);
        var reset = type.GetMethod("ResetState", PublicInstance, null, Type.EmptyTypes, null);
        if (notify == null || reset == null) return null;
        _findChildren ??= Array.Find(typeof(Component).GetMethods(PublicInstance),
            m => m.IsGenericMethodDefinition && m.Name == "GetComponentsInChildren" && m.GetParameters().Length == 0);
        try
        {
            if (_findChildren?.MakeGenericMethod(type).Invoke(actor.Identity, null) is not IEnumerable list) return null;
            HostRoute? best = null;
            int bestDepth = int.MaxValue;
            foreach (object? value in list)
            {
                if (value is not Behaviour network || network == null || !network.isActiveAndEnabled ||
                    ReadMember(network, "isServer") is not true ||
                    ReadMember(network, "syncPosition") is not true ||
                    ReadMember(network, "netIdentity") is not Component owner || owner == null ||
                    owner.GetInstanceID() != actor.Owner ||
                    ReadMember(network, "target") is not Transform target || target == null ||
                    !IsWithin(actor.Identity.transform, target)) continue;

                int depth = 0;
                for (var t = actor.Transform; t != null && depth < bestDepth; t = t.parent, depth++)
                    if (t == target)
                    {
                        best = new HostRoute(network, target, notify, reset);
                        bestDepth = depth;
                        break;
                    }
            }
            return best;
        }
        catch (TargetInvocationException) { return null; }
        catch (ArgumentException) { return null; }
    }

    private static void MoveAvatar(Avatar actor, Vector3 destination)
    {
        // Reposition only the local avatar, then let normal physics and game sync resume.
        var controller = actor.Controller;
        var body = actor.Body;
        bool resetController = controller != null && controller.enabled;
        if (resetController) controller!.enabled = false;
        try
        {
            if (body != null)
            {
                body.position = destination;
                if (!body.isKinematic)
                {
                    body.velocity = Vector3.zero;
                    body.angularVelocity = Vector3.zero;
                }
            }
            actor.Transform.position = destination;
        }
        finally
        {
            if (resetController && controller != null) controller.enabled = true;
        }
        Physics.SyncTransforms();
    }

    private void VerifyReturn()
    {
        long now = Clock.ElapsedMilliseconds;
        if (_pending is not { } p || now < p.NextSample) return;
        _pending = null;
        try
        {
            var current = FindLocalAvatar();
            if (current == null || current.Owner != p.Avatar.Owner ||
                current.Transform != p.Avatar.Transform)
            {
                Report("Checkpoint return not verified", "角色已切换，未确认回档。");
                return;
            }
            float error = DistanceSquared(current.Position, p.Destination);
            if (now - p.Started < 350)
            {
                _pending = p with { Reached = p.Reached || error <= 1f, NextSample = now + 60 };
                return;
            }
            double meters = Math.Sqrt(error);
            switch (Checkpoint.AssessReturn(error, p.Reached))
            {
                case ReturnResult.Reached:
                    if (p.ToFriend) Report("Teleported near friend", "已到达所选好友身边。");
                    else Report("Returned to checkpoint", "已确认角色回到自己的存档点。");
                    break;
                case ReturnResult.NearbyAfterArrival:
                    if (p.ToFriend) Report("Teleported nearby", $"已到达好友附近，随后偏移 {meters:F1} 米。");
                    else Report("Returned nearby", $"已到过存档点，随后偏移了 {meters:F1} 米，仍在附近。");
                    break;
                default:
                    if (p.ToFriend) Report("Friend teleport did not hold", $"好友传送后位置未保持（距落点 {meters:F1} 米）。");
                    else Report(p.Reached ? "Position changed after return" : "Return did not hold",
                            $"回档后位置未保持（距存档点 {meters:F1} 米）；{(p.Reached ? "曾到达附近后离开" : "未确认到达存档点")}。");
                    break;
            }
        }
        catch (Exception ex)
        {
            Report("Checkpoint return not verified", "未确认回档：" + ex.GetBaseException().Message);
        }
    }

    private void Report(string toast, string log)
    {
        _toast = toast;
        _toastUntil = Clock.ElapsedMilliseconds + 3500;
        LoggerInstance.Msg(log);
    }

    private static float DistanceSquared(Vector3 a, Vector3 b)
    {
        float x = a.x - b.x, y = a.y - b.y, z = a.z - b.z;
        return x * x + y * y + z * z;
    }

    private static Avatar? FindLocalAvatar()
    {
        _clientType ??= FindType("Il2CppMirror.NetworkClient", "Mirror.NetworkClient");
        // Only the game's normal local-player reference is used; never scan or select peers.
        var client = _clientType;
        object? identity = client?.GetProperty("localPlayer", PublicStatic)?.GetValue(null)
            ?? client?.GetField("localPlayer", PublicStatic)?.GetValue(null);
        if (identity is not Component own || own == null) return null;
        if (identity.GetType().GetProperty("isLocalPlayer", PublicInstance)?.GetValue(identity) is not true)
            return null;
        return FindAvatar(own);
    }

    private static Avatar? FindAvatar(Component own)
    {
        var root = own.transform;
        if (root == null || !own.gameObject.activeInHierarchy) return null;
        _primaryMoverType ??= FindType("Il2Cpp.CharacterController2", "CharacterController2");
        _secondaryMoverType ??= FindType("Il2Cpp.CharacterControllers", "CharacterControllers");
        _findChild ??= Array.Find(typeof(Component).GetMethods(PublicInstance),
            m => m.IsGenericMethodDefinition && m.Name == "GetComponentInChildren" && m.GetParameters().Length == 0);
        // Use the locomotion script's explicit reference rather than the first collider on a child.
        foreach (Type? type in new[] { _primaryMoverType, _secondaryMoverType })
        {
            if (type == null || _findChild?.MakeGenericMethod(type).Invoke(own, null) is not Behaviour mover ||
                mover == null || !mover.isActiveAndEnabled) continue;
            var main = type.GetProperty("controller", PublicInstance)?.GetValue(mover) as CharacterController;
            if (main != null && main.enabled && IsWithin(root, main.transform))
                return new Avatar(own, main.transform, main.GetComponent<Rigidbody>(), main, type.Name + ".controller");
            var moverBody = type.GetProperty("rb", PublicInstance)?.GetValue(mover) as Rigidbody;
            if (moverBody != null && IsWithin(root, moverBody.transform))
                return new Avatar(own, moverBody.transform, moverBody, null, type.Name + ".rb");
        }
        var controller = own.GetComponentInChildren<CharacterController>();
        if (controller != null && controller.enabled)
            return new Avatar(own, controller.transform, controller.GetComponent<Rigidbody>(), controller, "CharacterController");
        var body = own.GetComponentInChildren<Rigidbody>();
        return body != null ? new Avatar(own, body.transform, body, null, "Rigidbody") : new Avatar(own, root, null, null, "local root");
    }

    private static object? ReadMember(object instance, string name)
    {
        var type = instance.GetType();
        return type.GetProperty(name, PublicInstance)?.GetValue(instance)
            ?? type.GetField(name, PublicInstance)?.GetValue(instance);
    }

    private static bool IsWithin(Transform root, Transform t) => t != null && (t == root || t.IsChildOf(root));

    private static Type? FindType(params string[] names)
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            foreach (string name in names)
                if (assembly.GetType(name, throwOnError: false) is { } resolved) return resolved;
        }
        return null;
    }
}
