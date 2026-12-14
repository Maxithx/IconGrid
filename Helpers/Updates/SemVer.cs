using System;
using System.Collections.Generic;

namespace IconGrid.Helpers.Updates;

/// <summary>
/// Minimal SemVer 2.0 implementation for update comparison.
///
/// The app version (e.g. <c>0.7.0-beta.7</c>) and the release tags (<c>v0.7.0-beta.7</c>) must be
/// compared with the prerelease rules, otherwise <c>beta.10</c> would sort before <c>beta.7</c>
/// (string comparison) and an update would never be offered.
/// </summary>
public readonly struct SemVer : IComparable<SemVer>, IEquatable<SemVer>
{
    public int Major { get; init; }
    public int Minor { get; init; }
    public int Patch { get; init; }
    public IReadOnlyList<string> PreRelease { get; init; }

    public bool IsPrerelease => PreRelease is { Count: > 0 };

    public static bool TryParse(string? text, out SemVer version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var value = text.Trim();
        if (value.StartsWith("v", StringComparison.OrdinalIgnoreCase))
        {
            value = value[1..];
        }

        // Build metadata (+abc) never affects ordering.
        var plus = value.IndexOf('+');
        if (plus >= 0)
        {
            value = value[..plus];
        }

        var dash = value.IndexOf('-');
        var core = dash >= 0 ? value[..dash] : value;
        var prerelease = dash >= 0 ? value[(dash + 1)..] : string.Empty;

        var parts = core.Split('.');
        if (parts.Length is < 1 or > 3 || !int.TryParse(parts[0], out var major))
        {
            return false;
        }

        var minor = 0;
        var patch = 0;
        if (parts.Length > 1 && !int.TryParse(parts[1], out minor))
        {
            return false;
        }

        if (parts.Length > 2 && !int.TryParse(parts[2], out patch))
        {
            return false;
        }

        version = new SemVer
        {
            Major = major,
            Minor = minor,
            Patch = patch,
            PreRelease = string.IsNullOrEmpty(prerelease)
                ? Array.Empty<string>()
                : prerelease.Split('.')
        };
        return true;
    }

    public int CompareTo(SemVer other)
    {
        var core = Major.CompareTo(other.Major);
        if (core != 0)
        {
            return core;
        }

        core = Minor.CompareTo(other.Minor);
        if (core != 0)
        {
            return core;
        }

        core = Patch.CompareTo(other.Patch);
        if (core != 0)
        {
            return core;
        }

        // A version without a prerelease has higher precedence than one with a prerelease.
        var self = PreRelease ?? Array.Empty<string>();
        var them = other.PreRelease ?? Array.Empty<string>();
        if (self.Count == 0 && them.Count == 0)
        {
            return 0;
        }

        if (self.Count == 0)
        {
            return 1;
        }

        if (them.Count == 0)
        {
            return -1;
        }

        var count = Math.Min(self.Count, them.Count);
        for (var index = 0; index < count; index++)
        {
            var left = self[index];
            var right = them[index];
            var leftIsNumber = int.TryParse(left, out var leftNumber);
            var rightIsNumber = int.TryParse(right, out var rightNumber);

            int comparison;
            if (leftIsNumber && rightIsNumber)
            {
                comparison = leftNumber.CompareTo(rightNumber);
            }
            else if (leftIsNumber)
            {
                comparison = -1;   // numeric identifiers sort before alphanumeric ones
            }
            else if (rightIsNumber)
            {
                comparison = 1;
            }
            else
            {
                comparison = string.Compare(left, right, StringComparison.OrdinalIgnoreCase);
            }

            if (comparison != 0)
            {
                return comparison;
            }
        }

        return self.Count.CompareTo(them.Count);
    }

    public bool Equals(SemVer other) => CompareTo(other) == 0;

    public override bool Equals(object? obj) => obj is SemVer other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Major, Minor, Patch, PreRelease?.Count ?? 0);

    public override string ToString()
    {
        var text = $"{Major}.{Minor}.{Patch}";
        return IsPrerelease ? text + "-" + string.Join('.', PreRelease) : text;
    }
}
