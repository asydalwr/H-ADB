using System;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace H_ADB.Services;

public sealed record HelperPingInfo(bool IsReachable, int Sdk, bool IsDefaultSms, string DefaultSmsPackage, bool ContactsPerm, bool SmsPerm, bool CallsPerm);

/// <summary>
/// Manages deployment and local loopback communication (adb forward) with H-ADB-Helper.apk.
/// </summary>
public sealed class CompanionBridgeService
{
    public const string HelperPackage = "com.hadb.helper";
    private const int DevicePort = 27183;
    private readonly AdbService _adb;

    public string HelperApkPath => Path.Combine(AppContext.BaseDirectory, "companion", "H-ADB-Helper.apk");
    public bool IsHelperApkBundled => File.Exists(HelperApkPath);

    public CompanionBridgeService(AdbService adb)
    {
        _adb = adb;
    }

    public async Task<bool> IsInstalledAsync(string serial, CancellationToken ct = default)
    {
        var res = await _adb.ExecuteAsync($"shell pm path {HelperPackage}", serial, true, false, 10, ct);
        return res.Success && res.StdOut.Contains("package:", StringComparison.Ordinal);
    }

    public async Task<bool> EnsureInstalledAndStartedAsync(string serial, int hostPort, CancellationToken ct = default)
    {
        if (!await IsInstalledAsync(serial, ct))
        {
            if (!IsHelperApkBundled)
            {
                _adb.LogMessage($"[ERROR] Bundled Helper APK missing at: {HelperApkPath}");
                return false;
            }
            _adb.LogMessage($"[INFO] Installing H-ADB Helper APK on {serial}...");
            var inst = await _adb.ExecuteAsync($"install -r -g \"{HelperApkPath}\"", serial, true, true, 60, ct);
            if (!inst.Success)
                inst = await _adb.ExecuteAsync($"install -r \"{HelperApkPath}\"", serial, true, true, 60, ct);
            if (!inst.Success)
            {
                _adb.LogMessage($"[ERROR] Could not install H-ADB Helper on {serial}: {inst.CombinedOutput}");
                return false;
            }
        }

        await _adb.ExecuteAsync($"shell am start -n {HelperPackage}/.MainActivity", serial, true, false, 10, ct);
        await _adb.ExecuteAsync($"forward tcp:{hostPort} tcp:{DevicePort}", serial, true, false, 10, ct);

        for (int i = 0; i < 8; i++)
        {
            ct.ThrowIfCancellationRequested();
            var ping = await PingAsync(hostPort, ct);
            if (ping.IsReachable) return true;
            await Task.Delay(500, ct);
        }
        return false;
    }

    public async Task RemoveForwardAsync(string serial, int hostPort)
    {
        try
        {
            await _adb.ExecuteAsync($"forward --remove tcp:{hostPort}", serial, true, false, 5);
        }
        catch { }
    }

    public async Task RequestDefaultSmsRoleAsync(string serial, CancellationToken ct = default)
    {
        await _adb.ExecuteAsync($"shell am start -n {HelperPackage}/.MainActivity --es action request_sms_role", serial, true, false, 10, ct);
    }

    public async Task<HelperPingInfo> PingAsync(int hostPort, CancellationToken ct = default)
    {
        var json = await SendCommandAsync(hostPort, new JsonObject { ["cmd"] = "ping" }, 4000, ct);
        if (json == null || json["ok"]?.GetValue<bool>() != true)
            return new HelperPingInfo(false, 0, false, string.Empty, false, false, false);

        return new HelperPingInfo(
            true,
            json["sdk"]?.GetValue<int>() ?? 0,
            json["isDefaultSms"]?.GetValue<bool>() ?? false,
            json["defaultSms"]?.GetValue<string>() ?? string.Empty,
            json["contactsPerm"]?.GetValue<bool>() ?? false,
            json["smsPerm"]?.GetValue<bool>() ?? false,
            json["callsPerm"]?.GetValue<bool>() ?? false);
    }

    public async Task<JsonNode?> SendCommandAsync(int hostPort, JsonObject payload, int timeoutMs = 45000, CancellationToken ct = default)
    {
        try
        {
            using var tcp = new TcpClient();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(timeoutMs);

            await tcp.ConnectAsync("127.0.0.1", hostPort, timeoutCts.Token);
            using var stream = tcp.GetStream();
            using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true);
            using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);

            await writer.WriteLineAsync(payload.ToJsonString());
            await writer.FlushAsync(timeoutCts.Token);

            string? line = await reader.ReadLineAsync(timeoutCts.Token);
            if (string.IsNullOrWhiteSpace(line)) return null;
            return JsonNode.Parse(line);
        }
        catch
        {
            return null;
        }
    }
}
