using NetOps.Workspace.Models;
using NetOps.Workspace.Services;
using System.Collections.Generic;
using Xunit;

namespace NetOps.Workspace.Tests;

public sealed class TerminalCommandBarPolicyTests
{
    [Fact]
    public void Match_UsesDeviceDescriptionAndIgnoresCase()
    {
        var fabric = new TerminalCommandBar { Name = "Fabric", DevicePatterns = "FabricEngine, VOSS" };
        var switchEngine = new TerminalCommandBar { Name = "SwitchEngine", DevicePatterns = "EXOS; SwitchEngine" };
        Assert.Same(fabric, TerminalCommandBarPolicy.Match(new[] { fabric, switchEngine }, "VSP-7400 FabricEngine", "Core"));
        Assert.Same(switchEngine, TerminalCommandBarPolicy.Match(new[] { fabric, switchEngine }, "exos 32.7", "Access"));
    }

    [Fact]
    public void Match_CanUseSessionNameAndSkipsManualOnlyBars()
    {
        var manual = new TerminalCommandBar { Name = "Manual" };
        var fortigate = new TerminalCommandBar { Name = "FortiGate", DevicePatterns = "FortiGate" };
        Assert.Same(fortigate, TerminalCommandBarPolicy.Match(new List<TerminalCommandBar> { manual, fortigate }, null, "FortiGate-40F"));
        Assert.Null(TerminalCommandBarPolicy.Match(new[] { manual }, "Switch", "Access"));
    }
}
