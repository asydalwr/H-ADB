using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using H_ADB.Models;
using H_ADB.Resources;
using H_ADB.Services;
using H_ADB.Windows;

namespace H_ADB.Controls;

public partial class PhoneTransferView : UserControl
{
    private readonly AdbService _adb;
    private readonly AppIconService _iconService;
    private readonly CompanionBridgeService _bridge;
    private readonly MigrationEngineService _engine;

    private readonly List<AppPackageInfo> _allApps = new();
    private readonly ObservableCollection<AppPackageInfo> _filteredApps = new();
    private readonly ObservableCollection<MigrationMediaCategory> _mediaCategories = new();
    private readonly ObservableCollection<RemoteFolderEntry> _customFolders = new();
    private readonly ObservableCollection<AccountChecklistItem> _accounts = new();
    private readonly ObservableCollection<MigrationItemResult> _reportResults = new();

    private List<ConnectedDeviceEntry> _authorizedDevices = new();
    private CancellationTokenSource? _cts;
    private CancellationTokenSource? _scanCts;
    private long _targetFreeBytes;
    private bool _isBusy;
    private bool _isScanningSource;
    private bool _suppressSelectionEvents;
    private string _deviceListSignature = string.Empty;
    private string? _loadedSourceSerial;
    private (int Ok, int Skip, int Fail)? _lastReportCounts;

    public PhoneTransferView(AdbService adb, AppIconService iconService)
    {
        _adb = adb;
        _iconService = iconService;
        _bridge = new CompanionBridgeService(adb);
        _engine = new MigrationEngineService(adb, _bridge);

        InitializeComponent();

        AppsGrid.ItemsSource = _filteredApps;
        MediaGrid.ItemsSource = _mediaCategories;
        CustomFoldersGrid.ItemsSource = _customFolders;
        AccountsGrid.ItemsSource = _accounts;
        ReportGrid.ItemsSource = _reportResults;

        InitializeMediaCategories();
        UpdateDualStatusDisplay();
        UpdateStorageGuard();
        UpdateEmptyHintsAndCounts();
        UpdateReportSummaryLabel();

        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
                MaybeAutoScanSource();
        };

