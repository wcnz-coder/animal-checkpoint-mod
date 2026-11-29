using System;
using System.Globalization;
using System.IO;

namespace ClimberAnimalMod;

internal readonly record struct Point(float X, float Y, float Z)
{
    internal bool IsFinite => float.IsFinite(X) && float.IsFinite(Y) && float.IsFinite(Z);
}

internal readonly record struct Run(int Scene, int Avatar);
internal enum Placement { Saved, CoolingDown, InvalidPosition }

internal sealed class Checkpoint
{
    internal const long CooldownMs = 5 * 60 * 1000;
    private readonly string _clockPath;
    private long _wallDeadline;
    private long _runtimeDeadline;
    private (Run Run, Point Point)? _slot;

    internal Checkpoint(string clockPath)
    {
        _clockPath = clockPath;
        if (File.Exists(clockPath) && long.TryParse(File.ReadAllText(clockPath),
            NumberStyles.None, CultureInfo.InvariantCulture, out var priorDeadline))
            _wallDeadline = priorDeadline;
    }

    internal Placement Place(Run run, Point point, long utcMs, long runtimeMs, out long remainingMs)
    {
        remainingMs = Math.Max(0, Math.Max(_wallDeadline - utcMs, _runtimeDeadline - runtimeMs));
        if (remainingMs > 0) return Placement.CoolingDown;
        if (!point.IsFinite) return Placement.InvalidPosition;

        long deadline = checked(utcMs + CooldownMs);
        Directory.CreateDirectory(Path.GetDirectoryName(_clockPath)!);
        string temporary = _clockPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, deadline.ToString(CultureInfo.InvariantCulture));
            File.Move(temporary, _clockPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }

        _wallDeadline = deadline;
        _runtimeDeadline = checked(runtimeMs + CooldownMs);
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

    internal void Clear() => _slot = null;
}
