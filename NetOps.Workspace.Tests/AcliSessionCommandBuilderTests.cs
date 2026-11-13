using NetOps.Workspace.Services;
using System;
using Xunit;

namespace NetOps.Workspace.Tests;

public sealed class AcliSessionCommandBuilderTests
{
    [Fact]
    public void Build_SshSessionAlwaysContainsSshLoginSwitch()
    {
        var command = AcliSessionCommandBuilder.Build(1, true, "admin", "secret", "", "172.29.1.4", 22);

        Assert.Equal("-l \"admin:secret\" 172.29.1.4 22", command);
    }

    [Fact]
    public void Build_SshWithoutUsernameFailsInsteadOfFallingBackToTelnet()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            AcliSessionCommandBuilder.Build(1, true, "", "", "", "172.29.1.4", 22));

        Assert.Contains("SSH profile", error.Message);
    }

    [Fact]
    public void Build_TelnetSessionDoesNotContainSshLoginSwitch()
    {
        var command = AcliSessionCommandBuilder.Build(0, true, "admin", "secret", "", "192.0.2.10", 23);

        Assert.Equal("\"admin:secret@192.0.2.10\" 23", command);
        Assert.DoesNotContain("-l ", command);
    }
}
