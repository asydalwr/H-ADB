using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using H_ADB.Services;
using Microsoft.Win32;

namespace H_ADB.Controls;

public partial class DataBackupView : UserControl
{
    private readonly AdbService _adb;
    private CancellationTokenSource? _cts;
    private bool _isBusy;

    public DataBackupView(AdbService adb)
    {
        _adb = adb;
        InitializeComponent();

        string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        TxtDest.Text = Path.Combine(docs, "HADB_Backups", $"Backup_{DateTime.Now:yyyyMMdd}");
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        ChkDcim.IsChecked = ChkPictures.IsChecked = ChkDownloads.IsChecked = ChkDocuments.IsChecked = ChkWhatsApp.IsChecked = true;
    }

    private void ClearAll_Click(object sender, RoutedEventArgs e)
    {
        ChkDcim.IsChecked = ChkPictures.IsChecked = ChkDownloads.IsChecked = ChkDocuments.IsChecked = ChkWhatsApp.IsChecked = ChkCustom.IsChecked = false;
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Select PC Backup Folder" };
        if (dlg.ShowDialog() == true)
            TxtDest.Text = dlg.FolderName;
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        string dir = TxtDest.Text.Trim();
        if (string.IsNullOrWhiteSpace(dir)) return;
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
    }

    private List<(string Label, string RemotePath, string FolderName)> CollectSelectedDirectories()
    {
        var list = new List<(string, string, string)>();
        if (ChkDcim.IsChecked == true) list.Add(("Camera & Photos", "/sdcard/DCIM", "DCIM"));
        if (ChkPictures.IsChecked == true) list.Add(("Pictures & Screenshots", "/sdcard/Pictures", "Pictures"));
        if (ChkDownloads.IsChecked == true) list.Add(("Downloads", "/sdcard/Download", "Download"));
        if (ChkDocuments.IsChecked == true) list.Add(("Documents", "/sdcard/Documents", "Documents"));
        if (ChkWhatsApp.IsChecked == true) list.Add(("WhatsApp Media", "/sdcard/Android/media/com.whatsapp", "WhatsApp_Media"));
        if (ChkCustom.IsChecked == true && !string.IsNullOrWhiteSpace(TxtCustomPath.Text))
        {
            string p = TxtCustomPath.Text.Trim().TrimEnd('/');
            string folder = Path.GetFileName(p);
            if (string.IsNullOrWhiteSpace(folder)) folder = "Custom";
            list.Add(($"Custom ({p})", p, folder));
        }
        return list;
    }

