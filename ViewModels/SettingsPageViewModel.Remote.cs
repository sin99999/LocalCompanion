using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LocalCompanion.Models;
using LocalCompanion.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;

namespace LocalCompanion.ViewModels;

public sealed record RemoteBindAddressChoiceViewModel(string Address, string Kind, string Label);

public partial class SettingsPageViewModel
{
    private bool _suppressRemoteSave;
    private string _remoteRawToken = "";
    private string? _firewallAutoKey;
    private DispatcherQueueTimer? _remoteCopyResetTimer;

    public ObservableCollection<RemoteBindAddressChoiceViewModel> RemoteBindAddressChoices { get; } = new();

    [ObservableProperty]
    public partial bool RemoteEnabled { get; set; }

    [ObservableProperty]
    public partial bool RemoteDetailsOpen { get; set; }

    [ObservableProperty]
    public partial RemoteBindAddressChoiceViewModel? SelectedRemoteBindAddress { get; set; }

    [ObservableProperty]
    public partial string RemotePortText { get; set; } = RemoteAccessSettingsDto.DefaultPort.ToString();

    [ObservableProperty]
    public partial bool RemoteTokenRevealed { get; set; }

    [ObservableProperty]
    public partial bool RemoteAllowMemoryAndRag { get; set; }

    [ObservableProperty]
    public partial bool RemoteAllowVoicevox { get; set; } = true;

    public Visibility RemoteDetailsVisibility =>
        RemoteDetailsOpen ? Visibility.Visible : Visibility.Collapsed;

    public string RemoteDetailsChevronGlyph => RemoteDetailsOpen ? "\uE70E" : "\uE70D";

    public string RemoteTokenDisplay =>
        RemoteTokenRevealed ? _remoteRawToken : RemoteDoorPolicy.MaskToken(_remoteRawToken);

    public string RemoteToggleTokenLabel =>
        _loc.Get(RemoteTokenRevealed ? "Settings.Remote.HideToken" : "Settings.Remote.ShowToken");

    public string RemoteStatusText { get; private set; } = "";
    public string RemoteFirewallHint { get; private set; } = "";

    public Visibility RemoteFirewallHelpVisibility =>
        string.IsNullOrEmpty(RemoteFirewallHint) ? Visibility.Collapsed : Visibility.Visible;

    public string UiRemoteEnabled { get; private set; } = "";
    public string UiRemoteHint { get; private set; } = "";
    public string UiRemoteDetailsHeader { get; private set; } = "";
    public string UiRemoteBindAddress { get; private set; } = "";
    public string UiRemoteRefreshAddresses { get; private set; } = "";
    public string UiRemotePort { get; private set; } = "";
    public string UiRemoteToken { get; private set; } = "";
    public string UiRemoteRegenerateToken { get; private set; } = "";
    public string UiRemoteAllowMemoryAndRag { get; private set; } = "";
    public string UiRemoteAllowVoicevox { get; private set; } = "";
    public string UiRemoteLimits { get; private set; } = "";
    public string UiRemoteQrCaption { get; private set; } = "";
    public string UiRemoteLoopbackWarning { get; private set; } = "";
    public string UiRemoteFirewallAllow { get; private set; } = "";
    public string RemoteTokenCopyLabel { get; private set; } = "";
    public string RemotePairingCopyLabel { get; private set; } = "";

    public ImageSource? RemotePairingQrImage { get; private set; }

    public Visibility RemotePairingQrVisibility =>
        RemotePairingQrImage is null ? Visibility.Collapsed : Visibility.Visible;

    public Visibility RemoteLoopbackWarningVisibility
    {
        get
        {
            var address = SelectedRemoteBindAddress?.Address;
            if (string.IsNullOrWhiteSpace(address))
                return Visibility.Collapsed;
            return RemoteDoorPolicy.IsPhoneReachableBind(address)
                ? Visibility.Collapsed
                : Visibility.Visible;
        }
    }

    partial void OnRemoteDetailsOpenChanged(bool value)
    {
        OnPropertyChanged(nameof(RemoteDetailsVisibility));
        OnPropertyChanged(nameof(RemoteDetailsChevronGlyph));
    }

