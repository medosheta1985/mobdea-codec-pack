using System.Globalization;
using System.Text.RegularExpressions;

namespace Mobdea.Core.Infrastructure;

/// <summary>Tolerant semantic version used for codec release comparison.</summary>
public readonly partial struct SemVersion : IComparable<SemVersion>
{
    private static readonly Regex Pattern = VersionPattern();

    public SemVersion(int major, int minor, int patch, int revision, string? prerelease)
    {
        Major = major;
        Minor = minor;
        Patch = patch;
        Revision = revision;
        Prerelease = prerelease;
    }

    public int Major { get; }
    public int Minor { get; }
    public int Patch { get; }
    public int Revision { get; }
    public string? Prerelease { get; }

    public bool IsPrerelease => !string.IsNullOrWhiteSpace(Prerelease);

    public static bool TryParse(string? text, out SemVersion version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var match = Pattern.Match(text.Trim());
        if (!match.Success) return false;

        version = new SemVersion(
            ParsePart(match.Groups["major"].Value),
            ParsePart(match.Groups["minor"].Value),
            ParsePart(match.Groups["patch"].Value),
            ParsePart(match.Groups["rev"].Value),
            match.Groups["pre"].Success ? match.Groups["pre"].Value.Trim('-', '.') : null);
        return true;
    }

    public static bool IsNewer(string? candidate, string? current)
    {
        if (!TryParse(candidate, out var c))
        {
            return false;
        }

        if (!TryParse(current, out var i))
        {
            return true;
        }

        return c.CompareTo(i) > 0;
    }

    public int CompareTo(SemVersion other)
    {
        var result = Major.CompareTo(other.Major);
        if (result != 0) return result;
        result = Minor.CompareTo(other.Minor);
        if (result != 0) return result;
        result = Patch.CompareTo(other.Patch);
        if (result != 0) return result;
        result = Revision.CompareTo(other.Revision);
        if (result != 0) return result;

        // A stable release sorts above any prerelease of the same version.
        if (IsPrerelease && !other.IsPrerelease) return -1;
        if (!IsPrerelease && other.IsPrerelease) return 1;
        return string.Compare(Prerelease, other.Prerelease, StringComparison.OrdinalIgnoreCase);
    }

    public override string ToString()
    {
        var value = Major + "." + Minor;
        if (Patch > 0 || Revision > 0) value += "." + Patch;
        if (Revision > 0) value += "." + Revision;
        if (IsPrerelease) value += "-" + Prerelease;
        return value;
    }

    private static int ParsePart(string value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result) ? result : 0;

    [GeneratedRegex(@"^\D*(?<major>\d+)(?:\.(?<minor>\d+))?(?:\.(?<patch>\d+))?(?:\.(?<rev>\d+))?(?<pre>[-.][0-9A-Za-z.-]+)?",
        RegexOptions.CultureInvariant)]
    private static partial Regex VersionPattern();
}
