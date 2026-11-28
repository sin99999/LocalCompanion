using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using LocalCompanion.Models;

namespace LocalCompanion.Services;

/// <summary>
/// スマートフォン連携設定の保存・読み込み。
/// Windows DPAPI (CurrentUser) で暗号化して remote-access.dat へ保存し、appsettings.json には書かない。
/// </summary>
public sealed class RemoteAccessSettingsStore
{
    public const string FileName = "remote-access.dat";

    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("LocalCompanion.RemoteAccess.v1");

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private readonly string _path;
    private readonly object _gate = new();

    public RemoteAccessSettingsStore(AppPaths paths, IOptions<LlamaOptions> opt)
        : this(AppPaths.ResolveUserDataDirectory(opt.Value.DataDirectory))
    {
        _ = paths;
    }

    internal RemoteAccessSettingsStore(string userDataDirectory)
    {
        Directory.CreateDirectory(userDataDirectory);
        _path = Path.Combine(userDataDirectory, FileName);
    }

    public string FilePath => _path;

    public RemoteAccessSettingsDto Load()
    {
        lock (_gate)
        {
            if (!File.Exists(_path))
                return new RemoteAccessSettingsDto();

            try
            {
                var encrypted = File.ReadAllBytes(_path);
                if (encrypted.Length == 0)
                    return new RemoteAccessSettingsDto();

                var plain = UnprotectBytes(encrypted);
                var dto = JsonSerializer.Deserialize<RemoteAccessSettingsDto>(plain, JsonOpts);
                return Normalize(dto);
            }
            catch
            {
                return new RemoteAccessSettingsDto();
            }
        }
    }

