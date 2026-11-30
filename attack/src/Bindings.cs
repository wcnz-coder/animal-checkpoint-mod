using System;
using System.IO;
using System.Linq;
using System.Reflection;

namespace ClimberAttack;

internal sealed class Bindings
{
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic |
        BindingFlags.Instance | BindingFlags.Static | BindingFlags.FlattenHierarchy;

    internal sealed class Slot
    {
        private readonly PropertyInfo? _property;
        private readonly FieldInfo? _field;

        internal Slot(Type type, string name, Type? expected = null, bool writable = false)
        {
            _property = type.GetProperty(name, Any);
            _field = _property is null ? type.GetField(name, Any) : null;
            Type? actual = _property?.PropertyType ?? _field?.FieldType;
            if (actual is null || (expected is not null && actual != expected) ||
                (writable && !(_property?.CanWrite ?? (_field is { IsInitOnly: false }))))
                throw new MissingMemberException(type.FullName, name);
        }

        internal object? Read(object? obj = null) => _property is null ? _field!.GetValue(obj) : _property.GetValue(obj);
        internal T Get<T>(object? obj = null) => (T)Read(obj)!;

        internal void Write(object obj, object value)
        {
            if (_property is not null) _property.SetValue(obj, value);
            else _field!.SetValue(obj, value);
        }
    }

    private static Type Find(string assembly, params string[] names)
    {
        foreach (string name in new[] { assembly, "Il2Cpp" + assembly })
        {
            Assembly? loaded = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == name);
            if (loaded is null)
            {
                try { loaded = Assembly.Load(name); }
                catch (FileNotFoundException) { continue; }
            }
            foreach (string type in names)
                if (loaded.GetType(type) is Type match) return match;
        }
        throw new TypeLoadException($"{assembly}: {string.Join(" / ", names)}");
    }

    private static MethodInfo Method(Type t, string name, params Type[] parameters) =>
        t.GetMethod(name, Any, null, parameters, null) ?? throw new MissingMethodException(t.FullName, name);

    private static MethodInfo Hook(Type t, string name, int parameters) =>
        t.GetMethods(Any).Single(m => m.DeclaringType == t && m.Name == name &&
            m.ReturnType == typeof(void) && m.GetParameters().Length == parameters);

    internal readonly MethodInfo PlayerUpdate, Attack, Create, Created, Entered, Join, Invite;
    internal readonly Slot Elapsed, Radius, LocalPlayer, Paused, LobbyInstance, LobbyId, HostActive, ClientActive, Delta;
    private readonly Slot _friendsOnly, _toggleOn;
    private readonly ConstructorInfo _rectCtor;
    private readonly MethodInfo _guiBox;

    internal Bindings()
    {
        var controller = Find("Assembly-CSharp", "Il2CppStarterAssets.ThirdPersonController", "StarterAssets.ThirdPersonController");
        var lobby = Find("Assembly-CSharp", "Il2Cpp.SteamLobby", "SteamLobby");
        var menu = Find("Assembly-CSharp", "Il2Cpp.MainMenuManager", "MainMenuManager");
        var toggle = Find("UnityEngine.UI", "UnityEngine.UI.Toggle", "Il2CppUnityEngine.UI.Toggle");
        var server = Find("Mirror", "Il2CppMirror.NetworkServer", "Mirror.NetworkServer");
        var client = Find("Mirror", "Il2CppMirror.NetworkClient", "Mirror.NetworkClient");
        var box = Find("UnityEngine.IMGUIModule", "UnityEngine.GUI");
        var time = Find("UnityEngine.CoreModule", "UnityEngine.Time");
        var rect = Find("UnityEngine.CoreModule", "UnityEngine.Rect");

        PlayerUpdate = Hook(controller, "Update", 0);
        Attack = Hook(controller, "UserCode_RPCAttack", 0);
        Create = Hook(menu, "CreateNewLobby", 0);
        Created = Hook(lobby, "OnLobbyCreated", 1);
        Entered = Hook(lobby, "OnLobbyEntered", 1);
        Join = Hook(lobby, "JoinLobby", 1);
        Invite = Hook(lobby, "OnGameLobbyJoinRequested", 1);
        Elapsed = new Slot(controller, "attackDelay", typeof(float), true);
        Radius = new Slot(controller, "attackRadius", typeof(float), true);
        LocalPlayer = new Slot(controller, "isLocalPlayer", typeof(bool));
        Paused = new Slot(controller, "gamePaused", typeof(bool));
        LobbyInstance = new Slot(lobby, "instance");
        LobbyId = new Slot(lobby, "current_lobbyID", typeof(ulong));
        HostActive = new Slot(server, "active", typeof(bool));
        ClientActive = new Slot(client, "active", typeof(bool));
        Delta = new Slot(time, "deltaTime", typeof(float));
        _friendsOnly = new Slot(menu, "friendsOnlyToggle", toggle);
        _toggleOn = new Slot(toggle, "isOn", typeof(bool));

        _rectCtor = rect.GetConstructor(new[] { typeof(float), typeof(float), typeof(float), typeof(float) })
            ?? throw new MissingMethodException("Rect(float,float,float,float)");
        _guiBox = Method(box, "Box", rect, typeof(string));
    }

    internal ulong ActiveLobbyId(object? lobby = null) => (lobby ?? LobbyInstance.Read()) is object found ? LobbyId.Get<ulong>(found) : 0;
    internal bool FriendsOnly(object menu) => _friendsOnly.Read(menu) is object toggle && _toggleOn.Get<bool>(toggle);
    internal void DrawHud(string message) => _guiBox.Invoke(null, new[] { _rectCtor.Invoke(new object[] { 16f, 16f, 225f, 34f }), message });
}
