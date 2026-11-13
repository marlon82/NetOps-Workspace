using NetOps.Workspace.Services;
using Xunit;

namespace NetOps.Workspace.Tests;

public sealed class SoftwareReleaseCleanupPolicyTests
{
    [Theory]
    [InlineData("5420", 2)]
    [InlineData("5520", 6)]
    public void MaximumReleases_IsFamilyAware(string family, int expected)
        => Assert.Equal(expected, SoftwareReleaseCleanupPolicy.MaximumReleases(family));

    [Fact]
    public void Parse_ExtractsUniqueReleaseRoles()
    {
        const string output = "8.10.2.1 (Primary Release) (Next Boot Release)\n8.9.3.0 (Backup Release)\n8.10.2.1 (Primary Release)\n";

        var releases = SoftwareReleaseCleanupPolicy.Parse(output);

        Assert.Collection(releases,
            release => { Assert.Equal("8.10.2.1", release.Name); Assert.True(release.IsPrimary); Assert.True(release.IsNextBoot); },
            release => { Assert.Equal("8.9.3.0", release.Name); Assert.True(release.IsBackup); });
    }
}