        LocalizationService.Instance.LanguageChanged += (_, _) =>
        {
            foreach (var c in _mediaCategories) c.RefreshTitle();
            UpdateDualStatusDisplay();
            UpdateStorageGuard();
            UpdateEmptyHintsAndCounts();
            UpdateReportSummaryLabel();
            UpdatePauseButtonLabel();
        };
    }

    private void InitializeMediaCategories()
    {
        _mediaCategories.Add(new MigrationMediaCategory { Id = "photos", TitleKey = "MediaCatPhotos", RemotePaths = new[] { "/sdcard/DCIM", "/sdcard/Pictures" }, IsSelected = true });
        _mediaCategories.Add(new MigrationMediaCategory { Id = "videos", TitleKey = "MediaCatVideos", RemotePaths = new[] { "/sdcard/Movies" }, IsSelected = true });
        _mediaCategories.Add(new MigrationMediaCategory { Id = "audio", TitleKey = "MediaCatAudio", RemotePaths = new[] { "/sdcard/Music", "/sdcard/Recordings" }, IsSelected = false });
        _mediaCategories.Add(new MigrationMediaCategory { Id = "docs", TitleKey = "MediaCatDocs", RemotePaths = new[] { "/sdcard/Documents" }, IsSelected = true });
        _mediaCategories.Add(new MigrationMediaCategory { Id = "downloads", TitleKey = "MediaCatDownloads", RemotePaths = new[] { "/sdcard/Download" }, IsSelected = true });
        _mediaCategories.Add(new MigrationMediaCategory { Id = "whatsapp", TitleKey = "MediaCatWhatsApp", RemotePaths = new[] { "/sdcard/Android/media/com.whatsapp" }, IsSelected = true });

        foreach (var cat in _mediaCategories)
            cat.PropertyChanged += (_, _) => UpdateStorageGuard();
    }

    public void UpdateConnectedDevices(List<ConnectedDeviceEntry> devices)
    {
        _authorizedDevices = devices.Where(d => d.IsAuthorized).ToList();
        string newSig = string.Join("|", _authorizedDevices.Select(d => d.Serial));

        if (!string.Equals(newSig, _deviceListSignature, StringComparison.Ordinal))
        {
            _deviceListSignature = newSig;
            string? prevSrc = (CmbSource.SelectedItem as ConnectedDeviceEntry)?.Serial;
            string? prevDst = (CmbTarget.SelectedItem as ConnectedDeviceEntry)?.Serial;

            _suppressSelectionEvents = true;
            try
            {
                CmbSource.ItemsSource = null;
                CmbSource.ItemsSource = _authorizedDevices;
                CmbTarget.ItemsSource = null;
                CmbTarget.ItemsSource = _authorizedDevices;

                if (_authorizedDevices.Count >= 2)
                {
                    var srcMatch = _authorizedDevices.FirstOrDefault(d => string.Equals(d.Serial, prevSrc, StringComparison.OrdinalIgnoreCase))
                                   ?? _authorizedDevices[0];
                    CmbSource.SelectedItem = srcMatch;
                    CmbTarget.SelectedItem = _authorizedDevices.FirstOrDefault(d =>
                                                 string.Equals(d.Serial, prevDst, StringComparison.OrdinalIgnoreCase) &&
                                                 !string.Equals(d.Serial, srcMatch.Serial, StringComparison.OrdinalIgnoreCase))
                                             ?? _authorizedDevices.FirstOrDefault(d =>
                                                 !string.Equals(d.Serial, srcMatch.Serial, StringComparison.OrdinalIgnoreCase));
                }
                else if (_authorizedDevices.Count == 1)
                {
                    CmbSource.SelectedIndex = 0;
                    CmbTarget.SelectedIndex = -1;
                }
                else
                {
                    CmbSource.SelectedIndex = -1;
                    CmbTarget.SelectedIndex = -1;
                    _loadedSourceSerial = null;
                    _allApps.Clear();
                    _accounts.Clear();
                    _customFolders.Clear();
                    ApplyAppFilter();
                }
            }
            finally
            {
                _suppressSelectionEvents = false;
            }

            _ = RefreshTargetStorageAsync();
            if (IsVisible)
                MaybeAutoScanSource();
        }

        if (_authorizedDevices.Count >= 2)
        {
            BtnStartMig.IsEnabled = !_isBusy;
            BtnOneCable.IsEnabled = !_isBusy;
        }
        else if (_authorizedDevices.Count == 1)
        {
            BtnStartMig.IsEnabled = false;
            BtnOneCable.IsEnabled = !_isBusy;
        }
        else
        {
            BtnStartMig.IsEnabled = false;
            BtnOneCable.IsEnabled = false;
        }

        UpdateDualStatusDisplay();
    }

    private void UpdateDualStatusDisplay()
    {
        var loc = LocalizationService.Instance;
        if (_authorizedDevices.Count >= 2)
        {
            DualStatusDot.Fill = new SolidColorBrush(Color.FromRgb(0x10, 0xB9, 0x81));
            LblDualStatus.Text = string.Format(loc["DualReadyFmt"], _authorizedDevices.Count);
        }
        else if (_authorizedDevices.Count == 1)
        {
            DualStatusDot.Fill = new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));
            LblDualStatus.Text = string.Format(loc["DualSingleFmt"], _authorizedDevices[0].DisplayName);
        }
        else
        {
            DualStatusDot.Fill = new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x80));
            LblDualStatus.Text = loc["DualNone"];
        }
        LblDualStatus.ToolTip = LblDualStatus.Text;
    }

    private async void DeviceSelection_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelectionEvents) return;
        await RefreshTargetStorageAsync();
        if (ReferenceEquals(sender, CmbSource) && IsVisible)
            MaybeAutoScanSource();
    }

    private void MaybeAutoScanSource()
    {
        if (_isBusy || _isScanningSource) return;
        if (CmbSource.SelectedItem is not ConnectedDeviceEntry src || !src.IsAuthorized) return;
        if (string.Equals(_loadedSourceSerial, src.Serial, StringComparison.OrdinalIgnoreCase) && _allApps.Count > 0)
            return;

        _ = ScanSourceAsync(src, forceRefresh: false);
    }

    private async Task RefreshTargetStorageAsync()
    {
        if (CmbTarget.SelectedItem is not ConnectedDeviceEntry dst)
        {
            _targetFreeBytes = 0;
            UpdateStorageGuard();
            return;
        }
        var (free, _) = await _engine.GetDeviceStorageAsync(dst.Serial);
        _targetFreeBytes = free;
        UpdateStorageGuard();
    }

    private long CalculateSelectedEstimatedBytes()
    {
        long appBytes = _allApps.Where(a => a.IsSelected).Sum(a => Math.Max(0, a.SizeBytes));
        long mediaBytes = _mediaCategories.Where(m => m.IsSelected).Sum(m => Math.Max(0, m.EstimatedBytes));
        long customBytes = _customFolders.Where(f => f.IsSelected).Sum(f => Math.Max(0, f.SizeBytes));
        return appBytes + mediaBytes + customBytes;
    }

    private void UpdateStorageGuard()
    {
        long selected = CalculateSelectedEstimatedBytes();
        string selStr = AppPackageInfo.FormatBytes(selected);
        string freeStr = _targetFreeBytes > 0 ? AppPackageInfo.FormatBytes(_targetFreeBytes) : "—";
        var loc = LocalizationService.Instance;

        if (_targetFreeBytes > 0 && selected > _targetFreeBytes)
        {
            LblStorageGuard.Foreground = new SolidColorBrush(Color.FromRgb(0xF8, 0x71, 0x71));
            LblStorageGuard.Text = $"{loc["StorageGuardWarn"]} ({selStr} > {freeStr})";
            StorageGuardBar.Foreground = new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44));
            StorageGuardBar.Value = 100;
        }
        else
        {
            LblStorageGuard.Foreground = new SolidColorBrush(Color.FromRgb(0x6E, 0xE7, 0xB7));
            LblStorageGuard.Text = $"{loc["LblSelectedSize"]}: {selStr}  |  {loc["LblTargetFree"]}: {freeStr}";
            StorageGuardBar.Foreground = new SolidColorBrush(Color.FromRgb(0x10, 0xB9, 0x81));
            StorageGuardBar.Value = _targetFreeBytes > 0 ? Math.Clamp(100.0 * selected / _targetFreeBytes, 0, 100) : 0;
        }
        LblStorageGuard.ToolTip = LblStorageGuard.Text;
    }

    private void UpdateEmptyHintsAndCounts()
    {
        int selectedApps = _filteredApps.Count(a => a.IsSelected);
        LblAppsCount.Text = $"{selectedApps} / {_filteredApps.Count}";
        LblAppsEmpty.Visibility = _filteredApps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        LblCustomFoldersEmpty.Visibility = _customFolders.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        LblAccountsEmpty.Visibility = _accounts.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        LblReportEmpty.Visibility = _reportResults.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void IncludeSysUpdates_Changed(object sender, RoutedEventArgs e)
        => ApplyAppFilter();

    private void UpdateReportSummaryLabel()
    {
        var loc = LocalizationService.Instance;
        if (_lastReportCounts is { } c)
            LblReportSummary.Text = string.Format(loc["TransferSummaryFmt"], c.Ok, c.Skip, c.Fail);
        else
            LblReportSummary.Text = loc["NoMigrationRun"];
    }

    private async void ScanSource_Click(object sender, RoutedEventArgs e)
    {
        if (CmbSource.SelectedItem is not ConnectedDeviceEntry src)
        {
            MessageBox.Show("Select a Source device first.", "Scan Source", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        await ScanSourceAsync(src, forceRefresh: true);
    }

    private async Task ScanSourceAsync(ConnectedDeviceEntry src, bool forceRefresh)
    {
        if (!forceRefresh && _isScanningSource) return;

        _scanCts?.Cancel();
        _scanCts?.Dispose();
        _scanCts = new CancellationTokenSource();
        var ct = _scanCts.Token;

        _isScanningSource = true;
        BtnScanSource.IsEnabled = false;
        var loc = LocalizationService.Instance;
        LblTransferStatus.Text = string.Format(loc["StatusScanningApps"], src.DisplayName);

        try
        {
            // 1. Load installed apps fast and show immediately in AppsGrid
            var pkgs = await _adb.GetInstalledPackagesAsync(src.Serial, null, ct);
            ct.ThrowIfCancellationRequested();

            _allApps.Clear();
            foreach (var p in pkgs.Where(x => x.PackageType is AppPackageType.User or AppPackageType.SystemUpdate))
            {
                p.IsSelected = p.PackageType == AppPackageType.User;
                p.Icon = _iconService.GetImmediateIcon(p);
                string? lbl = _iconService.GetCachedLabel(p.CacheKey);
                if (!string.IsNullOrWhiteSpace(lbl)) p.AppName = lbl;
                p.PropertyChanged += (_, ev) =>
                {
                    if (ev.PropertyName == nameof(AppPackageInfo.IsSelected))
                    {
                        UpdateStorageGuard();
                        UpdateEmptyHintsAndCounts();
                    }
                };
                _allApps.Add(p);
            }

            _loadedSourceSerial = src.Serial;
            ApplyAppFilter();
            UpdateStorageGuard();

            int shown = _filteredApps.Count;
            int sel = _filteredApps.Count(a => a.IsSelected);
            LblTransferStatus.Text = string.Format(loc["StatusAppsLoaded"], shown, sel);

            // Start async high-speed icon & real label extraction
            _ = _iconService.ExtractBatchAsync(_allApps, src.Serial, 6, (p, meta) =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (meta.Icon != null) p.Icon = meta.Icon;
                    if (!string.IsNullOrWhiteSpace(meta.RealLabel)) p.AppName = meta.RealLabel;
                });
            }, null, ct);

            // 2. Load Accounts checklist
            var accs = await _engine.GetRegisteredAccountsAsync(src.Serial, ct);
            ct.ThrowIfCancellationRequested();
            _accounts.Clear();
            foreach (var a in accs) _accounts.Add(a);
            UpdateEmptyHintsAndCounts();

            // 3. Media category sizes in background without delaying app list
            await Task.WhenAll(_mediaCategories.Select(async cat =>
            {
                long sz = await _engine.EstimateRemotePathsBytesAsync(src.Serial, cat.RemotePaths, ct);
                cat.EstimatedBytes = sz;
            }));

            await RefreshTargetStorageAsync();
            UpdateStorageGuard();
            LblTransferStatus.Text = string.Format(loc["StatusScanDone"], _allApps.Count(a => a.PackageType == AppPackageType.User), _accounts.Count);
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer Source scan
        }
        catch (Exception ex)
        {
            LblTransferStatus.Text = string.Format(loc["StatusScanFailed"], ex.Message);
            _adb.LogMessage($"[ERROR] PhoneTransfer scan failed: {ex.Message}");
        }
        finally
        {
            _isScanningSource = false;
            BtnScanSource.IsEnabled = !_isBusy;
        }
    }

    private async void BrowseSdcard_Click(object sender, RoutedEventArgs e)
    {
        if (CmbSource.SelectedItem is not ConnectedDeviceEntry src) return;
        LblTransferStatus.Text = "Scanning /sdcard folders on Source...";
        var folders = await _engine.ListSdcardFoldersAsync(src.Serial);
        _customFolders.Clear();
        foreach (var f in folders)
        {
            f.PropertyChanged += (_, _) => UpdateStorageGuard();
            _customFolders.Add(f);
        }
        UpdateStorageGuard();
        UpdateEmptyHintsAndCounts();
        LblTransferStatus.Text = $"Found {_customFolders.Count} folder(s) under /sdcard.";
    }

    private void ApplyAppFilter()
    {
        string q = TxtAppSearch.Text.Trim();
        bool includeSysUpdates = ChkIncludeSysUpdates?.IsChecked == true;
        _filteredApps.Clear();
        foreach (var a in _allApps)
        {
            if (a.PackageType == AppPackageType.SystemUpdate && !includeSysUpdates)
                continue;
            if (string.IsNullOrEmpty(q) ||
                a.AppName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                a.PackageName.Contains(q, StringComparison.OrdinalIgnoreCase))
                _filteredApps.Add(a);
        }
        UpdateEmptyHintsAndCounts();
    }

    private void TxtAppSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        LblAppSearchHint.Visibility = string.IsNullOrEmpty(TxtAppSearch.Text) ? Visibility.Visible : Visibility.Collapsed;
        ApplyAppFilter();
    }

    private void AppsSelectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var a in _filteredApps) a.IsSelected = true;
        UpdateStorageGuard();
        UpdateEmptyHintsAndCounts();
    }

    private void AppsClearAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var a in _filteredApps) a.IsSelected = false;
        UpdateStorageGuard();
        UpdateEmptyHintsAndCounts();
    }

    private void MediaSelectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var m in _mediaCategories) m.IsSelected = true;
        UpdateStorageGuard();
    }

    private void MediaClearAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var m in _mediaCategories) m.IsSelected = false;
        UpdateStorageGuard();
    }

    private void SwapDevices_Click(object sender, RoutedEventArgs e)
    {
        if (CmbSource.Items.Count < 2) return;
        int s = CmbSource.SelectedIndex;
        int t = CmbTarget.SelectedIndex;
        _suppressSelectionEvents = true;
        try
        {
            CmbSource.SelectedIndex = t;
            CmbTarget.SelectedIndex = s;
        }
        finally
        {
            _suppressSelectionEvents = false;
        }
        _ = RefreshTargetStorageAsync();
        MaybeAutoScanSource();
    }

    private async void WirelessInline_Click(object sender, RoutedEventArgs e)
    {
        var owner = Window.GetWindow(this);
        var dlg = new WirelessConnectWindow(_adb) { Owner = owner };
        if (dlg.ShowDialog() == true)
        {
            var devs = await _adb.GetConnectedDevicesAsync(true);
            UpdateConnectedDevices(devs);
        }
    }

    private async void DeployHelper_Click(object sender, RoutedEventArgs e)
    {
        if (CmbSource.SelectedItem is not ConnectedDeviceEntry src) return;
        LblHelperStatus.Text = "Deploying H-ADB Helper APK...";
        bool srcOk = await _bridge.EnsureInstalledAndStartedAsync(src.Serial, 27191);
        bool dstOk = true;
        if (CmbTarget.SelectedItem is ConnectedDeviceEntry dst && dst.Serial != src.Serial)
            dstOk = await _bridge.EnsureInstalledAndStartedAsync(dst.Serial, 27192);

        if (srcOk)
        {
            var p = await _bridge.PingAsync(27191);
            LblHelperStatus.Text = $"Source Helper Ready (SDK {p.Sdk}, ContactsPerm={p.ContactsPerm}, SmsPerm={p.SmsPerm}, CallsPerm={p.CallsPerm})"
                                   + (dstOk && CmbTarget.SelectedItem != null ? " | Target Helper Ready" : "");
        }
        else
        {
            LblHelperStatus.Text = "Could not connect to H-ADB Helper. Open H-ADB Helper on phone and grant permissions.";
        }
    }

    private async void RequestTargetSmsRole_Click(object sender, RoutedEventArgs e)
    {
        if (CmbTarget.SelectedItem is not ConnectedDeviceEntry dst)
        {
            MessageBox.Show("Select a Target device first.", "Target Required", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        await _bridge.RequestDefaultSmsRoleAsync(dst.Serial);
        LblHelperStatus.Text = "Prompted Target phone for temporary Default SMS role.";
    }

    private async void OpenAddAccountTarget_Click(object sender, RoutedEventArgs e)
    {
        if (CmbTarget.SelectedItem is not ConnectedDeviceEntry dst)
        {
            MessageBox.Show("Select a Target device first.", "Target Required", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        await _engine.OpenAddAccountOnTargetAsync(dst.Serial);
    }

    private MigrationPlan BuildCurrentPlan(string srcSerial, string dstSerial)
    {
        return new MigrationPlan
        {
            SourceSerial = srcSerial,
            TargetSerial = dstSerial,
            SelectedApps = _allApps.Where(a => a.IsSelected).ToList(),
            MigrateContacts = ChkContacts.IsChecked == true,
            MigrateSms = ChkSms.IsChecked == true,
            MigrateCallLogs = ChkCalls.IsChecked == true,
            UseCompanionHelper = ChkUseHelper.IsChecked == true,
            MediaCategories = _mediaCategories.Where(m => m.IsSelected).ToList(),
            CustomFolders = _customFolders.Where(f => f.IsSelected).ToList(),
            MigrateSafeSettings = ChkSafeSettings.IsChecked == true,
            EstimatedTotalBytes = CalculateSelectedEstimatedBytes()
        };
    }

    private async void StartMigration_Click(object sender, RoutedEventArgs e)
    {
        if (CmbSource.SelectedItem is not ConnectedDeviceEntry src || CmbTarget.SelectedItem is not ConnectedDeviceEntry dst)
        {
            MessageBox.Show("Select both Source and Target devices.", "Migration", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (string.Equals(src.Serial, dst.Serial, StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show("Source and Target cannot be the same device.", "Migration", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var plan = BuildCurrentPlan(src.Serial, dst.Serial);
        await RunPlanAsync(plan);
    }

    private async void OneCableClone_Click(object sender, RoutedEventArgs e)
    {
        if (CmbSource.SelectedItem is not ConnectedDeviceEntry src) return;
        string srcSerial = src.Serial;

        string stageDir = Path.Combine(Path.GetTempPath(), $"HADB_1Cable_{Guid.NewGuid():N}");
        Directory.CreateDirectory(stageDir);

        _cts = new CancellationTokenSource();
        SetBusy(true);
        try
        {
            LblTransferStatus.Text = $"1-Cable Auto Clone: staging data from {srcSerial}...";
            var selectedApps = _allApps.Where(a => a.IsSelected).ToList();
            string apkDir = Path.Combine(stageDir, "APKs");
            Directory.CreateDirectory(apkDir);

            for (int i = 0; i < selectedApps.Count; i++)
            {
                _cts.Token.ThrowIfCancellationRequested();
                ProgApps.Value = 100.0 * (i + 1) / Math.Max(1, selectedApps.Count);
                LblTransferStatus.Text = $"Pulling app ({i + 1}/{selectedApps.Count}): {selectedApps[i].AppName}";
                await _adb.ExtractApkAsync(selectedApps[i].PackageName, apkDir, srcSerial, _cts.Token);
            }

            if (ChkContacts.IsChecked == true)
            {
                var (contacts, _) = await _adb.QueryContactsAsync(srcSerial, _cts.Token);
                if (contacts.Count > 0) await _adb.ExportContactsToVcfAsync(contacts, Path.Combine(stageDir, "contacts.vcf"));
            }

            var mediaPaths = _mediaCategories.Where(m => m.IsSelected).SelectMany(m => m.RemotePaths).ToList();
            for (int i = 0; i < mediaPaths.Count; i++)
            {
                _cts.Token.ThrowIfCancellationRequested();
                ProgMedia.Value = 100.0 * (i + 1) / Math.Max(1, mediaPaths.Count);
                if (await _adb.RemotePathExistsAsync(mediaPaths[i], srcSerial, _cts.Token))
                {
                    string dstLocal = Path.Combine(stageDir, Path.GetFileName(mediaPaths[i]));
                    Directory.CreateDirectory(dstLocal);
                    await _adb.PullPathAsync(mediaPaths[i], dstLocal, srcSerial, _cts.Token);
                }
            }

            LblTransferStatus.Text = $"Source staged! Unplug {srcSerial} and connect the NEW target phone via USB...";
            string? targetSerial = null;
            while (!_cts.Token.IsCancellationRequested)
            {
                await Task.Delay(1500, _cts.Token);
                var devs = await _adb.GetConnectedDevicesAsync(false, _cts.Token);
                var cand = devs.FirstOrDefault(d => d.IsAuthorized && !string.Equals(d.Serial, srcSerial, StringComparison.OrdinalIgnoreCase));
                if (cand != null) { targetSerial = cand.Serial; break; }
            }

            if (targetSerial != null)
            {
                LblTransferStatus.Text = $"Target {targetSerial} connected! Pushing staged apps & data...";
                foreach (var apk in Directory.GetFiles(apkDir, "*.apk", SearchOption.TopDirectoryOnly))
                    await _adb.ExecuteAsync($"install -r \"{apk}\"", targetSerial, true, true, 180, _cts.Token);
                foreach (var splitDir in Directory.GetDirectories(apkDir, "*_splits"))
                {
                    var splits = Directory.GetFiles(splitDir, "*.apk");
                    if (splits.Length > 0)
                        await _adb.ExecuteAsync("install-multiple -r " + string.Join(" ", splits.Select(s => $"\"{s}\"")), targetSerial, true, true, 240, _cts.Token);
                }
                string vcf = Path.Combine(stageDir, "contacts.vcf");
                if (File.Exists(vcf)) await _adb.ImportVcfToDeviceAsync(vcf, targetSerial, _cts.Token);

                foreach (string sub in Directory.GetDirectories(stageDir).Where(d => !d.EndsWith("APKs", StringComparison.OrdinalIgnoreCase)))
                    await _adb.PushPathAsync(sub, "/sdcard", targetSerial, _cts.Token);

                LblTransferStatus.Text = $"1-Cable Auto Clone complete onto {targetSerial}!";
            }
        }
        catch (OperationCanceledException)
        {
            LblTransferStatus.Text = "1-Cable Auto Clone cancelled.";
        }
        finally
        {
            try { Directory.Delete(stageDir, true); } catch { }
            SetBusy(false);
            _cts?.Dispose();
            _cts = null;
        }
    }

    private async Task RunPlanAsync(MigrationPlan plan)
    {
        _cts = new CancellationTokenSource();
        _engine.SetPaused(false);
        SetBusy(true);
        _reportResults.Clear();
        _lastReportCounts = null;
        UpdateEmptyHintsAndCounts();
        UpdateReportSummaryLabel();

        var prog = new Progress<MigrationProgressSnapshot>(s =>
        {
            ProgApps.Value = s.AppsPercent;
            ProgMsgs.Value = s.MessagesPercent;
            ProgMedia.Value = s.MediaPercent;
            ProgOverall.Value = s.OverallPercent;
            LblTransferStatus.Text = $"{s.CurrentStage}: {s.CurrentItem}";
            LblSpeedEta.Text = $"{s.SpeedMbps:0.00} MB/s  |  ETA: {s.EtaDisplay}";
        });

        try
        {
            var results = await _engine.ExecuteMigrationAsync(plan, prog, _cts.Token);
            foreach (var r in results) _reportResults.Add(r);

            int ok = results.Count(r => r.Outcome == MigrationItemOutcome.Succeeded);
            int skip = results.Count(r => r.Outcome == MigrationItemOutcome.Skipped);
            int fail = results.Count(r => r.Outcome == MigrationItemOutcome.Failed);

            _lastReportCounts = (ok, skip, fail);
            UpdateEmptyHintsAndCounts();
            UpdateReportSummaryLabel();
            BtnRetryFailed.IsEnabled = fail > 0;
            ProgOverall.Value = 100;
            LblTransferStatus.Text = $"Migration finished — {ok} succeeded, {skip} skipped, {fail} failed.";
            MigTabs.SelectedItem = TabReport;
        }
        catch (OperationCanceledException)
        {
            LblTransferStatus.Text = "Migration cancelled by user.";
        }
        finally
        {
            _engine.SetPaused(false);
            SetBusy(false);
            _cts?.Dispose();
            _cts = null;
        }
    }

    private async void RetryFailed_Click(object sender, RoutedEventArgs e)
    {
        if (CmbSource.SelectedItem is not ConnectedDeviceEntry src || CmbTarget.SelectedItem is not ConnectedDeviceEntry dst) return;
        var failed = _reportResults.Where(r => r.Outcome == MigrationItemOutcome.Failed).ToList();
        if (failed.Count == 0) return;

        var retryPlan = new MigrationPlan
        {
            SourceSerial = src.Serial,
            TargetSerial = dst.Serial,
            SelectedApps = _allApps.Where(a => failed.Any(f => f.Category == "App" && f.ItemKey == a.PackageName)).ToList(),
            MigrateContacts = failed.Any(f => f.Category == "Contacts"),
            MigrateSms = failed.Any(f => f.Category == "Messages"),
            MigrateCallLogs = failed.Any(f => f.Category == "CallLogs"),
            UseCompanionHelper = ChkUseHelper.IsChecked == true,
            MediaCategories = _mediaCategories.Where(m => failed.Any(f => f.Category == "Media" && f.ItemKey == m.Id)).ToList(),
            CustomFolders = _customFolders.Where(c => failed.Any(f => f.Category == "CustomFolder" && f.ItemKey == c.FullPath)).ToList(),
            MigrateSafeSettings = false
        };
        await RunPlanAsync(retryPlan);
    }

    private void PauseResume_Click(object sender, RoutedEventArgs e)
    {
        _engine.SetPaused(!_engine.IsPaused);
        UpdatePauseButtonLabel();
    }

    private void UpdatePauseButtonLabel()
    {
        var loc = LocalizationService.Instance;
        BtnPause.Content = _engine.IsPaused ? loc["BtnResume"] : loc["BtnPause"];
    }

    private void SkipCurrent_Click(object sender, RoutedEventArgs e) => _engine.SkipCurrentItem();
    private void Cancel_Click(object sender, RoutedEventArgs e) => _cts?.Cancel();

    private void SetBusy(bool busy)
    {
        _isBusy = busy;
        BtnStartMig.IsEnabled = !busy && _authorizedDevices.Count >= 2;
        BtnOneCable.IsEnabled = !busy && _authorizedDevices.Count >= 1;
        BtnScanSource.IsEnabled = !busy;
        BtnPause.IsEnabled = busy;
        BtnSkip.IsEnabled = busy;
        BtnCancel.IsEnabled = busy;
        UpdatePauseButtonLabel();
    }
}
