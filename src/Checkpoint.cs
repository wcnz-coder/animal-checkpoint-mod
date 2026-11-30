using System;

namespace ClimberAnimalMod;

internal readonly record struct Point(float X, float Y, float Z)
{
    internal bool IsFinite => float.IsFinite(X) && float.IsFinite(Y) && float.IsFinite(Z);
}

internal readonly record struct Run(int Scene, int Avatar);
internal enum Placement { Saved, CoolingDown, InvalidPosition }
internal enum ReturnResult { Reached, NearbyAfterArrival, DidNotHold }

internal sealed class Checkpoint
{
    internal const long CooldownMs = 5 * 60 * 1000;
    internal static float HudTop(int screenHeight) => Math.Max(16f, screenHeight - 60f);
    internal static ReturnResult AssessReturn(float squaredDistance, bool reachedEarly) =>
        squaredDistance <= 2.25f ? ReturnResult.Reached
        : reachedEarly && squaredDistance <= 6.25f ? ReturnResult.NearbyAfterArrival
        : ReturnResult.DidNotHold;
    private int? _scene;
    private long _nextPlacement;
    private (Run Run, Point Point)? _slot;

    internal bool ObserveScene(int scene)
    {
        if (_scene == scene) return false;
        _scene = scene;
        _nextPlacement = 0;
        _slot = null;
        return true;
    }

    internal Placement Place(Run run, Point point, long runtimeMs, out long remainingMs)
    {
        ObserveScene(run.Scene);
        remainingMs = Math.Max(0, _nextPlacement - runtimeMs);
        if (remainingMs > 0) return Placement.CoolingDown;
        if (!point.IsFinite) return Placement.InvalidPosition;

        _nextPlacement = checked(runtimeMs + CooldownMs);
        _slot = (run, point);
        return Placement.Saved;
    }

    internal bool TryRestore(Run run, out Point point)
    {
        if (_slot is { } slot && slot.Run == run)
        {
            point = slot.Point;
            return true;
        }
        point = default;
        return false;
    }

    internal void ClearPoint() => _slot = null;
}
