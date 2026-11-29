using System;
using System.IO;
using ClimberAnimalMod;

static void Check(bool condition, string description)
{
    if (!condition) throw new Exception(description);
    Console.WriteLine("PASS " + description);
}

var folder = Path.Combine(Path.GetTempPath(), "animal-checkpoint-test-" + Guid.NewGuid().ToString("N"));
try
{
    string alicePath = Path.Combine(folder, "alice.cooldown");
    var alice = new Checkpoint(alicePath);
    var bob = new Checkpoint(Path.Combine(folder, "bob.cooldown"));
    var aRun = new Run(101, 11);
    var bRun = new Run(101, 22);
    var nextRun = new Run(111, 11);
    var first = new Point(1, 2, 3);
    var second = new Point(4, 5, 6);
    const long start = 1_000_000;

    Check(!alice.TryRestore(aRun, out _), "no initial checkpoint");
    Check(alice.Place(aRun, new Point(float.NaN, 0, 0), start, 0, out _) == Placement.InvalidPosition,
        "invalid placement does not start cooldown");
    Check(alice.Place(aRun, first, start, 0, out _) == Placement.Saved, "first placement");
    Check(alice.Place(aRun, second, start + 1_000, 1_000, out long left) == Placement.CoolingDown && left == 299_000,
        "second placement blocked at 1 second");
    Check(alice.TryRestore(aRun, out var p) && p == first, "blocked placement leaves the original point");
    Check(!alice.TryRestore(nextRun, out _) && !alice.TryRestore(bRun, out _), "another scene/avatar cannot restore");
    Check(bob.Place(bRun, second, start + 1_000, 1_000, out _) == Placement.Saved &&
        bob.TryRestore(bRun, out var b) && b == second && alice.TryRestore(aRun, out var a) && a == first,
        "independent player slots and cooldowns");
    Check(alice.Place(aRun, second, start + 299_999, 299_999, out left) == Placement.CoolingDown && left == 1,
        "blocked through 299.999 seconds");
    Check(alice.Place(aRun, second, start + 600_000, 299_999, out left) == Placement.CoolingDown && left == 1,
        "advancing the wall clock cannot shorten an in-process cooldown");
    Check(alice.Place(aRun, second, start + 300_000, 300_000, out _) == Placement.Saved &&
        alice.TryRestore(aRun, out p) && p == second, "300 seconds: replaces the only slot");
    Check(alice.TryRestore(aRun, out p) && p == second, "restore does not start a cooldown or consume the slot");
    var restarted = new Checkpoint(alicePath);
    Check(!restarted.TryRestore(aRun, out _) &&
        restarted.Place(aRun, first, start + 301_000, 0, out left) == Placement.CoolingDown && left == 299_000,
        "restart retains cooldown but not position");
    Check(restarted.Place(aRun, first, start + 600_000, 299_000, out _) == Placement.Saved,
        "restart permits placement after persisted deadline");
    restarted.Clear();
    Check(!restarted.TryRestore(aRun, out _) &&
        restarted.Place(nextRun, second, start + 601_000, 300_000, out _) == Placement.CoolingDown,
        "clearing a run keeps the placement cooldown");
    string blockedDir = Path.Combine(folder, "blocked");
    File.WriteAllText(blockedDir, "not a directory");
    var unwriteable = new Checkpoint(Path.Combine(blockedDir, "clock"));
    bool threw = false;
    try { unwriteable.Place(aRun, first, start, 0, out _); }
    catch (IOException) { threw = true; }
    Check(threw && !unwriteable.TryRestore(aRun, out _), "failed persistence cannot publish a checkpoint");
}
finally
{
    foreach (var file in Directory.GetFiles(folder)) File.Delete(file);
    Directory.Delete(folder);
}
