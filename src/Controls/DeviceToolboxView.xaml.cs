using System;
using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using H_ADB.Models;
using H_ADB.Services;

namespace H_ADB.Controls;

public partial class DeviceToolboxView : UserControl, IDisposable
{
    private readonly AdbService _adb;
    private Process? _logcatProc;
    private readonly StringBuilder _buffer = new();

    public DeviceToolboxView(AdbService adb)
    {
        _adb = adb;
        InitializeComponent();
    }

    public void OnDeviceTelemetryChanged(DeviceInfo info)
    {
        if (!info.IsAuthorized)
        {
            LblOsInfo.Text = "—";
            LblDisplayInfo.Text = "—";
            LblStorageInfo.Text = "—";
            LblBatteryInfo.Text = "—";
            return;
        }

        string patch = string.IsNullOrWhiteSpace(info.SecurityPatch) ? "" : $"\nPatch: {info.SecurityPatch}";
        LblOsInfo.Text = $"Android {info.FriendlyAndroidVersion} (API {info.SdkLevel}){patch}";
        LblDisplayInfo.Text = $"{info.ScreenWidth}×{info.ScreenHeight} @ {info.ScreenDensity} dpi";
        TxtDpi.Text = info.ScreenDensity.ToString();

        string ram = info.RamTotalMb > 0 ? $"{info.RamTotalMb / 1024.0:0.0} GB RAM" : "RAM N/A";
        string storage = info.StorageTotalBytes > 0
            ? $"{AppPackageInfo.FormatBytes(info.StorageUsedBytes)} / {AppPackageInfo.FormatBytes(info.StorageTotalBytes)}"
            : "Storage N/A";
        LblStorageInfo.Text = $"{ram}\n{storage}";

        string bat = info.BatteryLevel >= 0 ? $"{info.BatteryLevel}%" : "N/A";
        string temp = info.BatteryTempC > 0 ? $" ({info.BatteryTempC:0.0}°C)" : "";
        LblBatteryInfo.Text = $"{bat}{temp} | Root: {(info.IsRooted ? "Yes" : "No")}";
    }

    private async void ApplyDpi_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_adb.ActiveSerial)) return;
        if (!int.TryParse(TxtDpi.Text.Trim(), out int dpi) || dpi < 120 || dpi > 960)
        {
            MessageBox.Show("Enter a valid DPI between 120 and 960.", "Display DPI", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        await _adb.SetDisplayDensityAsync(dpi);
    }

    private async void ResetDpi_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_adb.ActiveSerial)) return;
        await _adb.ResetDisplayAsync();
    }

    private void StartLogcat_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_adb.ActiveSerial))
        {
            MessageBox.Show("No authorized Android device connected.", "Device Required", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        StopLogcat();

        var psi = new ProcessStartInfo
        {
            FileName = _adb.AdbExecutablePath,
            Arguments = $"-s \"{_adb.ActiveSerial}\" logcat -v time",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8
        };

        _logcatProc = new Process { StartInfo = psi, EnableRaisingEvents = true };
        _logcatProc.OutputDataReceived += (_, ev) =>
        {
            if (string.IsNullOrEmpty(ev.Data)) return;
            Dispatcher.BeginInvoke(() =>
            {
                string filter = TxtLogFilter.Text.Trim();
                if (!string.IsNullOrEmpty(filter) && !ev.Data.Contains(filter, StringComparison.OrdinalIgnoreCase))
                    return;
                _buffer.AppendLine(ev.Data);
                if (_buffer.Length > 80_000) _buffer.Remove(0, 40_000);
                TxtLogcat.Text = _buffer.ToString();
                TxtLogcat.ScrollToEnd();
            });
        };
        _logcatProc.Exited += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            BtnStartLogcat.IsEnabled = true;
            BtnStopLogcat.IsEnabled = false;
        });

        if (_logcatProc.Start())
        {
            ProcessTracker.Register(_logcatProc);
            _logcatProc.BeginOutputReadLine();
            BtnStartLogcat.IsEnabled = false;
            BtnStopLogcat.IsEnabled = true;
        }
    }

    private void StopLogcat_Click(object sender, RoutedEventArgs e) => StopLogcat();

    private void ClearLogcat_Click(object sender, RoutedEventArgs e)
    {
        _buffer.Clear();
        TxtLogcat.Clear();
    }

    public void StopLogcat()
    {
        try
        {
            if (_logcatProc != null)
            {
                ProcessTracker.Unregister(_logcatProc);
                if (!_logcatProc.HasExited) _logcatProc.Kill(true);
                _logcatProc.Dispose();
                _logcatProc = null;
            }
        }
        catch { }
        BtnStartLogcat.IsEnabled = true;
        BtnStopLogcat.IsEnabled = false;
    }

    public void Dispose() => StopLogcat();
}
