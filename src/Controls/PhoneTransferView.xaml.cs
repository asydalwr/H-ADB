using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using H_ADB.Models;
using H_ADB.Services;
using Microsoft.Win32;

namespace H_ADB.Controls;

public partial class PhoneTransferView : UserControl
{
    private readonly AdbService _adb;
    private CancellationTokenSource? _cts;
    private List<ConnectedDeviceEntry> _authorizedDevices = new();
    private bool _isBusy;

    public PhoneTransferView(AdbService adb)
    {
        _adb = adb;
        InitializeComponent();

        TxtStagingDir.Text = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "HADB_PhoneTransfer_Staging");

        RefreshStagingSummary();
    }

    public void UpdateConnectedDevices(List<ConnectedDeviceEntry> devices)
    {
        _authorizedDevices = devices.Where(d => d.IsAuthorized).ToList();
        CmbSource.ItemsSource = _authorizedDevices;
        CmbTarget.ItemsSource = _authorizedDevices;

        if (_authorizedDevices.Count >= 2)
        {
            CmbSource.SelectedIndex = 0;
            CmbTarget.SelectedIndex = 1;
            LblDualHint.Text = $"{_authorizedDevices.Count} authorized devices detected — ready for Direct Dual-USB migration.";
            LblAutoCloneStatus.Text = $"Detected {_authorizedDevices.Count} phones ({_authorizedDevices[0].DisplayName} -> {_authorizedDevices[1].DisplayName}). Click 'Start Full Auto Clone' to clone automatically.";
            BtnStartDirect.IsEnabled = !_isBusy;
            BtnAutoCloneDual.IsEnabled = !_isBusy;
            BtnAutoCloneOneCable.IsEnabled = !_isBusy;
        }
        else if (_authorizedDevices.Count == 1)
        {
            CmbSource.SelectedIndex = 0;
            LblDualHint.Text = "Currently 1 authorized device connected. Connect a second phone for Direct Dual-USB mode.";
            LblAutoCloneStatus.Text = $"Detected 1 phone ({_authorizedDevices[0].DisplayName}). Use 'Auto 1-Cable Clone' to automatically extract, wait for the new phone, and push everything!";
            BtnStartDirect.IsEnabled = false;
            BtnAutoCloneDual.IsEnabled = false;
            BtnAutoCloneOneCable.IsEnabled = !_isBusy;
        }
        else
        {
            LblDualHint.Text = "Connect two authorized Android devices via USB to enable Direct Dual-USB migration.";
            LblAutoCloneStatus.Text = "No authorized phone connected. Connect source phone via USB or Wireless ADB to begin Full Auto Clone.";
            BtnStartDirect.IsEnabled = false;
            BtnAutoCloneDual.IsEnabled = false;
            BtnAutoCloneOneCable.IsEnabled = false;
        }
    }

    private void Mode_Changed(object sender, RoutedEventArgs e)
    {
        if (AutoClonePanel == null || StagingPanel == null || DualUsbPanel == null) return;
        AutoClonePanel.Visibility = RbAutoCloneMode.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        StagingPanel.Visibility = RbStagingMode.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        DualUsbPanel.Visibility = RbDualUsbMode.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RefreshStagingSummary()
    {
        string dir = TxtStagingDir.Text.Trim();
        if (!Directory.Exists(dir))
        {
            LblStagingSummary.Text = "Staging folder does not exist yet (will be created in Step 1).";
            return;
        }

        var parts = new List<string>();
        string apkDir = Path.Combine(dir, "APKs");
        if (Directory.Exists(apkDir))
        {
            int count = Directory.GetFiles(apkDir, "*.apk", SearchOption.AllDirectories).Length;
            if (count > 0) parts.Add($"{count} APK(s)");
        }
        if (File.Exists(Path.Combine(dir, "contacts.vcf"))) parts.Add("contacts.vcf");
        if (File.Exists(Path.Combine(dir, "sms_backup.txt"))) parts.Add("SMS");
        if (File.Exists(Path.Combine(dir, "settings_backup.txt"))) parts.Add("Settings");
        if (Directory.Exists(Path.Combine(dir, "DCIM"))) parts.Add("DCIM");
        if (Directory.Exists(Path.Combine(dir, "Download")) || Directory.Exists(Path.Combine(dir, "Documents"))) parts.Add("Downloads/Docs");
        if (Directory.Exists(Path.Combine(dir, "WhatsApp_Media"))) parts.Add("WhatsApp Media");

        LblStagingSummary.Text = parts.Count == 0
            ? "Staging folder is currently empty."
            : "Staged items ready for Step 2: " + string.Join("  |  ", parts);
    }

    private void BrowseStaging_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Select PC Staging Folder" };
        if (dlg.ShowDialog() == true)
        {
            TxtStagingDir.Text = dlg.FolderName;
            RefreshStagingSummary();
        }
    }

    private void CleanStaging_Click(object sender, RoutedEventArgs e)
    {
        string dir = TxtStagingDir.Text.Trim();
        if (!Directory.Exists(dir)) { RefreshStagingSummary(); return; }
        if (MessageBox.Show($"Delete all temporary staged files in:\n{dir}?", "Clean Staging Folder", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;
        try
        {
            Directory.Delete(dir, true);
            _adb.LogMessage($"[OK] Cleaned staging folder: {dir}");
        }
        catch (Exception ex)
        {
            _adb.LogMessage($"[ERROR] Could not clean staging folder: {ex.Message}");
        }
        RefreshStagingSummary();
    }

    private void SwapDevices_Click(object sender, RoutedEventArgs e)
    {
        if (CmbSource.Items.Count < 2) return;
        int s = CmbSource.SelectedIndex;
        int t = CmbTarget.SelectedIndex;
        CmbSource.SelectedIndex = t;
        CmbTarget.SelectedIndex = s;
    }

    private bool HasAnyItemSelected() =>
        ChkApks.IsChecked == true || ChkContacts.IsChecked == true || ChkSmsCalls.IsChecked == true ||
        ChkPhotos.IsChecked == true || ChkDocsDownloads.IsChecked == true || ChkWhatsApp.IsChecked == true || ChkSafeSettings.IsChecked == true;

    private async void AutoCloneDual_Click(object sender, RoutedEventArgs e)
    {
        if (_authorizedDevices.Count < 2)
        {
            MessageBox.Show("Connect two authorized devices first.", "Full Auto Clone", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var src = _authorizedDevices[0];
        var dst = _authorizedDevices[1];
        if (MessageBox.Show($"Start Full Auto Clone from:\n  Source: {src.DisplayName}\n  Target: {dst.DisplayName}\n\nAll selected apps, contacts, media, and safe settings will be migrated automatically.",
            "Confirm Full Auto Clone", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        string stage = Path.Combine(Path.GetTempPath(), $"HADB_AutoClone_{Guid.NewGuid():N}");
        Directory.CreateDirectory(stage);
        _cts = new CancellationTokenSource();
        SetBusy(true);
        var report = new StringBuilder();
        try
        {
            await ExtractCoreAsync(src.Serial, stage, report, _cts.Token);
            await PushCoreAsync(dst.Serial, stage, report, _cts.Token);
            string reportPath = Path.Combine(TxtStagingDir.Text.Trim(), $"clone_report_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(reportPath)!);
            await File.WriteAllTextAsync(reportPath, report.ToString());
            LblStatus.Text = $"Full Auto Clone complete! Report saved to: {reportPath}";
            _adb.LogMessage($"[OK] Full Auto Clone completed ({src.Serial} -> {dst.Serial}).");
            MessageBox.Show($"Full Auto Clone completed!\n\n{report}", "Clone Complete", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (OperationCanceledException)
        {
            LblStatus.Text = "Full Auto Clone cancelled.";
            _adb.LogMessage("[WARN] Full Auto Clone cancelled.");
        }
        finally
        {
            try { Directory.Delete(stage, true); } catch { }
            SetBusy(false);
            _cts?.Dispose();
            _cts = null;
        }
    }

    private async void AutoCloneOneCable_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_adb.ActiveSerial)) return;
        string sourceSerial = _adb.ActiveSerial;
        string stage = TxtStagingDir.Text.Trim();
        Directory.CreateDirectory(stage);

        _cts = new CancellationTokenSource();
        SetBusy(true);
        var report = new StringBuilder();

        try
        {
            _adb.LogMessage($"[INFO] Starting Auto 1-Cable Clone from source {sourceSerial}...");
            await ExtractCoreAsync(sourceSerial, stage, report, _cts.Token);

            LblStatus.Text = $"Extraction from {sourceSerial} finished! Unplug old phone and plug in the NEW phone (with USB Debugging enabled)...";
            _adb.LogMessage("[INFO] Waiting for a new authorized target phone to be connected...");

            string? targetSerial = null;
            while (!_cts.Token.IsCancellationRequested)
            {
                await Task.Delay(1500, _cts.Token);
                var devs = await _adb.GetConnectedDevicesAsync(false, _cts.Token);
                var candidate = devs.FirstOrDefault(d => d.IsAuthorized && !string.Equals(d.Serial, sourceSerial, StringComparison.OrdinalIgnoreCase));
                if (candidate != null)
                {
                    targetSerial = candidate.Serial;
                    break;
                }
            }

            if (targetSerial != null)
            {
                _adb.LogMessage($"[OK] New target phone detected: {targetSerial}. Starting automatic restore...");
                await PushCoreAsync(targetSerial, stage, report, _cts.Token);
                string reportPath = Path.Combine(stage, $"clone_report_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
                await File.WriteAllTextAsync(reportPath, report.ToString());
                LblStatus.Text = $"Auto 1-Cable Clone complete! Target: {targetSerial}";
                MessageBox.Show($"Auto 1-Cable Clone completed!\n\n{report}", "Clone Complete", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        catch (OperationCanceledException)
        {
            LblStatus.Text = "Auto 1-Cable Clone cancelled.";
            _adb.LogMessage("[WARN] Auto 1-Cable Clone cancelled.");
        }
        finally
        {
            SetBusy(false);
            _cts?.Dispose();
            _cts = null;
            RefreshStagingSummary();
        }
    }

    private async void Step1Pull_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_adb.ActiveSerial)) { MessageBox.Show("No authorized source device connected."); return; }
        if (!HasAnyItemSelected()) { MessageBox.Show("Select at least one migration item."); return; }

        string staging = TxtStagingDir.Text.Trim();
        Directory.CreateDirectory(staging);
        _cts = new CancellationTokenSource();
        SetBusy(true);
        try
        {
            await ExtractCoreAsync(_adb.ActiveSerial, staging, new StringBuilder(), _cts.Token);
            LblStatus.Text = "Step 1 complete! Connect the new phone via USB and click Step 2 to push staged data.";
            RefreshStagingSummary();
        }
        catch (OperationCanceledException) { LblStatus.Text = "Migration extraction cancelled."; }
        finally { SetBusy(false); _cts?.Dispose(); _cts = null; }
    }

    private async void Step2Push_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_adb.ActiveSerial)) { MessageBox.Show("No authorized target device connected."); return; }
        string staging = TxtStagingDir.Text.Trim();
        if (!Directory.Exists(staging)) { MessageBox.Show("Staging folder not found. Run Step 1 first."); return; }

        _cts = new CancellationTokenSource();
        SetBusy(true);
        try
        {
            await PushCoreAsync(_adb.ActiveSerial, staging, new StringBuilder(), _cts.Token);
            LblStatus.Text = "Step 2 complete! All selected staged items have been transferred.";
        }
        catch (OperationCanceledException) { LblStatus.Text = "Migration restore cancelled."; }
        finally { SetBusy(false); _cts?.Dispose(); _cts = null; }
    }

    private async void DirectTransfer_Click(object sender, RoutedEventArgs e)
    {
        if (CmbSource.SelectedItem is not ConnectedDeviceEntry src || CmbTarget.SelectedItem is not ConnectedDeviceEntry dst)
        {
            MessageBox.Show("Two authorized devices must be selected for Direct Dual-USB migration.");
            return;
        }
        if (string.Equals(src.Serial, dst.Serial, StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show("Source and Target devices cannot be the same device.");
            return;
        }
        if (!HasAnyItemSelected()) { MessageBox.Show("Select at least one migration item."); return; }

        string tempStage = Path.Combine(Path.GetTempPath(), $"HADB_DirectTransfer_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempStage);
        _cts = new CancellationTokenSource();
        SetBusy(true);
        try
        {
            var report = new StringBuilder();
            await ExtractCoreAsync(src.Serial, tempStage, report, _cts.Token);
            await PushCoreAsync(dst.Serial, tempStage, report, _cts.Token);
            LblStatus.Text = $"Direct migration complete: {src.Serial} -> {dst.Serial}";
            _adb.LogMessage("[OK] Direct Dual-USB Migration completed successfully.");
        }
        catch (OperationCanceledException) { LblStatus.Text = "Direct Dual-USB migration cancelled."; }
        finally
        {
            try { Directory.Delete(tempStage, true); } catch { }
            SetBusy(false);
            _cts?.Dispose();
            _cts = null;
        }
    }

    private async Task ExtractCoreAsync(string sourceSerial, string folder, StringBuilder report, CancellationToken ct)
    {
        TransferProgress.IsIndeterminate = true;
        report.AppendLine($"=== Source: {sourceSerial} ({DateTime.Now:yyyy-MM-dd HH:mm:ss}) ===");

        if (ChkApks.IsChecked == true)
        {
            LblStatus.Text = "Extracting user-installed APKs from source device...";
            var pkgs = await _adb.GetInstalledPackagesAsync(sourceSerial, null, ct);
            var userPkgs = pkgs.Where(p => p.PackageType == AppPackageType.User).ToList();
            string apkDir = Path.Combine(folder, "APKs");
            Directory.CreateDirectory(apkDir);
            int ok = 0;
            for (int i = 0; i < userPkgs.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                LblStatus.Text = $"Extracting APK ({i + 1}/{userPkgs.Count}): {userPkgs[i].PackageName}";
                var r = await _adb.ExtractApkAsync(userPkgs[i].PackageName, apkDir, sourceSerial, ct);
                if (r.Success) ok++;
            }
            report.AppendLine($"Extracted APKs: {ok}/{userPkgs.Count}");
        }

        if (ChkContacts.IsChecked == true)
        {
            LblStatus.Text = "Exporting contacts to vCard (.vcf)...";
            var (contacts, err) = await _adb.QueryContactsAsync(sourceSerial, ct);
            if (contacts.Count > 0)
            {
                await _adb.ExportContactsToVcfAsync(contacts, Path.Combine(folder, "contacts.vcf"));
                report.AppendLine($"Contacts exported: {contacts.Count}");
            }
            else if (!string.IsNullOrEmpty(err))
                report.AppendLine("Contacts: skipped (OEM/Android restriction)");
        }

        if (ChkSmsCalls.IsChecked == true)
        {
            LblStatus.Text = "Backing up SMS & Call Logs (if permitted)...";
            var (sms, calls, note) = await _adb.ExportSmsAndCallLogsAsync(sourceSerial, folder, ct);
            report.AppendLine(note != null ? $"SMS/Calls: {note}" : $"SMS: {sms}, Call Logs: {calls}");
        }

        if (ChkPhotos.IsChecked == true)
        {
            await PullIfExistsAsync(sourceSerial, "/sdcard/DCIM", Path.Combine(folder, "DCIM"), "Camera & Photos", ct);
            await PullIfExistsAsync(sourceSerial, "/sdcard/Pictures", Path.Combine(folder, "Pictures"), "Pictures", ct);
            report.AppendLine("Media (DCIM/Pictures): staged");
        }

        if (ChkDocsDownloads.IsChecked == true)
        {
            await PullIfExistsAsync(sourceSerial, "/sdcard/Download", Path.Combine(folder, "Download"), "Downloads", ct);
            await PullIfExistsAsync(sourceSerial, "/sdcard/Documents", Path.Combine(folder, "Documents"), "Documents", ct);
            report.AppendLine("Downloads & Documents: staged");
        }

        if (ChkWhatsApp.IsChecked == true)
        {
            await PullIfExistsAsync(sourceSerial, "/sdcard/Android/media/com.whatsapp", Path.Combine(folder, "WhatsApp_Media"), "WhatsApp Media", ct);
            report.AppendLine("WhatsApp Media: staged");
        }

        if (ChkSafeSettings.IsChecked == true)
        {
            LblStatus.Text = "Exporting safe UI & display preferences...";
            int cnt = await _adb.ExportSafeSettingsAsync(sourceSerial, Path.Combine(folder, "settings_backup.txt"), ct);
            report.AppendLine($"Safe Settings exported: {cnt}");
        }
    }

    private async Task PushCoreAsync(string targetSerial, string folder, StringBuilder report, CancellationToken ct)
    {
        TransferProgress.IsIndeterminate = true;
        report.AppendLine($"\n=== Target: {targetSerial} ===");

        if (ChkApks.IsChecked == true)
        {
            string apkDir = Path.Combine(folder, "APKs");
            if (Directory.Exists(apkDir))
            {
                int installed = 0;
                var singleApks = Directory.GetFiles(apkDir, "*.apk", SearchOption.TopDirectoryOnly);
                for (int i = 0; i < singleApks.Length; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    LblStatus.Text = $"Installing APK ({i + 1}/{singleApks.Length}): {Path.GetFileName(singleApks[i])}";
                    var r = await _adb.ExecuteAsync($"install -r \"{singleApks[i]}\"", targetSerial, true, true, 180, ct);
                    if (r.Success) installed++;
                }

                foreach (string splitDir in Directory.GetDirectories(apkDir, "*_splits"))
                {
                    ct.ThrowIfCancellationRequested();
                    var splits = Directory.GetFiles(splitDir, "*.apk");
                    if (splits.Length == 0) continue;
                    LblStatus.Text = $"Installing split package: {Path.GetFileName(splitDir)}";
                    string args = "install-multiple -r " + string.Join(" ", splits.Select(s => $"\"{s}\""));
                    var r = await _adb.ExecuteAsync(args, targetSerial, true, true, 240, ct);
                    if (r.Success) installed++;
                }
                report.AppendLine($"Apps installed on target: {installed}");
            }
        }

        if (ChkContacts.IsChecked == true)
        {
            string vcf = Path.Combine(folder, "contacts.vcf");
            if (File.Exists(vcf))
            {
                LblStatus.Text = "Importing contacts (.vcf) to target device...";
                await _adb.ImportVcfToDeviceAsync(vcf, targetSerial, ct);
                report.AppendLine("Contacts: pushed & import triggered");
            }
        }

        if (ChkPhotos.IsChecked == true)
        {
            await PushIfExistsAsync(targetSerial, Path.Combine(folder, "DCIM"), "/sdcard", "Camera & Photos", ct);
            await PushIfExistsAsync(targetSerial, Path.Combine(folder, "Pictures"), "/sdcard", "Pictures", ct);
        }

        if (ChkDocsDownloads.IsChecked == true)
        {
            await PushIfExistsAsync(targetSerial, Path.Combine(folder, "Download"), "/sdcard", "Downloads", ct);
            await PushIfExistsAsync(targetSerial, Path.Combine(folder, "Documents"), "/sdcard", "Documents", ct);
        }

        if (ChkWhatsApp.IsChecked == true)
        {
            await _adb.ExecuteAsync("shell mkdir -p \"/sdcard/Android/media\"", targetSerial, true, false, 10, ct);
            await PushIfExistsAsync(targetSerial, Path.Combine(folder, "WhatsApp_Media"), "/sdcard/Android/media", "WhatsApp Media", ct);
        }

        if (ChkSafeSettings.IsChecked == true)
        {
            string settingsFile = Path.Combine(folder, "settings_backup.txt");
            if (File.Exists(settingsFile))
            {
                int applied = await _adb.ImportSafeSettingsAsync(targetSerial, settingsFile, ct);
                report.AppendLine($"Safe Settings restored: {applied}");
            }
        }
    }

    private async Task PullIfExistsAsync(string serial, string remote, string local, string label, CancellationToken ct)
    {
        if (!await _adb.RemotePathExistsAsync(remote, serial, ct))
        {
            _adb.LogMessage($"[WARN] Skipped {label}: {remote} not present on source device.");
            return;
        }
        Directory.CreateDirectory(local);
        LblStatus.Text = $"Pulling {label}...";
        await _adb.PullPathAsync(remote, local, serial, ct);
    }

    private async Task PushIfExistsAsync(string serial, string local, string remoteParent, string label, CancellationToken ct)
    {
        if (!Directory.Exists(local)) return;
        LblStatus.Text = $"Pushing {label}...";
        await _adb.PushPathAsync(local, remoteParent, serial, ct);
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => _cts?.Cancel();

    private void SetBusy(bool busy)
    {
        _isBusy = busy;
        BtnStep1.IsEnabled = !busy;
        BtnStep2.IsEnabled = !busy;
        BtnStartDirect.IsEnabled = !busy && _authorizedDevices.Count >= 2;
        BtnAutoCloneDual.IsEnabled = !busy && _authorizedDevices.Count >= 2;
        BtnAutoCloneOneCable.IsEnabled = !busy && _authorizedDevices.Count >= 1;
        BtnCancel.IsEnabled = busy;
        if (!busy) TransferProgress.IsIndeterminate = false;
    }
}
