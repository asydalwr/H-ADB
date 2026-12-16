using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using H_ADB.Models;

namespace H_ADB.Services;

public sealed class DeviceMonitorService : IDisposable
{
    private readonly AdbService _adb;
    private readonly TimeSpan _pollInterval = TimeSpan.FromSeconds(2.5);
    private CancellationTokenSource? _cts;
    private Task? _monitorTask;
    private string _lastSignature = string.Empty;
    private bool _lastServerRunning;

    public event Action<DeviceInfo, List<ConnectedDeviceEntry>, bool>? OnTelemetryUpdated;

    public DeviceInfo CurrentDevice { get; private set; } = DeviceInfo.Disconnected();
    public List<ConnectedDeviceEntry> ConnectedDevices { get; private set; } = new();
    public bool IsAdbServerRunning { get; private set; }

    public DeviceMonitorService(AdbService adb)
    {
        _adb = adb;
    }

    public void Start()
    {
        if (_cts != null) return;
        _cts = new CancellationTokenSource();
        _monitorTask = Task.Run(() => MonitorLoopAsync(_cts.Token));
    }

    public void Stop()
    {
        try
        {
            _cts?.Cancel();
            _monitorTask?.Wait(1000);
        }
        catch { }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            _monitorTask = null;
        }
    }

    public Task RefreshNowAsync(bool forceNotify = true, CancellationToken ct = default)
        => PollOnceAsync(forceNotify, ct);

    private async Task MonitorLoopAsync(CancellationToken ct)
    {
        await PollOnceAsync(true, ct);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(_pollInterval, ct);
                await PollOnceAsync(false, ct);
            }
            catch (OperationCanceledException) { break; }
            catch { }
        }
    }

    private async Task PollOnceAsync(bool forceNotify, CancellationToken ct)
    {
        if (!_adb.IsAdbAvailable)
        {
            IsAdbServerRunning = false;
            ConnectedDevices = new List<ConnectedDeviceEntry>();
            CurrentDevice = DeviceInfo.Disconnected();
            if (forceNotify || _lastSignature != "NO_ADB")
            {
                _lastSignature = "NO_ADB";
                OnTelemetryUpdated?.Invoke(CurrentDevice, ConnectedDevices, false);
            }
            return;
        }

        bool serverUp = await _adb.IsAdbServerRunningAsync();
        IsAdbServerRunning = serverUp;

        var devices = serverUp
            ? await _adb.GetConnectedDevicesAsync(false, ct)
            : new List<ConnectedDeviceEntry>();

        ConnectedDevices = devices;

        ConnectedDeviceEntry? target = null;
        if (devices.Count > 0)
        {
            if (!string.IsNullOrWhiteSpace(_adb.ActiveSerial))
                target = devices.FirstOrDefault(d => string.Equals(d.Serial, _adb.ActiveSerial, StringComparison.OrdinalIgnoreCase));

            target ??= devices.FirstOrDefault(d => d.IsAuthorized) ?? devices[0];
            _adb.ActiveSerial = target.Serial;
        }
        else
        {
            _adb.ActiveSerial = null;
        }

        string sig = $"{serverUp}|{string.Join(",", devices.Select(d => $"{d.Serial}:{d.State}"))}|{_adb.ActiveSerial ?? "NONE"}";
        bool changed = forceNotify || sig != _lastSignature || serverUp != _lastServerRunning;

        if (!changed) return;

        string prevSig = _lastSignature;
        _lastSignature = sig;
        _lastServerRunning = serverUp;

        DeviceInfo info = target == null
            ? DeviceInfo.Disconnected()
            : await _adb.GetDeviceInfoAsync(target, ct);

        CurrentDevice = info;

        if (prevSig != sig)
        {
            if (target == null)
                _adb.LogMessage("[INFO] Android device disconnected.");
            else
                _adb.LogMessage($"[OK] Device detected: {info.DisplayModel} (Serial: {info.Serial}, Status: {info.ConnectionState})");
        }

        OnTelemetryUpdated?.Invoke(info, devices, serverUp);
    }

    public void Dispose() => Stop();
}
