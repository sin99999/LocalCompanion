using System.Collections;
using System.Globalization;
using System.Runtime.InteropServices;

namespace LocalCompanion.Services;

/// <summary>Windows ファイアウォールの受信規則を読み、許可されたときだけこのアプリの規則を足します。</summary>
public static class RemoteFirewallWindows
{
    public static IReadOnlyList<RemoteFirewallRuleView> ReadRulesFor(string programPath)
    {
        if (!RemoteFirewallPlan.IsCompanionExecutable(programPath))
            return [];

        var policyType = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
        if (policyType is null)
            return [];

        var policy = Activator.CreateInstance(policyType);
        if (policy is null)
            return [];

        var rules = ((INetFwPolicy2)policy).Rules;
        var found = new List<RemoteFirewallRuleView>();
        var enumerator = rules.GetEnumerator();
        try
        {
            while (enumerator.MoveNext())
            {
                if (enumerator.Current is not INetFwRule rule)
                    continue;
                try
                {
                    if (!RemoteFirewallPlan.IsCompanionExecutable(rule.ApplicationName))
                        continue;
                    found.Add(new RemoteFirewallRuleView(
                        rule.Enabled,
                        rule.Action,
                        rule.Direction,
                        rule.Protocol,
                        rule.ApplicationName,
                        rule.Profiles,
                        rule.LocalPorts,
                        rule.RemoteAddresses));
                }
                catch (COMException)
                {
                    /* 読めない規則は判断に使いません */
                }
            }
        }
        finally
        {
            if (enumerator is IDisposable disposable)
                disposable.Dispose();
        }

        return found;
    }

    public static int InstallFromArgs(IReadOnlyList<string> args)
    {
        if (!RemoteFirewallPlan.TryReadPort(args, out var port))
            return 2;

        var program = Environment.ProcessPath;
        if (!RemoteFirewallPlan.IsCompanionExecutable(program))
            return 2;

        try
        {
            Install(program!, port);
            return 0;
        }
        catch (Exception ex)
        {
            StartupLog.Write($"{ex.GetType().Name} while adding the remote firewall rule");
            return 1;
        }
    }

    public static void Install(string programPath, int port)
    {
        if (!RemoteFirewallPlan.IsCompanionExecutable(programPath) || !RemoteDoorPolicy.IsValidPort(port))
            throw new InvalidOperationException("The remote firewall rule was not added.");

        var policyType = Type.GetTypeFromProgID("HNetCfg.FwPolicy2")
            ?? throw new InvalidOperationException("Windows Firewall is unavailable.");
        var ruleType = Type.GetTypeFromProgID("HNetCfg.FWRule")
            ?? throw new InvalidOperationException("Windows Firewall is unavailable.");
        var policy = Activator.CreateInstance(policyType)
            ?? throw new InvalidOperationException("Windows Firewall is unavailable.");
        var rules = ((INetFwPolicy2)policy).Rules;
        try
        {
            rules.Remove(RemoteFirewallPlan.RuleName);
        }
        catch (COMException)
        {
            /* 同名が無いときは、そのままで足します */
        }

        var created = Activator.CreateInstance(ruleType)
            ?? throw new InvalidOperationException("Windows Firewall is unavailable.");
        var rule = (INetFwRule)created;
        rule.Name = RemoteFirewallPlan.RuleName;
        rule.Description = "Inbound TCP for LocalCompanion smartphone remote. Sources are limited to private networks and Tailscale.";
        rule.ApplicationName = programPath;
        rule.Protocol = RemoteFirewallPlan.ProtocolTcp;
        rule.LocalPorts = port.ToString(CultureInfo.InvariantCulture);
        rule.RemoteAddresses = RemoteFirewallPlan.RemoteAddresses;
        rule.Direction = RemoteFirewallPlan.DirectionIn;
        rule.Action = RemoteFirewallPlan.ActionAllow;
        rule.Profiles = RemoteFirewallPlan.ProfileAll;
        rule.InterfaceTypes = "All";
        rule.EdgeTraversal = false;
        rule.Enabled = true;
        rules.Add(rule);
        StartupLog.Write($"Remote firewall rule updated for TCP {port.ToString(CultureInfo.InvariantCulture)}");
    }
}

[ComImport]
[Guid("98325047-C671-4174-8D81-DEFCD3F03186")]
[InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
internal interface INetFwPolicy2
{
    [DispId(7)]
    INetFwRules Rules { get; }
}

[ComImport]
[Guid("9C4C6277-5027-441E-AFAE-CA1F542DA009")]
[InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
internal interface INetFwRules
{
    [DispId(1)]
    int Count { get; }

    [DispId(2)]
    void Add(INetFwRule rule);

    [DispId(3)]
    void Remove(string name);

    [DispId(4)]
    INetFwRule Item(string name);

    [DispId(-4)]
    IEnumerator GetEnumerator();
}

[ComImport]
[Guid("AF230D27-BABA-4E42-ACED-F524F22CFCE2")]
[InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
internal interface INetFwRule
{
    [DispId(1)]
    string Name { get; set; }

    [DispId(2)]
    string Description { get; set; }

    [DispId(3)]
    string ApplicationName { get; set; }

    [DispId(5)]
    int Protocol { get; set; }

    [DispId(6)]
    string LocalPorts { get; set; }

    [DispId(9)]
    string RemoteAddresses { get; set; }

    [DispId(11)]
    int Direction { get; set; }

    [DispId(13)]
    string InterfaceTypes { get; set; }

    [DispId(14)]
    bool Enabled { get; set; }

    [DispId(16)]
    int Profiles { get; set; }

    [DispId(17)]
    bool EdgeTraversal { get; set; }

    [DispId(18)]
    int Action { get; set; }
}
