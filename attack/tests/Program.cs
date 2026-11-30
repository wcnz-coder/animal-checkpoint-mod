using System;
using System.IO;
using System.Runtime.Loader;
using ClimberAttack;

internal static class Checks
{
    private static void Check(string name, bool value)
    {
        if (!value) throw new InvalidOperationException("FAIL: " + name);
        Console.WriteLine("PASS: " + name);
    }

    public static int Main(string[] args)
    {
        const string good = AttackRules.Protocol;
        Check("vanilla cooldown is 2.0 seconds", AttackRules.OriginalSeconds == 2f);
        Check("1.0-second threshold; no early attack below it", !AttackRules.ShouldArm(0.999f) && AttackRules.ShouldArm(1f));
        Check("cooldown display starts at 1.0 and reaches zero", AttackRules.Remaining(0) == 1f && AttackRules.Remaining(0.75f) == 0.25f && AttackRules.Remaining(1f) == 0f && AttackRules.Remaining(3) == 0f);
        Check("normal attack still ready at original threshold", !AttackRules.ShouldArm(2f));
        Check("input absent: restores elapsed and advances original clock", Math.Abs(AttackRules.AfterFrame(1f, 2f, 0.016f, false) - 1.016f) < 0.0001f);
        Check("accepted attack: retains vanilla reset", AttackRules.AfterFrame(1f, 0.016f, 0.016f, false) == 0.016f);
        Check("exception: restores elapsed unconditionally", AttackRules.AfterFrame(1f, 0f, 0.016f, true) == 1f);
        Check("range scales once per hit", Math.Abs(AttackRules.Radius(2.5f) - 3.0f) < 0.0001f);
        Check("single player can opt in", AttackRules.AllPeersReady(1, 10, 10, _ => (10, good), () => 1));
        Check("two opted-in participants can activate", AttackRules.AllPeersReady(2, 42, 10, i => (i == 0 ? 10UL : 42UL, good), () => 2));
        Check("missing, incompatible or invalid participant blocks activation",
            !AttackRules.AllPeersReady(2, 42, 10, i => i == 0 ? (10UL, good) : (42UL, null), () => 2) &&
            !AttackRules.AllPeersReady(2, 42, 10, i => i == 0 ? (10UL, good) : (42UL, "attack-1"), () => 2) &&
            !AttackRules.AllPeersReady(2, 42, 10, i => i == 0 ? (10UL, good) : (0UL, good), () => 2));
        Check("lobby growth during validation blocks activation",
            !AttackRules.AllPeersReady(2, 42, 10, i => (i == 0 ? 10UL : 42UL, good), () => 3));
        Check("current owner identity is required",
            AttackRules.RoomMarker(10) != AttackRules.RoomMarker(42) &&
            !AttackRules.AllPeersReady(1, 42, 10, i => (42, good), () => 1));
        Check("the previous release's room marker is not accepted", AttackRules.RoomMarker(10) != "attack-1:10");

        if (args.Length >= 1)
        {
            string dir = Path.GetFullPath(args[0]);
            AssemblyLoadContext.Default.Resolving += (ctx, name) =>
            {
                string path = Path.Combine(dir, name.Name + ".dll");
                return File.Exists(path) ? ctx.LoadFromAssemblyPath(path) : null;
            };
            var binding = new Bindings();
            Check("all seven hook signatures resolve against supplied assemblies",
                binding.PlayerUpdate.Name == "Update" && binding.Attack.Name == "UserCode_RPCAttack" &&
                binding.Create.Name == "CreateNewLobby" && binding.Created.Name == "OnLobbyCreated" &&
                binding.Entered.Name == "OnLobbyEntered" && binding.Join.Name == "JoinLobby" &&
                binding.Invite.Name == "OnGameLobbyJoinRequested");
        }
        if (args.Length >= 2)
        {
            _ = new SteamApi(Path.GetFullPath(args[1]));
            Check("all official Steam SDK exports resolve", true);
        }
        return 0;
    }
}