    public RemoteAccessSettingsDto Save(RemoteAccessSettingsDto dto)
    {
        var normalized = Normalize(dto);
        if (normalized.Enabled && string.IsNullOrWhiteSpace(normalized.Token))
            normalized.Token = RemoteDoorPolicy.GenerateToken();

        var plain = JsonSerializer.SerializeToUtf8Bytes(normalized, JsonOpts);
        var encrypted = ProtectBytes(plain);

        lock (_gate)
        {
            var dir = Path.GetDirectoryName(_path);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);

            var tmp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(tmp, encrypted);
                if (File.Exists(_path))
                    File.Replace(tmp, _path, destinationBackupFileName: null, ignoreMetadataErrors: true);
                else
                    File.Move(tmp, _path);
            }
            finally
            {
                try
                {
                    if (File.Exists(tmp))
                        File.Delete(tmp);
                }
                catch
                {
                    /* ignore */
                }
            }
        }

        return normalized.Clone();
    }

    public RemoteAccessSettingsDto EnsureToken(RemoteAccessSettingsDto dto)
    {
        var copy = Normalize(dto);
        if (string.IsNullOrWhiteSpace(copy.Token) || copy.Token.Length < RemoteDoorPolicy.MinTokenLength)
            copy.Token = RemoteDoorPolicy.GenerateToken();
        return copy;
    }

    public static RemoteAccessSettingsDto Normalize(RemoteAccessSettingsDto? dto)
    {
        if (dto is null)
            return new RemoteAccessSettingsDto();

        var bind = RemoteDoorPolicy.IsAllowedBindAddress(dto.BindAddress, out var parsed) && parsed is not null
            ? parsed.ToString()
            : RemoteAccessSettingsDto.DefaultBindAddress;

        var port = RemoteDoorPolicy.IsValidPort(dto.Port)
            ? dto.Port
            : RemoteAccessSettingsDto.DefaultPort;

        var token = (dto.Token ?? "").Trim();
        if (token.Length > 256)
            token = token[..256];

        return new RemoteAccessSettingsDto
        {
            Enabled = dto.Enabled,
            BindAddress = bind,
            Port = port,
            Token = token,
            AllowMemoryAndRag = dto.AllowMemoryAndRag,
            AllowVoicevox = dto.AllowVoicevox,
        };
    }

    /// <summary>この PC の利用可能な待ち受け候補（127.0.0.1 / Tailscale / LAN のみ）。</summary>
    public static IReadOnlyList<RemoteBindAddressOption> DiscoverBindAddresses()
    {
        var list = new List<RemoteBindAddressOption>
        {
            new(RemoteAccessSettingsDto.DefaultBindAddress, "loopback"),
        };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            RemoteAccessSettingsDto.DefaultBindAddress,
        };

        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up)
                    continue;
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                    continue;

                IPInterfaceProperties props;
                try
                {
                    props = nic.GetIPProperties();
                }
                catch
                {
                    continue;
                }

                foreach (var uni in props.UnicastAddresses)
                {
                    if (uni.Address.AddressFamily != AddressFamily.InterNetwork)
                        continue;

                    var ipText = uni.Address.ToString();
                    if (!RemoteDoorPolicy.IsAllowedBindAddress(ipText, out var ip) || ip is null)
                        continue;
                    if (!seen.Add(ipText))
                        continue;

                    var bytes = ip.GetAddressBytes();
                    var kind = (bytes[0] == 100 && bytes[1] >= 64 && bytes[1] <= 127)
                        ? "vpn"
                        : "lan";
                    list.Add(new RemoteBindAddressOption(ipText, kind));
                }
            }
        }
        catch
        {
            /* ネットワーク列挙失敗時は 127.0.0.1 のみ返す */
        }

        return list;
    }

    internal static byte[] ProtectBytes(byte[] plain)
    {
        var inBlob = default(DATA_BLOB);
        var entBlob = default(DATA_BLOB);
        var outBlob = default(DATA_BLOB);
        try
        {
            inBlob = AllocBlob(plain);
            entBlob = AllocBlob(Entropy);
            if (!CryptProtectData(ref inBlob, null, ref entBlob, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out outBlob))
                throw new InvalidOperationException($"CryptProtectData failed: {Marshal.GetLastWin32Error()}");

            var result = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
            return result;
        }
        finally
        {
            FreeHGlobalBlob(ref inBlob);
            FreeHGlobalBlob(ref entBlob);
            if (outBlob.pbData != IntPtr.Zero)
                LocalFree(outBlob.pbData);
        }
    }

    internal static byte[] UnprotectBytes(byte[] encrypted)
    {
        var inBlob = default(DATA_BLOB);
        var entBlob = default(DATA_BLOB);
        var outBlob = default(DATA_BLOB);
        try
        {
            inBlob = AllocBlob(encrypted);
            entBlob = AllocBlob(Entropy);
            if (!CryptUnprotectData(ref inBlob, IntPtr.Zero, ref entBlob, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out outBlob))
                throw new InvalidOperationException($"CryptUnprotectData failed: {Marshal.GetLastWin32Error()}");

            var result = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
            return result;
        }
        finally
        {
            FreeHGlobalBlob(ref inBlob);
            FreeHGlobalBlob(ref entBlob);
            if (outBlob.pbData != IntPtr.Zero)
                LocalFree(outBlob.pbData);
        }
    }

    private const int CRYPTPROTECT_UI_FORBIDDEN = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    private struct DATA_BLOB
    {
        public int cbData;
        public IntPtr pbData;
    }

    private static DATA_BLOB AllocBlob(byte[] data)
    {
        if (data.Length == 0)
            return default;
        var ptr = Marshal.AllocHGlobal(data.Length);
        Marshal.Copy(data, 0, ptr, data.Length);
        return new DATA_BLOB { cbData = data.Length, pbData = ptr };
    }

    private static void FreeHGlobalBlob(ref DATA_BLOB blob)
    {
        if (blob.pbData != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(blob.pbData);
            blob.pbData = IntPtr.Zero;
            blob.cbData = 0;
        }
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DATA_BLOB pDataIn,
        string? szDataDescr,
        ref DATA_BLOB pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DATA_BLOB pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DATA_BLOB pDataIn,
        IntPtr ppszDataDescr,
        ref DATA_BLOB pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DATA_BLOB pDataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr hMem);
}