    partial void OnRemoteTokenRevealedChanged(bool value)
    {
        OnPropertyChanged(nameof(RemoteTokenDisplay));
        OnPropertyChanged(nameof(RemoteToggleTokenLabel));
        RefreshRemotePairingQr();
        NotifyRemoteCopyCommands();
    }

    partial void OnRemoteEnabledChanged(bool value) => PersistAndApplyRemoteSettings();
    partial void OnSelectedRemoteBindAddressChanged(RemoteBindAddressChoiceViewModel? value) => PersistAndApplyRemoteSettings();
    partial void OnRemoteAllowMemoryAndRagChanged(bool value) => PersistAndApplyRemoteSettings();
    partial void OnRemoteAllowVoicevoxChanged(bool value) => PersistAndApplyRemoteSettings();

    partial void OnRemotePortTextChanged(string value)
    {
        if (_suppressRemoteSave)
            return;
        if (int.TryParse(value?.Trim(), out var parsed) && RemoteDoorPolicy.IsValidPort(parsed))
            PersistAndApplyRemoteSettings();
    }

    private void LoadRemoteSettings()
    {
        var current = _remoteSettings.Load();
        _suppressRemoteSave = true;
        try
        {
            _remoteRawToken = current.Token;
            RemoteEnabled = current.Enabled;
            RemotePortText = current.Port.ToString();
            RemoteAllowMemoryAndRag = current.AllowMemoryAndRag;
            RemoteAllowVoicevox = current.AllowVoicevox;
            RefreshRemoteBindAddressChoicesCore(current.BindAddress);
        }
        finally
        {
            _suppressRemoteSave = false;
        }

        OnPropertyChanged(nameof(RemoteTokenDisplay));
        UpdateRemoteStatusText();
        RefreshRemotePairingQr();
        NotifyRemoteCopyCommands();
        RefreshRemoteFirewallHelp(askWindows: false);
    }

    [RelayCommand]
    private void RefreshRemoteBindAddresses()
    {
        var preferred = SelectedRemoteBindAddress?.Address ?? _remoteSettings.Load().BindAddress;
        _suppressRemoteSave = true;
        try
        {
            RefreshRemoteBindAddressChoicesCore(preferred);
        }
        finally
        {
            _suppressRemoteSave = false;
        }
    }

    [RelayCommand]
    private void ToggleRemoteTokenVisibility()
    {
        RemoteTokenRevealed = !RemoteTokenRevealed;
    }

    [RelayCommand]
    private void RegenerateRemoteToken()
    {
        _remoteRawToken = RemoteDoorPolicy.GenerateToken();
        OnPropertyChanged(nameof(RemoteTokenDisplay));
        PersistAndApplyRemoteSettings();
    }

    private bool CanCopyRemoteSecret() => RemoteTokenRevealed;

