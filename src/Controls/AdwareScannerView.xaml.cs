using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using H_ADB.Models;
using H_ADB.Services;

namespace H_ADB.Controls;

public partial class AdwareScannerView : UserControl
{
    private readonly AdbService _adb;
    private readonly ObservableCollection<AdwareThreatInfo> _threats = new();
    private CancellationTokenSource? _cts;
    private bool _isBusy;

    public AdwareScannerView(AdbService adb)
    {
        _adb = adb;
        InitializeComponent();
        ThreatsGrid.ItemsSource = _threats;
    }

    private async void Scan_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_adb.ActiveSerial))
        {
            MessageBox.Show("No authorized Android device connected.", "Device Required", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (_isBusy) return;

        _cts = new CancellationTokenSource();
        SetBusy(true);
        _threats.Clear();
        UpdateSummary();

        var prog = new Progress<(int Percent, string Message)>(p =>
        {
            ScanProgress.Value = p.Percent;
            LblScanStatus.Text = p.Message;
        });

        try
        {
            var found = await _adb.ScanForAdwareAsync(null, prog, _cts.Token);
            foreach (var t in found) _threats.Add(t);
            UpdateSummary();
        }
        catch (OperationCanceledException)
        {
            LblScanStatus.Text = "Scan cancelled by user.";
            _adb.LogMessage("[WARN] Adware scan cancelled.");
        }
        finally
        {
            SetBusy(false);
            _cts?.Dispose();
            _cts = null;
        }
    }

    private async void RemoveSelected_Click(object sender, RoutedEventArgs e)
    {
        var targets = _threats.Where(t => t.IsSelected).ToList();
        if (targets.Count == 0)
        {
            MessageBox.Show("Check one or more threats to remove.", "Adware Removal", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        await RemoveThreatsAsync(targets, "Remove Selected Threats");
    }

    private async void CleanHighRisk_Click(object sender, RoutedEventArgs e)
    {
        var targets = _threats.Where(t => t.RiskLevel >= ThreatRiskLevel.High).ToList();
        if (targets.Count == 0)
        {
            MessageBox.Show("No High or Critical risk threats found in current scan results.", "Clean High-Risk Threats", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        await RemoveThreatsAsync(targets, "Clean High-Risk Threats");
    }

    private async Task RemoveThreatsAsync(List<AdwareThreatInfo> targets, string title)
    {
        if (_isBusy) return;
        string list = string.Join("\n", targets.Take(8).Select(t => $"  • [{t.RiskLevelDisplay}] {t.PackageName}"));
        if (targets.Count > 8) list += $"\n  ... and {targets.Count - 8} more";

        if (MessageBox.Show($"Revoke active Device Admin locks (if any) and uninstall {targets.Count} threat package(s)?\n\n{list}",
            title, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        _cts = new CancellationTokenSource();
        SetBusy(true);
        ScanProgress.Maximum = targets.Count;
        ScanProgress.Value = 0;

        int removed = 0;
        try
        {
            for (int i = 0; i < targets.Count; i++)
            {
                _cts.Token.ThrowIfCancellationRequested();
                var t = targets[i];
                LblScanStatus.Text = $"Cleaning ({i + 1}/{targets.Count}): {t.PackageName}...";
                var res = await _adb.RemoveAdminAndUninstallAsync(t, null, _cts.Token);
                if (res.Success || res.StdOut.Contains("Success", StringComparison.OrdinalIgnoreCase))
                {
                    removed++;
                    _threats.Remove(t);
                }
                ScanProgress.Value = i + 1;
            }
            UpdateSummary();
            LblScanStatus.Text = $"Remediation finished: {removed}/{targets.Count} threat(s) removed.";
            _adb.LogMessage($"[OK] Adware remediation complete: {removed}/{targets.Count} removed.");
        }
        catch (OperationCanceledException)
        {
            LblScanStatus.Text = "Remediation cancelled.";
        }
        finally
        {
            SetBusy(false);
            _cts?.Dispose();
            _cts = null;
        }
    }

    private void UpdateSummary()
    {
        int crit = _threats.Count(t => t.RiskLevel == ThreatRiskLevel.Critical);
        int high = _threats.Count(t => t.RiskLevel == ThreatRiskLevel.High);
        int med = _threats.Count(t => t.RiskLevel == ThreatRiskLevel.Medium);
        int sel = _threats.Count(t => t.IsSelected);
        LblSummary.Text = $"Threats Found: {_threats.Count}  |  Critical: {crit}  |  High: {high}  |  Medium: {med}  |  Selected: {sel}";
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => _cts?.Cancel();

    private void SetBusy(bool busy)
    {
        _isBusy = busy;
        BtnScan.IsEnabled = !busy;
        BtnRemoveSelected.IsEnabled = !busy;
        BtnCleanHighRisk.IsEnabled = !busy;
        BtnCancel.IsEnabled = busy;
    }
}
