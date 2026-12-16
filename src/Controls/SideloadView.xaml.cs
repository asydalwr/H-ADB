using System;
using System.Collections.ObjectModel;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using H_ADB.Models;
using H_ADB.Services;
using Microsoft.Win32;

namespace H_ADB.Controls;

public partial class SideloadView : UserControl
{
    private readonly AdbService _adb;
    private readonly ObservableCollection<SideloadPackageItem> _queue = new();
    private DeviceInfo _currentDevice = DeviceInfo.Disconnected();
    private CancellationTokenSource? _cts;
    private bool _isBusy;

    public SideloadView(AdbService adb)
    {
        _adb = adb;
        InitializeComponent();
        QueueGrid.ItemsSource = _queue;
    }

    public void OnDeviceTelemetryChanged(DeviceInfo info)
    {
        _currentDevice = info;
        if (!info.IsConnected)
        {
            ModeDot.Fill = new SolidColorBrush(Color.FromRgb(0xC0, 0x39, 0x2B));
            LblModeStatus.Text = "NO DEVICE — Boot into TWRP -> Advanced -> ADB Sideload, or connect phone via USB.";
        }
        else if (info.IsSideload)
        {
            ModeDot.Fill = new SolidColorBrush(Color.FromRgb(0x2E, 0xCC, 0x71));
            LblModeStatus.Text = $"SIDELOAD READY ({info.Serial}) — Device is listening in TWRP/Recovery ADB Sideload mode.";
        }
        else if (info.IsRecovery)
        {
            ModeDot.Fill = new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));
            LblModeStatus.Text = $"TWRP / RECOVERY MODE ({info.Serial}) — Click 'Start TWRP Sideload' or swipe ADB Sideload on phone.";
        }
        else if (info.IsAuthorized)
        {
            ModeDot.Fill = new SolidColorBrush(Color.FromRgb(0x3B, 0x82, 0xF6));
            LblModeStatus.Text = $"ANDROID OS ({info.DisplayModel}) — Click 'Reboot to Recovery' to boot into TWRP for sideloading.";
        }
        else
        {
            ModeDot.Fill = new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));
            LblModeStatus.Text = $"DEVICE STATE: {info.ConnectionState.ToUpperInvariant()} ({info.Serial})";
        }
    }

    private void AddZip_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Select Flashable ZIP Package(s) for ADB Sideload",
            Filter = "Flashable ZIP Packages (*.zip)|*.zip|All Files (*.*)|*.*",
            Multiselect = true
        };
        if (dlg.ShowDialog() == true) AddFilesToQueue(dlg.FileNames);
    }

    private void QueueGrid_DragEnter(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
            e.Effects = DragDropEffects.Copy;
    }

    private void QueueGrid_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            var zips = files.Where(f => f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)).ToArray();
            if (zips.Length > 0) AddFilesToQueue(zips);
        }
    }

    private void AddFilesToQueue(string[] files)
    {
        int added = 0;
        foreach (string path in files)
        {
            if (!File.Exists(path) || _queue.Any(q => string.Equals(q.FilePath, path, StringComparison.OrdinalIgnoreCase)))
                continue;

            var (kind, verified) = InspectFlashableZip(path);
            _queue.Add(new SideloadPackageItem
            {
                FileName = Path.GetFileName(path),
                FilePath = path,
                SizeBytes = new FileInfo(path).Length,
                PackageKind = kind,
                IsVerified = verified,
                Status = "Pending"
            });
            added++;
        }
        if (added > 0) _adb.LogMessage($"[INFO] Added {added} package(s) to ADB Sideload queue.");
    }

    private static (string Kind, bool Verified) InspectFlashableZip(string path)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            bool hasBinary = zip.GetEntry("META-INF/com/google/android/update-binary") != null;
            bool hasScript = zip.GetEntry("META-INF/com/google/android/updater-script") != null;
            bool hasPayload = zip.GetEntry("payload.bin") != null;
            bool hasAnyKernel = zip.Entries.Any(e => e.FullName.Equals("anykernel.sh", StringComparison.OrdinalIgnoreCase));
            bool hasMagisk = zip.Entries.Any(e => e.FullName.Equals("module.prop", StringComparison.OrdinalIgnoreCase)) ||
                             Path.GetFileName(path).Contains("magisk", StringComparison.OrdinalIgnoreCase);

            if (hasPayload) return ("A/B OTA Package (payload.bin)", true);
            if (hasAnyKernel) return ("AnyKernel3 Custom Kernel", true);
            if (hasMagisk && hasBinary) return ("Magisk / Root Flashable ZIP", true);
            if (hasBinary && hasScript) return ("TWRP Flashable ZIP", true);
            if (hasBinary) return ("Recovery Flashable ZIP", true);
            return ("Unverified ZIP (No update-binary)", false);
        }
        catch
        {
            return ("Invalid / Corrupted ZIP", false);
        }
    }

    private void RemoveZip_Click(object sender, RoutedEventArgs e)
    {
        var selected = QueueGrid.SelectedItems.Cast<SideloadPackageItem>().ToList();
        foreach (var item in selected) _queue.Remove(item);
    }

    private void ClearQueue_Click(object sender, RoutedEventArgs e) => _queue.Clear();

    private async void RebootRecovery_Click(object sender, RoutedEventArgs e)
    {
        if (!_currentDevice.IsConnected)
        {
            MessageBox.Show("No connected Android device detected.", "Reboot to Recovery", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (MessageBox.Show($"Reboot device ({_currentDevice.DisplayModel}) into TWRP / Recovery mode?",
            "Confirm Reboot", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        await _adb.RebootAsync("recovery");
        LblProgressStatus.Text = "Rebooting into Recovery... Wait for TWRP to initialize, then start ADB Sideload.";
    }

    private async void TwrpSideload_Click(object sender, RoutedEventArgs e)
    {
        if (!_currentDevice.IsRecovery)
        {
            MessageBox.Show("Device must be in TWRP Recovery mode to execute 'twrp sideload'.", "TWRP Sideload", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        LblProgressStatus.Text = "Sending 'twrp sideload' command to TWRP Recovery...";
        var res = await _adb.StartTwrpSideloadModeAsync();
        LblProgressStatus.Text = res.Success
            ? "TWRP Sideload initiated! Waiting for device status to switch to SIDELOAD..."
            : "Could not trigger 'twrp sideload' automatically. Manually open TWRP -> Advanced -> ADB Sideload.";
    }

    private async void WipeCache_Click(object sender, RoutedEventArgs e)
    {
        if (!_currentDevice.IsRecovery)
        {
            MessageBox.Show("Device must be connected in TWRP Recovery mode to wipe Cache & Dalvik.", "TWRP Wipe", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (MessageBox.Show("Wipe Cache and Dalvik/ART Cache via TWRP?", "TWRP Wipe Cache", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        SetBusy(true);
        try
        {
            LblProgressStatus.Text = "Wiping Cache & Dalvik via TWRP...";
            await _adb.WipeTwrpCachesAsync();
            LblProgressStatus.Text = "Cache & Dalvik wipe completed.";
        }
        finally { SetBusy(false); }
    }

    private async void StartSideload_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        var targets = _queue.Where(q => q.IsSelected).ToList();
        if (targets.Count == 0)
        {
            MessageBox.Show("Add and check at least one .zip package to sideload.", "ADB Sideload", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var unverified = targets.Where(t => !t.IsVerified).ToList();
        if (unverified.Count > 0)
        {
            string names = string.Join("\n", unverified.Select(u => $"  • {u.FileName}"));
            if (MessageBox.Show($"{unverified.Count} selected file(s) did not contain a standard recovery 'update-binary' or 'payload.bin':\n{names}\n\nContinue flashing anyway?",
                "Unverified Flashable ZIP", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
        }

        if (!_currentDevice.IsConnected)
        {
            MessageBox.Show("No device detected. Boot into TWRP -> Advanced -> ADB Sideload and connect USB.", "Recovery Required", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (_currentDevice.IsAuthorized && !_currentDevice.IsRecovery && !_currentDevice.IsSideload)
        {
            MessageBox.Show("Device is currently booted into normal Android OS.\nClick 'Reboot to Recovery', enter TWRP -> Advanced -> ADB Sideload, and try again.", "Recovery Required", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        string preview = string.Join("\n", targets.Select(t => $"  • {t.FileName} ({t.FormattedSize})"));
        if (MessageBox.Show($"Start ADB Sideload for {targets.Count} package(s)?\n\n{preview}\n\nDo NOT disconnect the USB cable while flashing!",
            "Confirm ADB Sideload", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        _cts = new CancellationTokenSource();
        SetBusy(true);

        try
        {
            for (int i = 0; i < targets.Count; i++)
            {
                _cts.Token.ThrowIfCancellationRequested();
                var item = targets[i];

                if (!await EnsureSideloadStateAsync(_cts.Token))
                {
                    item.Status = "Failed (Not in Sideload)";
                    LblProgressStatus.Text = "Device did not enter ADB Sideload mode. Start Sideload in TWRP and retry.";
                    break;
                }

                item.Status = "Flashing 0%";
                SideloadProgress.Value = 0;

                var prog = new Progress<(int Percent, string Status)>(p =>
                {
                    SideloadProgress.Value = p.Percent;
                    LblProgressStatus.Text = p.Status;
                    item.Status = $"Flashing {p.Percent}%";
                });

                var res = await _adb.SideloadZipAsync(item.FilePath, null, prog, _cts.Token);
                item.Status = res.Success ? "Completed" : (_cts.IsCancellationRequested ? "Cancelled" : "Failed");

                if (!res.Success) break;
                if (i < targets.Count - 1)
                {
                    LblProgressStatus.Text = $"Finished {item.FileName}. Waiting for TWRP before flashing next ZIP...";
                    await Task.Delay(3500, _cts.Token);
                }
            }
        }
        catch (OperationCanceledException)
        {
            LblProgressStatus.Text = "ADB Sideload cancelled by user.";
        }
        finally
        {
            SetBusy(false);
            _cts?.Dispose();
            _cts = null;
        }
    }

    private async Task<bool> EnsureSideloadStateAsync(CancellationToken ct)
    {
        var devs = await _adb.GetConnectedDevicesAsync(false, ct);
        if (devs.Any(d => d.IsSideload)) return true;

        if (ChkAutoTwrp.IsChecked == true && devs.Any(d => d.IsRecovery))
        {
            LblProgressStatus.Text = "Device in TWRP Recovery — starting 'twrp sideload' automatically...";
            await _adb.StartTwrpSideloadModeAsync(null, ct);
            for (int i = 0; i < 12; i++)
            {
                ct.ThrowIfCancellationRequested();
                await Task.Delay(1000, ct);
                devs = await _adb.GetConnectedDevicesAsync(false, ct);
                if (devs.Any(d => d.IsSideload)) return true;
            }
        }
        return false;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => _cts?.Cancel();

    private void SetBusy(bool busy)
    {
        _isBusy = busy;
        BtnAddZip.IsEnabled = !busy;
        BtnRemoveZip.IsEnabled = !busy;
        BtnClearQueue.IsEnabled = !busy;
        BtnStartSideload.IsEnabled = !busy;
        BtnRebootRecovery.IsEnabled = !busy;
        BtnTwrpSideload.IsEnabled = !busy;
        BtnWipeCache.IsEnabled = !busy;
        BtnCancel.IsEnabled = busy;
    }
}
