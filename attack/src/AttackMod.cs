using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using HarmonyLib;
using MelonLoader;

[assembly: MelonInfo(typeof(ClimberAttack.AttackMod), "Climber Attack", "0.1.1", "wcnz-coder")]

namespace ClimberAttack;

public sealed class AttackMod : MelonMod
{
    private const string EnableArg = "--climber-attack-private";
    private const string DebugArg = "--climber-attack-debug";
    private const string Key = "climber_attack_protocol";
    internal const string GameHash = "F6061649573126A0775A8F9496BC75FE1596349D23E79382D84B3019E713F15F";
    internal const string MetadataHash = "69845FF9B37ED4F087C96CDE664B1FA965D230D368D53C6EB75F383EEA96DA37";

    private static AttackMod? _running;
    private Bindings _b = null!;
    private SteamApi _steam = null!;
    private readonly List<MethodBase> _installed = new();
    private bool _debug, _created, _reportedError;
    private long _createUntil, _nextAnnounce, _nextHud;
    private ulong _entered, _ownedPrivate, _announceLobby;
    private string? _hud;
    private object? _local;

    public override void OnInitializeMelon()
    {
        var args = Environment.GetCommandLineArgs();
        if (!args.Contains(EnableArg, StringComparer.Ordinal))
        {
            LoggerInstance.Msg($"Inactive. Add {EnableArg} to enable private practice lobbies.");
            return;
        }
        _debug = args.Contains(DebugArg, StringComparer.Ordinal);
        try
        {
            var game = Path.GetDirectoryName(Environment.ProcessPath) ?? "";
            if (!MatchesFile(Path.Combine(game, "GameAssembly.dll"), GameHash) ||
                !MatchesFile(Path.Combine(game, "Climber Animals Together_Data", "il2cpp_data", "Metadata", "global-metadata.dat"), MetadataHash))
            {
                LoggerInstance.Warning("Unrecognized Windows game build; no hooks installed.");
                return;
            }
            _b = new Bindings();
            _steam = new SteamApi(Path.Combine(game, "Climber Animals Together_Data", "Plugins", "x86_64", "steam_api64.dll"));
            _running = this;
            Install(_b.PlayerUpdate, nameof(BeforeUpdate), finalizer: nameof(AfterUpdate));
            Install(_b.Attack, nameof(BeforeHit), finalizer: nameof(AfterHit));
            Install(_b.Create, nameof(BeginCreation));
            Install(_b.Created, postfix: nameof(Created));
            Install(_b.Entered, postfix: nameof(Entered));
            Install(_b.Join, nameof(CancelCreation));
            Install(_b.Invite, nameof(CancelCreation));
            LoggerInstance.Msg("7 hooks installed (Steam Build 25938989). Waiting for an opted-in private lobby.");
        }
        catch (Exception ex)
        {
            _running = null;
            foreach (var target in _installed)
            {
                try { HarmonyInstance.Unpatch(target, HarmonyPatchType.All, HarmonyInstance.Id); }
                catch (Exception cleanup) { DebugLog($"Patch cleanup: {cleanup.GetBaseException().Message}"); }
            }
            LoggerInstance.Error($"Initialization failed; gameplay hooks inactive: {ex}");
        }
    }

    private static bool MatchesFile(string path, string expected)
    {
        using var file = File.OpenRead(path);
        using var sha = SHA256.Create();
        return string.Equals(Convert.ToHexString(sha.ComputeHash(file)), expected, StringComparison.Ordinal);
    }

