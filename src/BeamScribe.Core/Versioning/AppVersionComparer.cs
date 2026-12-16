using System;
using System.Globalization;

namespace BeamScribe.Core.Versioning;

public static class AppVersionComparer
{
    public static string Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;

        string s = raw.Trim();
        if (s.StartsWith('v') || s.StartsWith('V'))
        {
            s = s[1..];
        }

        int plus = s.IndexOf('+');
        if (plus >= 0)
        {
            s = s[..plus];
        }

        return s.Trim();
    }

    public static bool IsNewerVersion(string? currentVersion, string? candidateVersion)
    {
        if (!TryParseSemVer(currentVersion, out var cur) ||
            !TryParseSemVer(candidateVersion, out var cand))
        {
            return false;
        }

        if (cand.Major != cur.Major) return cand.Major > cur.Major;
        if (cand.Minor != cur.Minor) return cand.Minor > cur.Minor;
        if (cand.Patch != cur.Patch) return cand.Patch > cur.Patch;

        if (cur.Prerelease == null && cand.Prerelease == null) return false;
        if (cur.Prerelease != null && cand.Prerelease == null) return true;
        if (cur.Prerelease == null && cand.Prerelease != null) return false;

        int shared = Math.Min(cur.Prerelease!.Length, cand.Prerelease!.Length);
        for (int i = 0; i < shared; i++)
        {
            string curPart = cur.Prerelease[i];
            string candPart = cand.Prerelease[i];
            bool curIsNum = int.TryParse(curPart, NumberStyles.None, CultureInfo.InvariantCulture, out int curNum);
            bool candIsNum = int.TryParse(candPart, NumberStyles.None, CultureInfo.InvariantCulture, out int candNum);

            if (curIsNum && candIsNum)
            {
                if (candNum != curNum) return candNum > curNum;
                continue;
            }

            if (curIsNum != candIsNum)
            {
                return !candIsNum;
            }

            int cmp = string.Compare(candPart, curPart, StringComparison.OrdinalIgnoreCase);
            if (cmp != 0) return cmp > 0;
        }

        return cand.Prerelease.Length > cur.Prerelease.Length;
    }

    private static bool TryParseSemVer(string? raw, out SemVer version)
    {
        version = default;
        string s = Normalize(raw);
        if (string.IsNullOrEmpty(s)) return false;

        string core = s;
        string[]? prerelease = null;
        int dash = s.IndexOf('-');
        if (dash >= 0)
        {
            core = s[..dash];
            string pre = s[(dash + 1)..];
            if (string.IsNullOrEmpty(pre)) return false;
            prerelease = pre.Split('.');
            foreach (string id in prerelease)
            {
                if (string.IsNullOrEmpty(id)) return false;
            }
        }

        var parts = core.Split('.');
        if (parts.Length is < 2 or > 3) return false;

        if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int major) ||
            !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int minor))
        {
            return false;
        }

        int patch = 0;
        if (parts.Length == 3 &&
            !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out patch))
        {
            return false;
        }

        version = new SemVer(major, minor, patch, prerelease);
        return true;
    }

    private readonly record struct SemVer(int Major, int Minor, int Patch, string[]? Prerelease);
}
