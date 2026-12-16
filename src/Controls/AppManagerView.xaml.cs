using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using H_ADB.Models;
using H_ADB.Resources;
using H_ADB.Services;
using Microsoft.Win32;

namespace H_ADB.Controls;

public partial class AppManagerView : UserControl
{
    private readonly AdbService _adb;
    private readonly AppIconService _iconService;
    private readonly List<AppPackageInfo> _allPackages = new();
    private readonly ObservableCollection<AppPackageInfo> _filtered = new();
    private CancellationTokenSource? _iconCts;
    private PackageFilter _activeFilter = PackageFilter.All;
    private bool _isBusy;
    private string? _lastLoadedSerial;

    public AppManagerView(AdbService adb, AppIconService iconService)
    {
        _adb = adb;
        _iconService = iconService;
        InitializeComponent();
        AppsGrid.ItemsSource = _filtered;
        LocalizationService.Instance.LanguageChanged += (_, _) =>
        {
            UpdateFilterCounts();
            foreach (var p in _allPackages) p.RefreshLocalizedProperties();
        };
    }

    public void OnDeviceTelemetryChanged(DeviceInfo info)
    {
        if (!info.IsAuthorized)
        {
            _lastLoadedSerial = null;
            return;
        }
        if (!string.Equals(_lastLoadedSerial, info.Serial, StringComparison.OrdinalIgnoreCase) && !_isBusy)
        {
            _ = LoadPackagesAsync();
        }
    }

    private async Task LoadPackagesAsync()
    {
        if (string.IsNullOrWhiteSpace(_adb.ActiveSerial)) return;
        _iconCts?.Cancel();
        SetBusy(true, "Loading installed packages...");
        string serial = _adb.ActiveSerial;

        try
        {
            var progress = new Progress<string>(msg => LblOpStatus.Text = msg);
            var list = await _adb.GetInstalledPackagesAsync(serial, progress);

            _allPackages.Clear();
            foreach (var pkg in list)
            {
                pkg.Icon = _iconService.GetImmediateIcon(pkg);
                string? cachedLabel = _iconService.GetCachedLabel(pkg.CacheKey);
                if (!string.IsNullOrWhiteSpace(cachedLabel))
                    pkg.AppName = cachedLabel;
                _allPackages.Add(pkg);
            }

            _lastLoadedSerial = serial;
            UpdateFilterCounts();
            ApplyFilterAndBind();

            // Kick off high-speed parallel real icon + real label extraction in background
            _ = LoadRealIconsAndLabelsAsync(serial);
        }
        finally
        {
            SetBusy(false, string.Empty);
        }
    }

    private async Task LoadRealIconsAndLabelsAsync(string serial)
    {
        _iconCts?.Cancel();
        var cts = new CancellationTokenSource();
        _iconCts = cts;

        var pending = _allPackages
            .Where(p => !_iconService.HasRealCachedIcon(p.CacheKey) || string.IsNullOrWhiteSpace(_iconService.GetCachedLabel(p.CacheKey)))
            .OrderBy(p => p.PackageType == AppPackageType.User ? 0 : 1)
            .ToList();

        if (pending.Count == 0) return;

        _adb.LogMessage($"[INFO] Extracting real app icons & labels for {pending.Count} packages (6x parallel worker pool)...");
        OpProgress.Visibility = Visibility.Visible;
        OpProgress.IsIndeterminate = false;
        OpProgress.Maximum = pending.Count;
        OpProgress.Value = 0;

        var prog = new Progress<(int Done, int Total)>(p =>
        {
            if (cts.IsCancellationRequested) return;
            OpProgress.Value = p.Done;
            LblOpStatus.Text = $"Icons & Labels: {p.Done}/{p.Total}";
        });

        try
        {
            await _iconService.ExtractBatchAsync(
                pending,
                serial,
                maxConcurrency: 6,
                (pkg, meta) =>
                {
                    if (cts.IsCancellationRequested) return;
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (meta.Icon != null) pkg.Icon = meta.Icon;
                        if (!string.IsNullOrWhiteSpace(meta.RealLabel)) pkg.AppName = meta.RealLabel;
                    });
                },
                prog,
                cts.Token);

