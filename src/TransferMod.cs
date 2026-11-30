using System;
using System.Diagnostics;
using System.Reflection;
using MelonLoader;
using UnityEngine;
using UnityEngine.SceneManagement;

[assembly: MelonInfo(typeof(ClimberAnimalMod.TransferMod), "Animal Checkpoint Mod", "1.1.1", "crosakabc / wcnz-coder")]
[assembly: MelonGame("x", "Climber Animals Together")]

namespace ClimberAnimalMod;

public sealed class TransferMod : MelonMod
{
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private readonly Checkpoint _checkpoint = new();
    private Run? _activeRun;
    private static Type? _clientType;
    private static MethodInfo? _findChild;
    private static Type? _primaryMoverType;
    private static Type? _secondaryMoverType;
    private Pending? _pending;
    private string _toast = "";
    private long _toastUntil;
    private const BindingFlags PublicStatic = BindingFlags.Public | BindingFlags.Static;
    private const BindingFlags PublicInstance = BindingFlags.Public | BindingFlags.Instance;
    private sealed record Avatar(int Owner, Transform Transform, Rigidbody? Body, CharacterController? Controller, string Kind)
    {
        internal Vector3 Position => Body != null ? Body.position : Transform.position;
    }
    private sealed record Pending(Avatar Avatar, Vector3 Destination, long Started, long NextSample, bool Reached);

    public override void OnInitializeMelon() =>
        LoggerInstance.Msg("Ctrl+S 放置存档点；Ctrl+Z 回档。每局首次立即可用，随后冷却 5 分钟。");

    public override void OnUpdate()
    {
        int scene = SceneManager.GetActiveScene().handle;
        if (_checkpoint.ObserveScene(scene))
        {
            _activeRun = null;
            _pending = null;
            _toastUntil = 0;
        }
        VerifyReturn();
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
                MoveAvatar(actor, destination);
                long now = Clock.ElapsedMilliseconds;
                _pending = new Pending(actor, destination, now, now + 60, false);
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
            else actor.Transform.position = destination;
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
                    Report("Returned to checkpoint", "已确认角色回到自己的存档点。");
                    break;
                case ReturnResult.NearbyAfterArrival:
                    Report("Returned nearby", $"已到过存档点，随后偏移了 {meters:F1} 米，仍在附近。");
                    break;
                default:
                    Report(p.Reached ? "Position changed after return" : "Return did not hold",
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
        var root = own.transform;
        if (root == null || !own.gameObject.activeInHierarchy) return null;
        int owner = own.GetInstanceID();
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
                return new Avatar(owner, main.transform, main.GetComponent<Rigidbody>(), main, type.Name + ".controller");
            var moverBody = type.GetProperty("rb", PublicInstance)?.GetValue(mover) as Rigidbody;
            if (moverBody != null && IsWithin(root, moverBody.transform))
                return new Avatar(owner, moverBody.transform, moverBody, null, type.Name + ".rb");
        }
        var controller = own.GetComponentInChildren<CharacterController>();
        if (controller != null && controller.enabled)
            return new Avatar(owner, controller.transform, controller.GetComponent<Rigidbody>(), controller, "CharacterController");
        var body = own.GetComponentInChildren<Rigidbody>();
        return body != null ? new Avatar(owner, body.transform, body, null, "Rigidbody") : new Avatar(owner, root, null, null, "local root");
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
