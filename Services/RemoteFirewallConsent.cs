using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;

namespace LocalCompanion.Services;

internal enum RemoteFirewallConsentResult
{
    Allowed,
    Declined,
    Failed,
}

/// <summary>設定をオンにしたあと、Windows の許可画面を 1 回出します。規則の中身は Core が決めます。</summary>
internal static class RemoteFirewallConsent
{
    private const int ConsentCancelled = 1223;

    internal static RemoteFirewallConsentResult Request(int port)
    {
        var exe = Environment.ProcessPath;
        if (!RemoteFirewallPlan.IsCompanionExecutable(exe) || !RemoteDoorPolicy.IsValidPort(port))
            return RemoteFirewallConsentResult.Failed;

        try
        {
            var start = new ProcessStartInfo(exe!)
            {
                UseShellExecute = true,
                Verb = "runas",
                Arguments = $"{RemoteFirewallPlan.Argument} {RemoteFirewallPlan.PortArgument} {port.ToString(CultureInfo.InvariantCulture)}",
                WorkingDirectory = Path.GetDirectoryName(exe) ?? "",
            };
            using var process = Process.Start(start);
            if (process is null)
                return RemoteFirewallConsentResult.Failed;
            process.WaitForExit();
            if (process.ExitCode == 0)
                return RemoteFirewallConsentResult.Allowed;
            StartupLog.Write("Remote firewall consent did not add the rule");
            return RemoteFirewallConsentResult.Failed;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ConsentCancelled)
        {
            StartupLog.Write("Remote firewall consent declined");
            return RemoteFirewallConsentResult.Declined;
        }
        catch (Exception ex)
        {
            StartupLog.Write(ex, "Remote firewall consent");
            return RemoteFirewallConsentResult.Failed;
        }
    }
}