    private void NotifyRemoteCopyCommands()
    {
        CopyRemoteTokenCommand.NotifyCanExecuteChanged();
        CopyRemotePairingCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanCopyRemoteSecret))]
    private void CopyRemoteToken()
    {
        if (!RemoteTokenRevealed)
            return;
        EnsureRemoteTokenGenerated();
        if (!RemoteDoorPolicy.CanCopyRemoteSecret(true, _remoteRawToken))
            return;
        CopyRemoteClipboardText(isPairing: false, _remoteRawToken);
    }

    [RelayCommand(CanExecute = nameof(CanCopyRemoteSecret))]
    private void CopyRemotePairing()
    {
        if (!RemoteTokenRevealed)
            return;
        EnsureRemoteTokenGenerated();
        if (!RemoteDoorPolicy.CanCopyRemoteSecret(true, _remoteRawToken))
            return;
        var bind = SelectedRemoteBindAddress?.Address ?? RemoteAccessSettingsDto.DefaultBindAddress;
        var port = ParseRemotePortOrDefault();
        var payload = RemoteDoorPolicy.FormatPairingPayload(bind, port, _remoteRawToken);
        CopyRemoteClipboardText(isPairing: true, payload);
    }

    private void EnsureRemoteTokenGenerated()
    {
        if (!string.IsNullOrWhiteSpace(_remoteRawToken) && _remoteRawToken.Length >= RemoteDoorPolicy.MinTokenLength)
            return;

        _remoteRawToken = RemoteDoorPolicy.GenerateToken();
        OnPropertyChanged(nameof(RemoteTokenDisplay));
        PersistAndApplyRemoteSettings();
    }

    private int ParseRemotePortOrDefault() =>
        int.TryParse(RemotePortText?.Trim(), out var p) && RemoteDoorPolicy.IsValidPort(p)
            ? p
            : RemoteAccessSettingsDto.DefaultPort;

    private void PersistAndApplyRemoteSettings()
    {
        if (_suppressRemoteSave)
            return;

        var dto = new RemoteAccessSettingsDto
        {
            Enabled = RemoteEnabled,
            BindAddress = SelectedRemoteBindAddress?.Address ?? RemoteAccessSettingsDto.DefaultBindAddress,
            Port = ParseRemotePortOrDefault(),
            Token = _remoteRawToken,
            AllowMemoryAndRag = RemoteAllowMemoryAndRag,
            AllowVoicevox = RemoteAllowVoicevox,
        };

        var saved = _remoteSettings.Save(dto);
        _remoteRawToken = saved.Token;
        OnPropertyChanged(nameof(RemoteTokenDisplay));
        _remoteDoor.Apply(saved);
        UpdateRemoteStatusText();
        RefreshRemotePairingQr();
        NotifyRemoteCopyCommands();
        RefreshRemoteFirewallHelp(askWindows: true);
    }

    private void RefreshRemoteBindAddressChoicesCore(string selectedAddress)
    {
        var discovered = RemoteAccessSettingsStore.DiscoverBindAddresses();
        RemoteBindAddressChoices.Clear();
        foreach (var opt in discovered)
        {
            RemoteBindAddressChoices.Add(new RemoteBindAddressChoiceViewModel(
                opt.Address,
                opt.Kind,
                FormatRemoteBindLabel(opt.Address, opt.Kind)));
        }

        var match = RemoteBindAddressChoices.FirstOrDefault(c =>
            string.Equals(c.Address, selectedAddress, StringComparison.OrdinalIgnoreCase));

        if (match is null && RemoteDoorPolicy.IsAllowedBindAddress(selectedAddress, out var parsed) && parsed is not null)
        {
            var custom = new RemoteBindAddressChoiceViewModel(
                parsed.ToString(),
                "lan",
                FormatRemoteBindLabel(parsed.ToString(), "lan"));
            RemoteBindAddressChoices.Add(custom);
            match = custom;
        }

        SelectedRemoteBindAddress = match ?? RemoteBindAddressChoices.FirstOrDefault();
        OnPropertyChanged(nameof(RemoteLoopbackWarningVisibility));
    }

    private string FormatRemoteBindLabel(string address, string kind)
    {
        var kindKey = kind switch
        {
            "loopback" => "Settings.Remote.BindKind.Loopback",
            "vpn" => "Settings.Remote.BindKind.Vpn",
            _ => "Settings.Remote.BindKind.Lan",
        };
        return $"{address} ({_loc.Get(kindKey)})";
    }

    private void UpdateRemoteStatusText()
    {
        if (!RemoteEnabled)
        {
            RemoteStatusText = _loc.Get("Settings.Remote.StatusStopped");
        }
        else if (_remoteDoor.IsRunning)
        {
            RemoteStatusText = string.Format(_loc.Get("Settings.Remote.StatusListening"), _remoteDoor.ActiveEndpoint);
        }
        else if (!string.IsNullOrWhiteSpace(_remoteDoor.LastError))
        {
            RemoteStatusText = _loc.Get("Settings.Remote.StatusError");
        }
        else
        {
            RemoteStatusText = _loc.Get("Settings.Remote.StatusStopped");
        }

        OnPropertyChanged(nameof(RemoteStatusText));
    }

    private void ApplyRemoteLocalizedUi()
    {
        UiRemoteEnabled = _loc.Get("Settings.Remote.Enabled");
        UiRemoteHint = _loc.Get("Settings.Remote.Hint");
        UiRemoteDetailsHeader = _loc.Get("Settings.Remote.DetailsHeader");
        UiRemoteBindAddress = _loc.Get("Settings.Remote.BindAddress");
        UiRemoteRefreshAddresses = _loc.Get("Settings.Remote.RefreshAddresses");
        UiRemotePort = _loc.Get("Settings.Remote.Port");
        UiRemoteToken = _loc.Get("Settings.Remote.Token");
        UiRemoteRegenerateToken = _loc.Get("Settings.Remote.RegenerateToken");
        UiRemoteAllowMemoryAndRag = _loc.Get("Settings.Remote.AllowMemoryAndRag");
        UiRemoteAllowVoicevox = _loc.Get("Settings.Remote.AllowVoicevox");
        UiRemoteLimits = _loc.Get("Settings.Remote.Limits");
        UiRemoteQrCaption = _loc.Get("Settings.Remote.QrCaption");
        UiRemoteLoopbackWarning = _loc.Get("Settings.Remote.LoopbackWarning");
        UiRemoteFirewallAllow = _loc.Get("Settings.Remote.FirewallAllow");
        if (!string.IsNullOrEmpty(RemoteFirewallHint))
            RemoteFirewallHint = FormatFirewallHint();
        RemoteTokenCopyLabel = _loc.Get("Common.Copy");
        RemotePairingCopyLabel = _loc.Get("Settings.Remote.CopyPairing");

        if (RemoteBindAddressChoices.Count > 0)
        {
            var current = SelectedRemoteBindAddress?.Address ?? RemoteAccessSettingsDto.DefaultBindAddress;
            _suppressRemoteSave = true;
            try
            {
                RefreshRemoteBindAddressChoicesCore(current);
            }
            finally
            {
                _suppressRemoteSave = false;
            }
        }

        UpdateRemoteStatusText();

        OnPropertyChanged(nameof(UiRemoteEnabled));
        OnPropertyChanged(nameof(UiRemoteHint));
        OnPropertyChanged(nameof(UiRemoteDetailsHeader));
        OnPropertyChanged(nameof(UiRemoteBindAddress));
        OnPropertyChanged(nameof(UiRemoteRefreshAddresses));
        OnPropertyChanged(nameof(UiRemotePort));
        OnPropertyChanged(nameof(UiRemoteToken));
        OnPropertyChanged(nameof(UiRemoteRegenerateToken));
        OnPropertyChanged(nameof(UiRemoteAllowMemoryAndRag));
        OnPropertyChanged(nameof(UiRemoteAllowVoicevox));
        OnPropertyChanged(nameof(UiRemoteLimits));
        OnPropertyChanged(nameof(UiRemoteQrCaption));
        OnPropertyChanged(nameof(UiRemoteLoopbackWarning));
        OnPropertyChanged(nameof(UiRemoteFirewallAllow));
        OnPropertyChanged(nameof(RemoteFirewallHint));
        OnPropertyChanged(nameof(RemoteTokenCopyLabel));
        OnPropertyChanged(nameof(RemotePairingCopyLabel));
        OnPropertyChanged(nameof(RemoteToggleTokenLabel));
    }

    [RelayCommand]
    private void RequestRemoteFirewall()
    {
        var port = ParseRemotePortOrDefault();
        if (RemoteFirewallConsent.Request(port) == RemoteFirewallConsentResult.Allowed)
        {
            SetFirewallHint("");
            return;
        }

        SetFirewallHint(FormatFirewallHint());
    }

    private void RefreshRemoteFirewallHelp(bool askWindows)
    {
        var port = ParseRemotePortOrDefault();
        var bind = SelectedRemoteBindAddress?.Address;
        var program = Environment.ProcessPath;
        IReadOnlyList<RemoteFirewallRuleView> rules;
        try
        {
            rules = string.IsNullOrWhiteSpace(program)
                ? []
                : RemoteFirewallWindows.ReadRulesFor(program);
        }
        catch (Exception ex)
        {
            StartupLog.Write(ex, "Remote firewall read");
            rules = [];
        }

        var need = RemoteFirewallPlan.Decide(RemoteEnabled, bind, port, program, rules);
        if (need != RemoteFirewallNeed.AskWindows)
        {
            SetFirewallHint("");
            return;
        }

        if (askWindows)
        {
            var key = bind + "|" + port.ToString();
            if (_firewallAutoKey != key)
            {
                _firewallAutoKey = key;
                if (RemoteFirewallConsent.Request(port) == RemoteFirewallConsentResult.Allowed)
                {
                    SetFirewallHint("");
                    return;
                }
            }
        }

        SetFirewallHint(FormatFirewallHint());
    }

    private string FormatFirewallHint() =>
        string.Format(_loc.Get("Settings.Remote.FirewallNeeded"), ParseRemotePortOrDefault());

    private void SetFirewallHint(string hint)
    {
        RemoteFirewallHint = hint;
        OnPropertyChanged(nameof(RemoteFirewallHint));
        OnPropertyChanged(nameof(RemoteFirewallHelpVisibility));
    }

    private void RefreshRemotePairingQr()
    {
        ImageSource? next = null;
        var address = SelectedRemoteBindAddress?.Address;
        if (RemoteDoorPolicy.CanExposePairingQr(RemoteTokenRevealed, address, _remoteRawToken))
        {
            try
            {
                var payload = RemoteDoorPolicy.FormatPairingPayload(address!, ParseRemotePortOrDefault(), _remoteRawToken);
                next = PairingQrImage.Create(payload);
            }
            catch (Exception ex)
            {
                StartupLog.Write(ex, "Remote QR");
                next = null;
            }
        }

        RemotePairingQrImage = next;
        OnPropertyChanged(nameof(RemotePairingQrImage));
        OnPropertyChanged(nameof(RemotePairingQrVisibility));
        OnPropertyChanged(nameof(RemoteLoopbackWarningVisibility));
    }

    private void CopyRemoteClipboardText(bool isPairing, string text)
    {
        if (string.IsNullOrEmpty(text))
            return;

        try
        {
            var package = new DataPackage();
            package.SetText(text);
            Clipboard.SetContent(package);
        }
        catch (Exception ex)
        {
            StartupLog.Write(ex, "Remote copy");
            return;
        }

        var copied = _loc.Get("Common.Copied");
        RemoteTokenCopyLabel = isPairing ? _loc.Get("Common.Copy") : copied;
        RemotePairingCopyLabel = isPairing ? copied : _loc.Get("Settings.Remote.CopyPairing");
        OnPropertyChanged(nameof(RemoteTokenCopyLabel));
        OnPropertyChanged(nameof(RemotePairingCopyLabel));
        ScheduleRemoteCopyReset();
    }

    private void ScheduleRemoteCopyReset()
    {
        if (_uiDispatcher is null)
            return;

        _remoteCopyResetTimer ??= _uiDispatcher.CreateTimer();
        _remoteCopyResetTimer.IsRepeating = false;
        _remoteCopyResetTimer.Interval = TimeSpan.FromMilliseconds(1600);
        _remoteCopyResetTimer.Tick -= OnRemoteCopyResetTick;
        _remoteCopyResetTimer.Tick += OnRemoteCopyResetTick;
        _remoteCopyResetTimer.Start();
    }

    private void OnRemoteCopyResetTick(DispatcherQueueTimer sender, object args)
    {
        sender.Tick -= OnRemoteCopyResetTick;
        RemoteTokenCopyLabel = _loc.Get("Common.Copy");
        RemotePairingCopyLabel = _loc.Get("Settings.Remote.CopyPairing");
        OnPropertyChanged(nameof(RemoteTokenCopyLabel));
        OnPropertyChanged(nameof(RemotePairingCopyLabel));
    }
}