    private void Install(MethodInfo target, string? prefix = null, string? postfix = null, string? finalizer = null)
    {
        static HarmonyMethod? Hook(string? name) => name is null ? null : new HarmonyMethod(
            typeof(AttackMod).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)!);
        _installed.Add(target);
        HarmonyInstance.Patch(target, prefix: Hook(prefix), postfix: Hook(postfix), finalizer: Hook(finalizer));
    }

    private void DebugLog(string message)
    {
        if (_debug) LoggerInstance.Msg(message);
    }

    private void Report(Exception ex)
    {
        if (_reportedError) return;
        _reportedError = true;
        LoggerInstance.Warning($"Private lobby or gameplay state unavailable: {ex.GetBaseException().Message}");
    }

    private static void BeginCreation(object __instance)
    {
        if (_running is not AttackMod mod) return;
        CancelCreation();
        try
        {
            if (mod._b.FriendsOnly(__instance)) mod._createUntil = Environment.TickCount64 + 35_000;
        }
        catch (Exception ex) { mod.Report(ex); }
    }

    private static void CancelCreation()
    {
        if (_running is not AttackMod mod) return;
        mod._createUntil = 0;
        mod._entered = 0;
        mod._created = false;
    }

    private static void Created()
    {
        if (_running is not AttackMod mod || Environment.TickCount64 >= mod._createUntil) return;
        try { mod._created = mod._b.HostActive.Get<bool>(); mod.MarkPrivate(); }
        catch (Exception ex) { mod.Report(ex); }
    }

    private static void Entered(object __instance)
    {
        if (_running is not AttackMod mod || Environment.TickCount64 >= mod._createUntil) return;
        try { mod._entered = mod._b.ActiveLobbyId(__instance); mod.MarkPrivate(); }
        catch (Exception ex) { mod.Report(ex); }
    }

    private void MarkPrivate()
    {
        if (!_created || _entered == 0 || !_b.HostActive.Get<bool>()) return;
        var id = _entered;
        CancelCreation();
        var self = _steam.Self();
        if (self == 0 || _steam.Owner(id) != self || !_steam.MakePrivate(id) || !_steam.SetData(id, Key, AttackRules.RoomMarker(self)))
        {
            LoggerInstance.Warning("Could not confirm a private Steam lobby; no attack changes in this room.");
            return;
        }
        _ownedPrivate = id;
        _nextAnnounce = 0;
        LoggerInstance.Msg("Private mod lobby ready for Steam invitations.");
    }

    private enum Gate { None, Waiting, Ready }

    private Gate LobbyGate()
    {
        if (!_b.ClientActive.Get<bool>()) return Gate.None;
        ulong id = _b.ActiveLobbyId();
        if (id == 0) return Gate.None;
        var marker = _steam.GetData(id, Key);
        if (string.IsNullOrEmpty(marker)) return Gate.None;
        ulong user = _steam.Self();
        ulong owner = _steam.Owner(id);
        if (user == 0 || owner == 0 || marker != AttackRules.RoomMarker(owner)) return Gate.None;
        if (_b.HostActive.Get<bool>() ? (_ownedPrivate != id || owner != user) : owner == user) return Gate.None;

        var now = Environment.TickCount64;
        if (_announceLobby != id || now >= _nextAnnounce)
        {
            _announceLobby = id;
            _nextAnnounce = now + 1000;
            if (!AttackRules.Matches(_steam.MemberData(id, user, Key)))
                _steam.SetMemberData(id, Key, AttackRules.Protocol);
        }
        return AttackRules.AllPeersReady(_steam.Count(id), user, owner, i =>
        {
            ulong member = _steam.Member(id, i);
            return (member, member == 0 ? null : _steam.MemberData(id, member, Key));
        }, () => _steam.Count(id)) ? Gate.Ready : Gate.Waiting;
    }

    private readonly record struct Frame(AttackMod? Mod, float Original, float Delta);
    private readonly record struct Hit(AttackMod? Mod, float Original);

    private static void BeforeUpdate(object __instance, out Frame __state)
    {
        __state = default;
        if (_running is not AttackMod mod) return;
        try
        {
            if (!mod._b.LocalPlayer.Get<bool>(__instance)) return;
            mod._local = __instance;
            float elapsed = mod._b.Elapsed.Get<float>(__instance);
            if (!AttackRules.ShouldArm(elapsed) || mod.LobbyGate() != Gate.Ready) return;
            __state = new Frame(mod, elapsed, mod._b.Delta.Get<float>());
            mod._b.Elapsed.Write(__instance, AttackRules.OriginalSeconds);
        }
        catch (Exception ex) { mod.Report(ex); }
    }

    private static Exception? AfterUpdate(object __instance, Frame __state, Exception? __exception)
    {
        if (__state.Mod is AttackMod mod)
        {
            try
            {
                float observed = mod._b.Elapsed.Get<float>(__instance);
                float restored = AttackRules.AfterFrame(__state.Original, observed, __state.Delta, __exception is not null);
                if (restored != observed) mod._b.Elapsed.Write(__instance, restored);
                if (__exception is null && observed < AttackRules.OriginalSeconds)
                    mod.DebugLog(FormattableString.Invariant($"Attack accepted early: {__state.Original:F3}s elapsed (vanilla 2.000s)."));
            }
            catch (Exception ex) { mod.Report(ex); }
        }
        return __exception;
    }

    private static void BeforeHit(object __instance, out Hit __state)
    {
        __state = default;
        if (_running is not AttackMod mod) return;
        try
        {
            if (mod.LobbyGate() != Gate.Ready) return;
            float original = mod._b.Radius.Get<float>(__instance);
            if (!float.IsFinite(original) || original <= 0f) return;
            __state = new Hit(mod, original);
            float scaled = AttackRules.Radius(original);
            mod._b.Radius.Write(__instance, scaled);
            mod.DebugLog(FormattableString.Invariant($"Attack radius {original:F3} -> {scaled:F3}."));
        }
        catch (Exception ex) { mod.Report(ex); }
    }

    private static Exception? AfterHit(object __instance, Hit __state, Exception? __exception)
    {
        if (__state.Mod is AttackMod mod)
        {
            try { mod._b.Radius.Write(__instance, __state.Original); }
            catch (Exception ex) { mod.Report(ex); }
        }
        return __exception;
    }

    public override void OnSceneWasLoaded(int buildIndex, string sceneName)
    {
        _local = null;
        _hud = null;
    }

    public override void OnUpdate()
    {
        if (_running != this || Environment.TickCount64 < _nextHud) return;
        _nextHud = Environment.TickCount64 + 50;
        _hud = null;
        try
        {
            var gate = LobbyGate();
            if (_local is not object player || gate == Gate.None || !_b.LocalPlayer.Get<bool>(player) || _b.Paused.Get<bool>(player)) return;
            if (gate == Gate.Waiting) _hud = "Attack mod: waiting for peers";
            else
            {
                var remaining = AttackRules.Remaining(_b.Elapsed.Get<float>(player));
                _hud = remaining <= 0f ? "Attack: READY" : "Attack: " + (Math.Ceiling(remaining * 10d) / 10d).ToString("0.0", CultureInfo.InvariantCulture) + " s";
            }
        }
        catch (Exception ex) { Report(ex); }
    }

    public override void OnGUI()
    {
        if (_running != this || _hud is null) return;
        try { _b.DrawHud(_hud); }
        catch (Exception ex) { Report(ex); }
    }
}
