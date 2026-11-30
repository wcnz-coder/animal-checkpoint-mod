using System;
using ClimberAnimalMod;

static void Check(bool condition, string description)
{
    if (!condition) throw new Exception(description);
    Console.WriteLine("PASS " + description);
}

var alice = new Checkpoint();
var bob = new Checkpoint();
var a = new Run(101, 11);
var b = new Run(101, 22);
var respawn = new Run(101, 33);
var next = new Run(102, 11);
var first = new Point(1, 2, 3);
var second = new Point(4, 5, 6);
const long start = 1_000_000;
Check(!alice.TryRestore(a, out _), "no initial checkpoint");
Check(alice.Place(a, new Point(float.NaN, 0, 0), start, out _) == Placement.InvalidPosition,
    "invalid placement does not start cooldown");
Check(alice.Place(a, first, start, out _) == Placement.Saved, "first placement is immediately available");
Check(alice.Place(a, second, start + 1000, out long left) == Placement.CoolingDown && left == 299_000,
    "further placements in the same round wait 300 seconds");
Check(alice.TryRestore(a, out var p) && p == first, "blocked placement leaves the first point");
Check(!alice.TryRestore(b, out _) && !alice.TryRestore(next, out _), "cannot restore another avatar or map");
Check(bob.Place(b, second, start + 1000, out _) == Placement.Saved && bob.TryRestore(b, out var q) && q == second,
    "other player has a separate slot and cooldown");
Check(alice.Place(a, second, start + 299_999, out left) == Placement.CoolingDown && left == 1,
    "blocked through 299.999 seconds");
Check(alice.Place(a, second, start + 300_000, out _) == Placement.Saved &&
    alice.TryRestore(a, out p) && p == second, "300 seconds: replaces the only slot");
Check(alice.TryRestore(a, out p) && p == second, "restore does not consume the slot");
alice.ClearPoint();
Check(!alice.TryRestore(respawn, out _) &&
    alice.Place(respawn, first, start + 301_000, out left) == Placement.CoolingDown && left == 299_000,
    "avatar replacement in the same scene does not reset cooldown");
Check(!alice.ObserveScene(a.Scene), "same active scene does not reset cooldown");
Check(alice.ObserveScene(next.Scene) && !alice.TryRestore(next, out _) &&
    alice.Place(next, first, start + 301_000, out _) == Placement.Saved,
    "new round has no old position and first placement is immediately available");
Check(Checkpoint.HudTop(720) == 660 && Checkpoint.HudTop(1080) == 1020,
    "checkpoint HUD stays at the bottom at both window sizes");
Check(Checkpoint.AssessReturn(1.6f * 1.6f, true) == ReturnResult.NearbyAfterArrival,
    "1.6 m of observed drift after reaching the point reports nearby");
Check(Checkpoint.AssessReturn(1.6f * 1.6f, false) == ReturnResult.DidNotHold,
    "a small final gap without an observed arrival is not reported as arrived");
Check(Checkpoint.AssessReturn(18.6f * 18.6f, true) == ReturnResult.DidNotHold,
    "18.6 m of displacement is still reported as a failed return");
