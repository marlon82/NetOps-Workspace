using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ACLISessionManager.Wpf.Services;

public sealed record InstalledSoftwareRelease(string Name, bool IsPrimary, bool IsBackup, bool IsNextBoot);

public static class SoftwareReleaseCleanupPolicy
{
    public static int MaximumReleases(string family) => family is "4220" or "5320" or "5420" ? 2 : 6;

    public static IReadOnlyList<InstalledSoftwareRelease> Parse(string output)
    {
        var releases = new List<InstalledSoftwareRelease>();
        foreach (Match match in Regex.Matches(output ?? string.Empty,
                     @"(?m)^\s*(?<name>[A-Za-z0-9][A-Za-z0-9._-]*)\s+(?<roles>(?:\([^\r\n()]+\)\s*)+)$"))
        {
            var roles = match.Groups["roles"].Value;
            if (!roles.Contains("Release", StringComparison.OrdinalIgnoreCase)) continue;
            var name = match.Groups["name"].Value;
            if (releases.Any(release => string.Equals(release.Name, name, StringComparison.OrdinalIgnoreCase))) continue;
            releases.Add(new InstalledSoftwareRelease(
                name,
                roles.Contains("Primary Release", StringComparison.OrdinalIgnoreCase),
                roles.Contains("Backup Release", StringComparison.OrdinalIgnoreCase),
                roles.Contains("Next Boot Release", StringComparison.OrdinalIgnoreCase)));
        }
        return releases;
    }
}