    private async void StartBackup_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_adb.ActiveSerial))
        {
            MessageBox.Show("No authorized Android device connected.", "Device Required", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var dirs = CollectSelectedDirectories();
        if (dirs.Count == 0) { MessageBox.Show("Please select at least one directory to back up.", "Data Backup", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        string dest = TxtDest.Text.Trim();
        if (string.IsNullOrWhiteSpace(dest)) { MessageBox.Show("Please specify a PC backup destination folder.", "Data Backup", MessageBoxButton.OK, MessageBoxImage.Information); return; }

        Directory.CreateDirectory(dest);
        _cts = new CancellationTokenSource();
        SetBusy(true);
        TransferProgress.Maximum = dirs.Count;
        TransferProgress.Value = 0;

        int backedUp = 0, skipped = 0;
        _adb.LogMessage($"[INFO] Starting data backup of {dirs.Count} directory item(s) to: {dest}");

        try
        {
            for (int i = 0; i < dirs.Count; i++)
            {
                _cts.Token.ThrowIfCancellationRequested();
                var (label, remote, folder) = dirs[i];
                LblStatus.Text = $"Checking {label} ({i + 1}/{dirs.Count})...";

                if (!await _adb.RemotePathExistsAsync(remote, null, _cts.Token))
                {
                    _adb.LogMessage($"[WARN] Skipping {label}: directory not found on device.");
                    skipped++;
                    TransferProgress.Value = i + 1;
                    continue;
                }

                string localTarget = Path.Combine(dest, folder);
                Directory.CreateDirectory(localTarget);
                LblStatus.Text = $"Backing up {label} -> {localTarget}";
                var res = await _adb.PullPathAsync(remote, localTarget, null, _cts.Token);
                if (res.Success) { backedUp++; _adb.LogMessage($"[OK] Backed up {label}"); }
                else _adb.LogMessage($"[ERROR] Failed to pull {remote}: {res.StdErr}");

                TransferProgress.Value = i + 1;
            }
            LblStatus.Text = $"Backup complete: {backedUp} folder(s) backed up, {skipped} skipped.";
            _adb.LogMessage($"[OK] Data backup finished ({backedUp} backed up, {skipped} skipped).");
        }
        catch (OperationCanceledException)
        {
            LblStatus.Text = "Backup cancelled by user.";
            _adb.LogMessage("[WARN] Data backup cancelled.");
        }
        finally
        {
            SetBusy(false);
            _cts?.Dispose();
            _cts = null;
        }
    }

    private async void RestoreBackup_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_adb.ActiveSerial))
        {
            MessageBox.Show("No authorized Android device connected.", "Device Required", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        string srcRoot = TxtDest.Text.Trim();
        if (!Directory.Exists(srcRoot))
        {
            var dlg = new OpenFolderDialog { Title = "Select the PC backup folder to restore to the device" };
            if (dlg.ShowDialog() != true) return;
            srcRoot = dlg.FolderName;
            TxtDest.Text = srcRoot;
        }

        var dirs = CollectSelectedDirectories();
        var toRestore = new List<(string Label, string LocalPath, string RemoteParent)>();
        foreach (var (label, remote, folder) in dirs)
        {
            string localSub = Path.Combine(srcRoot, folder);
            if (Directory.Exists(localSub))
            {
                string parent = remote.StartsWith("/sdcard/Android/media/", StringComparison.Ordinal)
                    ? "/sdcard/Android/media"
                    : "/sdcard";
                toRestore.Add((label, localSub, parent));
            }
        }

        if (toRestore.Count == 0)
        {
            MessageBox.Show($"No matching backup subfolders were found in:\n{srcRoot}", "Restore Backup", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (MessageBox.Show($"Restore {toRestore.Count} backup folder(s) to the connected device?\nExisting files with the same name will be overwritten.",
            "Confirm Restore", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        _cts = new CancellationTokenSource();
        SetBusy(true);
        TransferProgress.Maximum = toRestore.Count;
        TransferProgress.Value = 0;

        int restored = 0;
        _adb.LogMessage($"[INFO] Starting restore of {toRestore.Count} folder(s) from {srcRoot}");

        try
        {
            for (int i = 0; i < toRestore.Count; i++)
            {
                _cts.Token.ThrowIfCancellationRequested();
                var (label, local, remoteParent) = toRestore[i];
                LblStatus.Text = $"Restoring {label} -> {remoteParent} ({i + 1}/{toRestore.Count})...";
                await _adb.ExecuteAsync($"shell mkdir -p \"{remoteParent}\"", null, true, false, 10, _cts.Token);
                var res = await _adb.PushPathAsync(local, remoteParent, null, _cts.Token);
                if (res.Success) { restored++; _adb.LogMessage($"[OK] Restored {label}"); }
                else _adb.LogMessage($"[ERROR] Failed to push {local}: {res.StdErr}");
                TransferProgress.Value = i + 1;
            }
            LblStatus.Text = $"Restore complete: {restored} folder(s) restored.";
            _adb.LogMessage($"[OK] Data restore complete ({restored} folder(s)).");
        }
        catch (OperationCanceledException)
        {
            LblStatus.Text = "Restore cancelled by user.";
            _adb.LogMessage("[WARN] Data restore cancelled.");
        }
        finally
        {
            SetBusy(false);
            _cts?.Dispose();
            _cts = null;
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => _cts?.Cancel();

    private void SetBusy(bool busy)
    {
        _isBusy = busy;
        BtnStartBackup.IsEnabled = !busy;
        BtnRestoreBackup.IsEnabled = !busy;
        BtnCancel.IsEnabled = busy;
    }
}
