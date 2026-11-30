namespace LocalCompanion.Services;

/// <summary>スマートフォン連携の受信許可が要るかどうか。Windows には触りません。</summary>
public enum RemoteFirewallNeed
{
    Skip,
    Covered,
    AskWindows,
}

/// <summary>今ある受信規則を、許可の判断に必要な項目だけへ写したものです。</summary>
public sealed record RemoteFirewallRuleView(
    bool Enabled,
    int Action,
    int Direction,
    int Protocol,
    string? ApplicationName,
    int Profiles,
    string? LocalPorts,
    string? RemoteAddresses);

public static class RemoteFirewallPlan
{
    public const string RuleName = "LocalCompanion remote";
    public const string Argument = "--allow-remote-firewall";
    public const string PortArgument = "--port";

    /// <summary>自宅 LAN と Tailscale（100.64.0.0/10）だけ。公開アドレスは入れません。</summary>
    public const string RemoteAddresses = "100.64.0.0/10,192.168.0.0/16,10.0.0.0/8,172.16.0.0/12";

    public const int ProfilePrivate = 0x2;
    public const int ProfileAll = 0x7FFFFFFF;
    public const int ProtocolTcp = 6;
    public const int ProtocolAny = 256;
    public const int DirectionIn = 1;
    public const int ActionAllow = 1;

    public static bool IsInstallRequest(IReadOnlyList<string>? args) =>
        args is not null && args.Any(a => string.Equals(a, Argument, StringComparison.OrdinalIgnoreCase));

    public static bool TryReadPort(IReadOnlyList<string>? args, out int port)
    {
        port = 0;
        if (args is null)
            return false;

        var portIndex = -1;
        var i = 0;
        while (i < args.Count)
        {
            if (string.Equals(args[i], PortArgument, StringComparison.OrdinalIgnoreCase))
            {
                if (portIndex >= 0 || i + 1 >= args.Count)
                    return false;
                portIndex = i;
                i += 2;
                continue;
            }

            if (!string.Equals(args[i], Argument, StringComparison.OrdinalIgnoreCase))
                return false;
            i++;
        }

        return portIndex >= 0
            && int.TryParse(args[portIndex + 1], out port)
            && RemoteDoorPolicy.IsValidPort(port);
    }

    public static bool IsCompanionExecutable(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;
        return string.Equals(Path.GetFileName(path.Trim().Trim('"')), "LocalCompanion.exe", StringComparison.OrdinalIgnoreCase);
    }

    public static RemoteFirewallNeed Decide(
        bool enabled,
        string? bindAddress,
        int port,
        string? programPath,
        IReadOnlyList<RemoteFirewallRuleView> rules)
    {
        if (!enabled || !RemoteDoorPolicy.IsValidPort(port))
            return RemoteFirewallNeed.Skip;
        if (!RemoteDoorPolicy.IsPhoneReachableBind(bindAddress))
            return RemoteFirewallNeed.Skip;
        if (!IsCompanionExecutable(programPath))
            return RemoteFirewallNeed.Skip;
        if (rules.Any(rule => Covers(rule, programPath!, port)))
            return RemoteFirewallNeed.Covered;
        return RemoteFirewallNeed.AskWindows;
    }

    public static bool Covers(RemoteFirewallRuleView rule, string programPath, int port)
    {
        if (!rule.Enabled || rule.Action != ActionAllow || rule.Direction != DirectionIn)
            return false;
        if (rule.Protocol != ProtocolTcp && rule.Protocol != ProtocolAny)
            return false;
        if ((rule.Profiles & ProfilePrivate) == 0)
            return false;
        if (!PathsEqual(rule.ApplicationName, programPath))
            return false;
        if (!PortListed(rule.LocalPorts, port))
            return false;
        return RemoteAllowsPrivateAndTailscale(rule.RemoteAddresses);
    }

    private static bool PathsEqual(string? left, string right)
    {
        if (string.IsNullOrWhiteSpace(left))
            return false;
        return string.Equals(NormalizePath(left), NormalizePath(right), StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizePath(string path)
    {
        var expanded = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
        try
        {
            return Path.GetFullPath(expanded);
        }
        catch
        {
            return expanded;
        }
    }

    private static bool PortListed(string? localPorts, int port)
    {
        if (string.IsNullOrWhiteSpace(localPorts))
            return true;

        var text = localPorts.Trim();
        if (text is "*" || text.Equals("any", StringComparison.OrdinalIgnoreCase))
            return true;

        foreach (var token in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (int.TryParse(token, out var exact) && exact == port)
                return true;

            var dash = token.IndexOf('-');
            if (dash <= 0 || dash >= token.Length - 1)
                continue;
            if (!int.TryParse(token[..dash], out var start) || !int.TryParse(token[(dash + 1)..], out var end))
                continue;
            if (start > end)
                (start, end) = (end, start);
            if (port >= start && port <= end)
                return true;
        }

        return false;
    }

    private static bool RemoteAllowsPrivateAndTailscale(string? remoteAddresses)
    {
        if (string.IsNullOrWhiteSpace(remoteAddresses))
            return true;

        var text = remoteAddresses.Trim();
        if (text is "*" || text.Equals("any", StringComparison.OrdinalIgnoreCase))
            return true;

        return text.Contains("100.64.0.0", StringComparison.OrdinalIgnoreCase)
            && text.Contains("192.168.0.0", StringComparison.OrdinalIgnoreCase)
            && text.Contains("10.0.0.0", StringComparison.OrdinalIgnoreCase)
            && text.Contains("172.16.0.0", StringComparison.OrdinalIgnoreCase);
    }
}
