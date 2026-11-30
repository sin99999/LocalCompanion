using LocalCompanion.Services;

namespace LocalCompanion.Core.Tests;

public sealed class RemoteFirewallPlanTests
{
    private const string Exe = @"C:\Apps\LocalCompanion.exe";

    [Fact]
    public void Decide_SkipsUntilThePhoneCanReachTheBind()
    {
        var covered = Array.Empty<RemoteFirewallRuleView>();
        Assert.Equal(RemoteFirewallNeed.Skip, RemoteFirewallPlan.Decide(false, "192.168.1.20", 8787, Exe, covered));
        Assert.Equal(RemoteFirewallNeed.Skip, RemoteFirewallPlan.Decide(true, "127.0.0.1", 8787, Exe, covered));
        Assert.Equal(RemoteFirewallNeed.Skip, RemoteFirewallPlan.Decide(true, "8.8.8.8", 8787, Exe, covered));
        Assert.Equal(RemoteFirewallNeed.Skip, RemoteFirewallPlan.Decide(true, "0.0.0.0", 8787, Exe, covered));
        Assert.Equal(RemoteFirewallNeed.Skip, RemoteFirewallPlan.Decide(true, "192.168.1.20", 80, Exe, covered));
        Assert.Equal(RemoteFirewallNeed.Skip, RemoteFirewallPlan.Decide(true, "192.168.1.20", 8787, @"C:\Apps\dotnet.exe", covered));
    }

    [Fact]
    public void Decide_AsksWhenNoRuleCoversThePhonePort()
    {
        var otherPort = new[] { Allow(Exe, 8790) };
        Assert.Equal(RemoteFirewallNeed.AskWindows, RemoteFirewallPlan.Decide(true, "100.64.1.8", 8787, Exe, otherPort));
        Assert.Equal(RemoteFirewallNeed.AskWindows, RemoteFirewallPlan.Decide(true, "192.168.1.20", 8787, Exe, []));
    }

    [Fact]
    public void Decide_IsCoveredByAPrivateAllowForThisExeAndPort()
    {
        var rules = new[]
        {
            Allow(@"c:\apps\localcompanion.exe", 8787),
            Allow(Exe, 8787) with { Profiles = RemoteFirewallPlan.ProfileAll, RemoteAddresses = RemoteFirewallPlan.RemoteAddresses },
        };
        Assert.Equal(RemoteFirewallNeed.Covered, RemoteFirewallPlan.Decide(true, "100.78.1.2", 8787, Exe, rules));
        Assert.True(RemoteFirewallPlan.Covers(Allow(Exe, 8787) with { LocalPorts = "8000-9000" }, Exe, 8787));
        Assert.False(RemoteFirewallPlan.Covers(Allow(Exe, 8787) with { Profiles = 0x4 }, Exe, 8787));
        Assert.False(RemoteFirewallPlan.Covers(Allow(Exe, 8787) with { RemoteAddresses = "192.168.0.0/16" }, Exe, 8787));
        Assert.False(RemoteFirewallPlan.Covers(Allow(Exe, 8787) with { Enabled = false }, Exe, 8787));
    }

    [Fact]
    public void InstallArguments_ReadOnlyThePort()
    {
        Assert.True(RemoteFirewallPlan.IsInstallRequest(["--allow-remote-firewall"]));
        Assert.True(RemoteFirewallPlan.TryReadPort(["--allow-remote-firewall", "--port", "8787"], out var port));
        Assert.Equal(8787, port);
        Assert.False(RemoteFirewallPlan.TryReadPort(["--port", "80"], out _));
        Assert.False(RemoteFirewallPlan.TryReadPort(["--port", "8787", "token"], out _));
        var parts = RemoteFirewallPlan.RemoteAddresses.Split(',');
        Assert.DoesNotContain("0.0.0.0", parts, StringComparer.Ordinal);
        Assert.Contains("100.64.0.0/10", parts, StringComparer.Ordinal);
    }

    [Fact]
    public void ReadRulesFor_DoesNotThrowWhenTheExecutableIsNotThisOne()
    {
        var rules = RemoteFirewallWindows.ReadRulesFor(@"C:\Apps\LocalCompanion.exe");
        Assert.NotNull(rules);
    }

    private static RemoteFirewallRuleView Allow(string path, int port) => new(
        Enabled: true,
        Action: RemoteFirewallPlan.ActionAllow,
        Direction: RemoteFirewallPlan.DirectionIn,
        Protocol: RemoteFirewallPlan.ProtocolTcp,
        ApplicationName: path,
        Profiles: RemoteFirewallPlan.ProfilePrivate,
        LocalPorts: port.ToString(),
        RemoteAddresses: "*");
}
