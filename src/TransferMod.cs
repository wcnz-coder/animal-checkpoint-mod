using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using MelonLoader;
using UnityEngine;
using UnityEngine.SceneManagement;

[assembly: MelonInfo(typeof(ClimberAnimalMod.TransferMod), "Animal Checkpoint Mod", "1.0.0", "crosakabc / wcnz-coder")]
[assembly: MelonGame("x", "Climber Animals Together")]

namespace ClimberAnimalMod;

public sealed class TransferMod : MelonMod
{
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private Checkpoint? _checkpoint;
    private string? _account;
    private Run? _activeRun;
    private static Type? _clientType;
    private static Type? _steamUserType;
    private const BindingFlags PublicStatic = BindingFlags.Public | BindingFlags.Static;
    private const BindingFlags PublicInstance = BindingFlags.Public | BindingFlags.Instance;

    public override void OnInitializeMelon() =>
        LoggerInstance.Msg("Ctrl+S 放置存档点；Ctrl+Z 回到自己的存档点。放置冷却 5 分钟。");

    public override void OnUpdate()
    {
        if (!Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl)) return;
        bool save = Input.GetKeyDown(KeyCode.S);
        bool restore = Input.GetKeyDown(KeyCode.Z);
        if (!save && !restore) return;

        try
        {
            var actor = FindLocalAvatar();
            if (actor == null)
            {
                LoggerInstance.Warning("未找到当前本地玩家。");
                return;
            }

            var run = new Run(SceneManager.GetActiveScene().handle, actor.GetInstanceID());
            string account = GetAccount();
            if (_account != account || _checkpoint == null)
            {
                // Only the cooldown is stored on disk, never a position or movement target.
                string folder = Path.Combine(Application.persistentDataPath, "AnimalCheckpointMod");
                _checkpoint = new Checkpoint(Path.Combine(folder, account + ".cooldown"));
                _account = account;
                _activeRun = null;
            }
            var checkpoint = _checkpoint;
            if (_activeRun != run) checkpoint.Clear();
            _activeRun = run;

            var body = actor.GetComponent<Rigidbody>();
            if (save)
            {
                Vector3 p = body != null ? body.position : actor.position;
                var outcome = checkpoint.Place(run, new Point(p.x, p.y, p.z),
                    DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), Clock.ElapsedMilliseconds,
                    out long remaining);
                if (outcome == Placement.Saved) LoggerInstance.Msg("已放置存档点，下次放置需等 5 分钟。");
                else if (outcome == Placement.CoolingDown)
                    LoggerInstance.Msg($"仍在冷却：{(remaining + 999) / 1000} 秒。原存档点不变。");
                else LoggerInstance.Warning("当前位置无效，未放置存档点。");
            }
            else if (checkpoint.TryRestore(run, out var p))
            {
                var destination = new Vector3(p.X, p.Y, p.Z);
                if (body != null)
                {
                    body.position = destination;
                    if (!body.isKinematic)
                    {
                        body.velocity = Vector3.zero;
                        body.angularVelocity = Vector3.zero;
                    }
                }
                else actor.position = destination;
                Physics.SyncTransforms();
                LoggerInstance.Msg("已回到自己的存档点。");
            }
            else LoggerInstance.Msg("当前关卡没有自己的存档点。");
        }
        catch (Exception ex)
        {
            LoggerInstance.Warning("存档操作未完成：" + ex.GetBaseException().Message);
        }
    }

    public override void OnSceneWasLoaded(int buildIndex, string sceneName)
    {
        _checkpoint?.Clear();
        _activeRun = null;
    }

    private static Transform? FindLocalAvatar()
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
        var controller = own.GetComponentInChildren<CharacterController>();
        if (controller != null) return controller.transform;
        var body = own.GetComponentInChildren<Rigidbody>();
        return body != null ? body.transform : root;
    }

    private static string GetAccount()
    {
        _steamUserType ??= FindType("Il2CppSteamworks.SteamUser", "Steamworks.SteamUser");
        try
        {
            object? steamId = _steamUserType?.GetMethod("GetSteamID", PublicStatic, null, Type.EmptyTypes, null)
                ?.Invoke(null, null);
            if (steamId != null)
            {
                var value = steamId.GetType().GetField("m_SteamID", PublicInstance)?.GetValue(steamId)
                    ?? steamId.GetType().GetProperty("m_SteamID", PublicInstance)?.GetValue(steamId);
                if (value is ulong id && id != 0) return id.ToString(CultureInfo.InvariantCulture);
            }
        }
        catch (TargetInvocationException) { /* Steam is not initialized in this run. */ }
        return "local";
    }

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
