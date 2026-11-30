using System;
using System.Globalization;

namespace ClimberAttack;

internal static class AttackRules
{
    internal const float OriginalSeconds = 2f;
    internal const float Seconds = 1.0f;
    internal const float RadiusFactor = 1.20f;
    internal const string Protocol = "attack-2";

    internal static bool ShouldArm(float elapsed) => elapsed >= Seconds && elapsed < OriginalSeconds;
    internal static float Remaining(float elapsed) => Math.Clamp(Seconds - elapsed, 0f, Seconds);
    internal static float AfterFrame(float before, float observed, float delta, bool threw) =>
        threw ? before : observed < OriginalSeconds ? observed : Math.Min(OriginalSeconds, before + delta);
    internal static float Radius(float original) => original * RadiusFactor;
    internal static bool Matches(string? value) => string.Equals(value, Protocol, StringComparison.Ordinal);
    internal static string RoomMarker(ulong owner) => Protocol + ':' + owner.ToString(CultureInfo.InvariantCulture);

    internal static bool AllPeersReady(int count, ulong self, ulong owner,
        Func<int, (ulong Id, string? Version)> memberAt, Func<int> countAgain)
    {
        if (count <= 0 || count > 8 || self == 0 || owner == 0) return false;
        bool sawSelf = false, sawOwner = false;
        for (var i = 0; i < count; i++)
        {
            var member = memberAt(i);
            if (member.Id == 0 || !Matches(member.Version)) return false;
            sawSelf |= member.Id == self;
            sawOwner |= member.Id == owner;
        }
        return sawSelf && sawOwner && countAgain() == count;
    }
}