            if (!cts.IsCancellationRequested)
                _adb.LogMessage($"[OK] Finished fast icon & label extraction for {pending.Count} packages.");
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (ReferenceEquals(_iconCts, cts))
            {
                OpProgress.Visibility = Visibility.Collapsed;
                LblOpStatus.Text = string.Empty;
            }
        }
    }

    private void ApplyFilterAndBind()
    {
        string query = TxtSearch.Text.Trim();
        _filtered.Clear();

        foreach (var pkg in _allPackages)
        {
            bool matchFilter = _activeFilter switch
            {
                PackageFilter.User => pkg.PackageType == AppPackageType.User,
                PackageFilter.System => pkg.PackageType != AppPackageType.User,
                PackageFilter.Disabled => pkg.IsDisabled,
                _ => true
            };
            if (!matchFilter) continue;

            if (!string.IsNullOrEmpty(query) &&
                !pkg.PackageName.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                !pkg.AppName.Contains(query, StringComparison.OrdinalIgnoreCase))
                continue;

            _filtered.Add(pkg);
        }

        UpdateSummaryFooter();
    }

    private void UpdateFilterCounts()
    {
        var loc = LocalizationService.Instance;
        int all = _allPackages.Count;
        int usr = _allPackages.Count(p => p.PackageType == AppPackageType.User);
        int sys = _allPackages.Count(p => p.PackageType != AppPackageType.User);
        int dis = _allPackages.Count(p => p.IsDisabled);

        BtnFilterAll.Content = $"{loc["FilterAll"]} ({all})";
        BtnFilterUser.Content = $"{loc["FilterUser"]} ({usr})";
        BtnFilterSystem.Content = $"{loc["FilterSystem"]} ({sys})";
        BtnFilterDisabled.Content = $"{loc["FilterDisabled"]} ({dis})";
        UpdateSummaryFooter();
    }

    private void UpdateSummaryFooter()
    {
        int sel = _allPackages.Count(p => p.IsSelected);
        int usr = _allPackages.Count(p => p.PackageType == AppPackageType.User);
        int sys = _allPackages.Count(p => p.PackageType != AppPackageType.User);
        LblSummary.Text = $"Total: {_allPackages.Count}  |  Showing: {_filtered.Count}  |  Selected: {sel}  |  User: {usr}  |  System: {sys}";
    }

    private void SetFilter(PackageFilter filter)
    {
        _activeFilter = filter;
        BtnFilterAll.Style = (Style)FindResource(filter == PackageFilter.All ? "PrimaryButton" : "DarkButton");
        BtnFilterUser.Style = (Style)FindResource(filter == PackageFilter.User ? "PrimaryButton" : "DarkButton");
        BtnFilterSystem.Style = (Style)FindResource(filter == PackageFilter.System ? "PrimaryButton" : "DarkButton");
        BtnFilterDisabled.Style = (Style)FindResource(filter == PackageFilter.Disabled ? "PrimaryButton" : "DarkButton");
        ApplyFilterAndBind();
    }

    private List<AppPackageInfo> GetTargetPackages()
    {
        var checkedList = _allPackages.Where(p => p.IsSelected).ToList();
        if (checkedList.Count > 0) return checkedList;
        if (AppsGrid.SelectedItems.Count > 0)
            return AppsGrid.SelectedItems.Cast<AppPackageInfo>().ToList();
        return new List<AppPackageInfo>();
    }

    private bool EnsureConnected()
    {
        if (!string.IsNullOrWhiteSpace(_adb.ActiveSerial)) return true;
        MessageBox.Show("No authorized Android device connected.", "Device Required", MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }

    private void SetBusy(bool busy, string status)
    {
        _isBusy = busy;
        BtnInstall.IsEnabled = !busy;
        BtnUninstall.IsEnabled = !busy;
        BtnExtract.IsEnabled = !busy;
        BtnDisable.IsEnabled = !busy;
        BtnEnable.IsEnabled = !busy;
        BtnForceStop.IsEnabled = !busy;
        BtnClearData.IsEnabled = !busy;
        BtnRefresh.IsEnabled = !busy;
        LblOpStatus.Text = status;
        if (busy)
        {
            OpProgress.Visibility = Visibility.Visible;
            OpProgress.IsIndeterminate = true;
        }
        else
        {
            OpProgress.IsIndeterminate = false;
            OpProgress.Visibility = Visibility.Collapsed;
        }
    }

    private void TxtSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        LblSearchPlaceholder.Visibility = string.IsNullOrEmpty(TxtSearch.Text) ? Visibility.Visible : Visibility.Collapsed;
        ApplyFilterAndBind();
    }

    private void FilterAll_Click(object sender, RoutedEventArgs e) => SetFilter(PackageFilter.All);
    private void FilterUser_Click(object sender, RoutedEventArgs e) => SetFilter(PackageFilter.User);
    private void FilterSystem_Click(object sender, RoutedEventArgs e) => SetFilter(PackageFilter.System);
    private void FilterDisabled_Click(object sender, RoutedEventArgs e) => SetFilter(PackageFilter.Disabled);
    private void BtnRefresh_Click(object sender, RoutedEventArgs e) { if (EnsureConnected()) _ = LoadPackagesAsync(); }

    private void BtnSelectAll_Click(object sender, RoutedEventArgs e)
    {
        if (_filtered.Count == 0) return;
        bool targetState = _filtered.Any(p => !p.IsSelected);
        foreach (var p in _filtered) p.IsSelected = targetState;
        UpdateSummaryFooter();
    }

    private async void BtnLaunch_Click(object sender, RoutedEventArgs e)
    {
        if (!EnsureConnected() || _isBusy) return;
        var targets = GetTargetPackages();
        if (targets.Count == 0)
        {
            MessageBox.Show("Select an application to launch.", "App Manager", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        await _adb.LaunchAppAsync(targets[0].PackageName);
    }

    private async void BtnInstall_Click(object sender, RoutedEventArgs e)
    {
        if (!EnsureConnected() || _isBusy) return;
        var dlg = new OpenFileDialog
        {
            Title = "Select Android Package(s) to Install",
            Filter = "Android Packages (*.apk;*.apks;*.xapk)|*.apk;*.apks;*.xapk|All Files (*.*)|*.*",
            Multiselect = true
        };
        if (dlg.ShowDialog() != true || dlg.FileNames.Length == 0) return;

        SetBusy(true, $"Installing {dlg.FileNames.Length} package(s)...");
        try
        {
            int ok = 0;
            foreach (string file in dlg.FileNames)
            {
                var r = await _adb.InstallApkAsync(file);
                if (r.Success) ok++;
            }
            _adb.LogMessage($"[INFO] Install batch finished: {ok}/{dlg.FileNames.Length} succeeded.");
            await LoadPackagesAsync();
        }
        finally { SetBusy(false, string.Empty); }
    }

    private async void BtnUninstall_Click(object sender, RoutedEventArgs e)
    {
        if (!EnsureConnected() || _isBusy) return;
        var targets = GetTargetPackages();
        if (targets.Count == 0) { MessageBox.Show("Select at least one application.", "App Manager", MessageBoxButton.OK, MessageBoxImage.Information); return; }

        string preview = string.Join("\n", targets.Take(8).Select(p => $"  • {p.AppName} ({p.PackageName})"));
        if (targets.Count > 8) preview += $"\n  ... and {targets.Count - 8} more";

        if (MessageBox.Show($"Uninstall {targets.Count} selected package(s) for current user (--user 0)?\n\n{preview}",
            "Confirm Uninstall", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

        SetBusy(true, "Uninstalling selected packages...");
        try
        {
            foreach (var p in targets)
                await _adb.UninstallPackageAsync(p.PackageName);
            await LoadPackagesAsync();
        }
        finally { SetBusy(false, string.Empty); }
    }

    private async void BtnExtract_Click(object sender, RoutedEventArgs e)
    {
        if (!EnsureConnected() || _isBusy) return;
        var targets = GetTargetPackages();
        if (targets.Count == 0) { MessageBox.Show("Select at least one application to extract.", "App Manager", MessageBoxButton.OK, MessageBoxImage.Information); return; }

        var dlg = new OpenFolderDialog { Title = "Select destination folder for extracted APK file(s)" };
        if (dlg.ShowDialog() != true) return;

        SetBusy(true, $"Extracting {targets.Count} APK(s)...");
        try
        {
            int ok = 0;
            foreach (var p in targets)
            {
                var r = await _adb.ExtractApkAsync(p.PackageName, dlg.FolderName);
                if (r.Success) ok++;
            }
            _adb.LogMessage($"[OK] Extracted {ok}/{targets.Count} package(s) to {dlg.FolderName}");
        }
        finally { SetBusy(false, string.Empty); }
    }

    private async void BtnDisable_Click(object sender, RoutedEventArgs e) => await ToggleStateAsync(false);
    private async void BtnEnable_Click(object sender, RoutedEventArgs e) => await ToggleStateAsync(true);

    private async Task ToggleStateAsync(bool enable)
    {
        if (!EnsureConnected() || _isBusy) return;
        var targets = GetTargetPackages();
        if (targets.Count == 0) return;

        SetBusy(true, enable ? "Enabling packages..." : "Disabling packages...");
        try
        {
            foreach (var p in targets)
            {
                if (enable) await _adb.EnablePackageAsync(p.PackageName);
                else await _adb.DisablePackageAsync(p.PackageName);
            }
            await LoadPackagesAsync();
        }
        finally { SetBusy(false, string.Empty); }
    }

    private async void BtnForceStop_Click(object sender, RoutedEventArgs e)
    {
        if (!EnsureConnected() || _isBusy) return;
        var targets = GetTargetPackages();
        if (targets.Count == 0) return;

        SetBusy(true, "Force stopping selected apps...");
        try
        {
            foreach (var p in targets)
                await _adb.ForceStopPackageAsync(p.PackageName);
            _adb.LogMessage($"[OK] Force-stop sent to {targets.Count} package(s).");
        }
        finally { SetBusy(false, string.Empty); }
    }

    private async void BtnClearData_Click(object sender, RoutedEventArgs e)
    {
        if (!EnsureConnected() || _isBusy) return;
        var targets = GetTargetPackages();
        if (targets.Count == 0) return;

        if (MessageBox.Show($"Clear all local app data and cache for {targets.Count} package(s)? This cannot be undone.",
            "Clear App Data", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

        SetBusy(true, "Clearing app data...");
        try
        {
            foreach (var p in targets)
                await _adb.ClearPackageDataAsync(p.PackageName);
        }
        finally { SetBusy(false, string.Empty); }
    }

    private void BtnClearCache_Click(object sender, RoutedEventArgs e)
    {
        _iconService.ClearCache();
        _adb.LogMessage("[INFO] Cleared app icon cache and reloading real icons...");
        if (!string.IsNullOrWhiteSpace(_adb.ActiveSerial) && !_isBusy)
            _ = LoadPackagesAsync();
    }

    private void CopyPackageName_Click(object sender, RoutedEventArgs e)
    {
        if (AppsGrid.SelectedItem is AppPackageInfo pkg)
            Clipboard.SetText(pkg.PackageName);
    }
}
