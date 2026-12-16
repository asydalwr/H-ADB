using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using H_ADB.Controls;
using H_ADB.Models;
using H_ADB.Resources;
using H_ADB.Services;
using H_ADB.Windows;
using Microsoft.Win32;

namespace H_ADB;

public partial class MainWindow : Window
{
    private readonly AdbService _adbService;
    private readonly DeviceMonitorService _monitorService;
    private readonly AppIconService _iconService;

    private readonly AppManagerView _appManagerView;
    private readonly DataBackupView _dataBackupView;
    private readonly ContactsBackupView _contactsBackupView;
    private readonly PhoneTransferView _phoneTransferView;
    private readonly AdwareScannerView _adwareScannerView;
    private readonly SideloadView _sideloadView;
    private readonly ScreenMirrorView _screenMirrorView;
    private readonly DeviceToolboxView _deviceToolboxView;
    private readonly UserControl[] _views;
    private readonly Button[] _navButtons;
    private readonly StringBuilder _logPlainBuffer = new();
    private bool _isCustomMaximized;
    private Rect _restoreBounds;
    private int _activeTab;

    public MainWindow(AdbService adbService, DeviceMonitorService monitorService)
    {
        _adbService = adbService;
        _monitorService = monitorService;
        _iconService = new AppIconService(_adbService);

        InitializeComponent();
        ApplyResponsiveStartupBounds();

        _appManagerView = new AppManagerView(_adbService, _iconService);
        _dataBackupView = new DataBackupView(_adbService);
        _contactsBackupView = new ContactsBackupView(_adbService);
        _phoneTransferView = new PhoneTransferView(_adbService);
        _adwareScannerView = new AdwareScannerView(_adbService);
        _sideloadView = new SideloadView(_adbService);
        _screenMirrorView = new ScreenMirrorView(_adbService);
        _screenMirrorView.RequestFocusMirrorTab += () => SwitchToTab(6);
        _deviceToolboxView = new DeviceToolboxView(_adbService);

        _views = new UserControl[]
        {
            _appManagerView,
            _dataBackupView,
            _contactsBackupView,
            _phoneTransferView,
            _adwareScannerView,
            _sideloadView,
            _screenMirrorView,
            _deviceToolboxView
        };

        _navButtons = new[] { NavBtn0, NavBtn1, NavBtn2, NavBtn3, NavBtn4, NavBtn5, NavBtn6, NavBtn7 };

        _adbService.OnCommandLogged += line => Dispatcher.BeginInvoke(() => AppendConsoleLog(line));
        _monitorService.OnTelemetryUpdated += (info, list, serverUp) =>
            Dispatcher.BeginInvoke(() => HandleTelemetryUpdated(info, list, serverUp));

        LocalizationService.Instance.LanguageChanged += (_, _) =>
        {
            HandleTelemetryUpdated(_monitorService.CurrentDevice, _monitorService.ConnectedDevices, _monitorService.IsAdbServerRunning);
        };

        SwitchToTab(0);
        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        _adbService.LogMessage("H-ADB v1.0.0 — Android Servicing & Mirroring Utility initialized (100% Local / Offline-First).");
        if (_adbService.IsAdbAvailable)
            _adbService.LogMessage($"[OK] ADB servicing engine ready ({_adbService.AdbExecutablePath}).");
        else
            _adbService.LogMessage("[WARN] ADB engine (adb.exe) not found in ./platform-tools or system PATH.");

        HandleTelemetryUpdated(_monitorService.CurrentDevice, _monitorService.ConnectedDevices, _monitorService.IsAdbServerRunning);
    }

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        try { _screenMirrorView.Dispose(); } catch { }
        try { _deviceToolboxView.Dispose(); } catch { }
        try { _monitorService.Dispose(); } catch { }
        ProcessTracker.CleanupAll();
    }

    private void ApplyResponsiveStartupBounds()
    {
        var work = SystemParameters.WorkArea;
        double w = Math.Max(MinWidth, Math.Min(1200, work.Width * 0.86));
        double h = Math.Max(MinHeight, Math.Min(735, work.Height * 0.89));
        Width = w;
        Height = h;
        Left = work.Left + Math.Max(0, (work.Width - w) / 2);
        Top = work.Top + Math.Max(0, (work.Height - h) / 2);
    }

    private void SwitchToTab(int idx)
    {
        if (idx < 0 || idx >= _views.Length) return;
        _activeTab = idx;
        WorkspaceHost.Content = _views[idx];
        for (int i = 0; i < _navButtons.Length; i++)
            _navButtons[i].Style = (Style)FindResource(i == idx ? "PrimaryButton" : "DarkButton");
    }

    private void NavBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && int.TryParse(btn.Tag?.ToString(), out int idx))
            SwitchToTab(idx);
    }

    private void HandleTelemetryUpdated(DeviceInfo info, List<ConnectedDeviceEntry> devices, bool serverRunning)
    {
        var loc = LocalizationService.Instance;

        if (!_adbService.IsAdbAvailable)
            LblAdbStatus.Text = loc["AdbMissing"];
        else
            LblAdbStatus.Text = serverRunning ? loc["AdbRunning"] : loc["AdbStopped"];

        // Rebuild Active Device submenu
        MenuSelectDevice.Items.Clear();
        if (devices.Count == 0)
        {
            MenuSelectDevice.Items.Add(new MenuItem { Header = loc["StateDisconnected"], IsEnabled = false });
        }
        else
        {
            foreach (var d in devices)
            {
                var mi = new MenuItem
                {
                    Header = d.DisplayName,
                    IsCheckable = true,
                    IsChecked = string.Equals(d.Serial, _adbService.ActiveSerial, StringComparison.OrdinalIgnoreCase)
                };
                mi.Click += async (_, _) =>
                {
                    _adbService.ActiveSerial = d.Serial;
                    _adbService.LogMessage($"[INFO] Switched active ADB target to: {d.Serial}");
                    await _monitorService.RefreshNowAsync(true);
                };
                MenuSelectDevice.Items.Add(mi);
            }
        }

        if (!info.IsConnected)
        {
            StatusDot.Fill = new SolidColorBrush(Color.FromRgb(0xC0, 0x39, 0x2B));
            ConnBadge.Background = new SolidColorBrush(Color.FromRgb(0x2E, 0x19, 0x1C));
            ConnBadge.BorderBrush = new SolidColorBrush(Color.FromRgb(0x7B, 0x24, 0x1C));
            LblConnState.Foreground = new SolidColorBrush(Color.FromRgb(0xFC, 0xA5, 0xA5));
            LblConnState.Text = loc["StateDisconnected"];
            LblTelemetry.Text = loc["TelemetryNoDevice"];
        }
        else if (info.IsSideload)
        {
            StatusDot.Fill = new SolidColorBrush(Color.FromRgb(0x60, 0xA5, 0xFA));
            ConnBadge.Background = new SolidColorBrush(Color.FromRgb(0x1B, 0x28, 0x3C));
            ConnBadge.BorderBrush = new SolidColorBrush(Color.FromRgb(0x2B, 0x4F, 0x8A));
            LblConnState.Foreground = new SolidColorBrush(Color.FromRgb(0x93, 0xC5, 0xFD));
            LblConnState.Text = loc["StateSideload"];
            LblTelemetry.Text = $"Device: {info.DisplayModel}  |  Mode: ADB Sideload  |  Serial: {info.Serial}";
        }
        else if (info.IsRecovery)
        {
            StatusDot.Fill = new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));
            ConnBadge.Background = new SolidColorBrush(Color.FromRgb(0x2B, 0x21, 0x15));
            ConnBadge.BorderBrush = new SolidColorBrush(Color.FromRgb(0x92, 0x40, 0x0E));
            LblConnState.Foreground = new SolidColorBrush(Color.FromRgb(0xFD, 0xBA, 0x74));
            LblConnState.Text = loc["StateRecovery"];
            LblTelemetry.Text = $"Device: {info.DisplayModel}  |  Mode: Recovery  |  Serial: {info.Serial}";
        }
        else if (!info.IsAuthorized)
        {
            StatusDot.Fill = new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));
            ConnBadge.Background = new SolidColorBrush(Color.FromRgb(0x2B, 0x21, 0x15));
            ConnBadge.BorderBrush = new SolidColorBrush(Color.FromRgb(0x92, 0x40, 0x0E));
            LblConnState.Foreground = new SolidColorBrush(Color.FromRgb(0xFD, 0xBA, 0x74));
            LblConnState.Text = loc["StateUnauthorized"];
            LblTelemetry.Text = loc["TelemetryUnauthorized"];
        }
        else
        {
            StatusDot.Fill = new SolidColorBrush(Color.FromRgb(0x2E, 0xCC, 0x71));
            ConnBadge.Background = new SolidColorBrush(Color.FromRgb(0x12, 0x26, 0x1C));
            ConnBadge.BorderBrush = new SolidColorBrush(Color.FromRgb(0x10, 0xB9, 0x81));
            LblConnState.Foreground = new SolidColorBrush(Color.FromRgb(0x6E, 0xE7, 0xB7));
            LblConnState.Text = loc["StateConnected"];

            string bat = info.BatteryLevel >= 0 ? $"{info.BatteryLevel}%" : "N/A";
            string root = info.IsRooted ? "Yes" : "No";
            LblTelemetry.Text = $"{info.DisplayModel}  |  OS: Android {info.FriendlyAndroidVersion} (API {info.SdkLevel})  |  CPU: {info.CpuAbi}  |  Serial: {info.Serial}  |  Battery: {bat}  |  Root: {root}";
        }

        _appManagerView.OnDeviceTelemetryChanged(info);
        _phoneTransferView.UpdateConnectedDevices(devices);
        _sideloadView.OnDeviceTelemetryChanged(info);
        _screenMirrorView.OnDeviceTelemetryChanged(info);
        _deviceToolboxView.OnDeviceTelemetryChanged(info);
    }

    private void AppendConsoleLog(string line)
    {
        _logPlainBuffer.AppendLine(line);
        if (RtbConsole.Document.Blocks.Count > 1200)
        {
            RtbConsole.Document.Blocks.Clear();
            _logPlainBuffer.Clear();
            RtbConsole.Document.Blocks.Add(new Paragraph(new Run("[INFO] Console log buffer auto-trimmed.")) { Margin = new Thickness(0) });
        }

        Color c = Color.FromRgb(0xD0, 0xD5, 0xDD);
        if (line.Contains("> adb", StringComparison.Ordinal)) c = Color.FromRgb(0x60, 0xA5, 0xFA);
        else if (line.Contains("[OK]", StringComparison.Ordinal)) c = Color.FromRgb(0x2E, 0xCC, 0x71);
        else if (line.Contains("[WARN]", StringComparison.Ordinal)) c = Color.FromRgb(0xF5, 0x9E, 0x0B);
        else if (line.Contains("[ERROR]", StringComparison.Ordinal) || line.Contains("[STDERR]", StringComparison.Ordinal))
            c = Color.FromRgb(0xF8, 0x71, 0x71);

        var p = new Paragraph(new Run(line) { Foreground = new SolidColorBrush(c) }) { Margin = new Thickness(0, 1, 0, 1) };
        RtbConsole.Document.Blocks.Add(p);
        RtbConsole.ScrollToEnd();
    }

    private void ClearLog_Click(object sender, RoutedEventArgs e)
    {
        RtbConsole.Document.Blocks.Clear();
        _logPlainBuffer.Clear();
    }

    private void ExportLog_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Title = "Export ADB Terminal Log",
            Filter = "Log File (*.log)|*.log|Text File (*.txt)|*.txt",
            FileName = $"HADB_Log_{DateTime.Now:yyyyMMdd_HHmmss}.log"
        };
        if (dlg.ShowDialog() != true) return;
        File.WriteAllText(dlg.FileName, _logPlainBuffer.ToString());
        _adbService.LogMessage($"[OK] Exported terminal log to: {dlg.FileName}");
    }

    private void LangToggle_Click(object sender, RoutedEventArgs e)
        => LocalizationService.Instance.ToggleLanguage();

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) ToggleMaximize();
        else if (e.ChangedButton == MouseButton.Left) DragMove();
    }

    private void Min_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Max_Click(object sender, RoutedEventArgs e) => ToggleMaximize();
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void ToggleMaximize()
    {
        if (_isCustomMaximized)
        {
            _isCustomMaximized = false;
            Left = _restoreBounds.Left;
            Top = _restoreBounds.Top;
            Width = _restoreBounds.Width;
            Height = _restoreBounds.Height;
            BtnMax.Content = "☐";
        }
        else
        {
            _restoreBounds = new Rect(Left, Top, Width, Height);
            _isCustomMaximized = true;
            var work = SystemParameters.WorkArea;
            Left = work.Left;
            Top = work.Top;
            Width = work.Width;
            Height = work.Height;
            BtnMax.Content = "❐";
        }
    }

    private void TxtCmdInput_TextChanged(object sender, TextChangedEventArgs e)
        => LblCmdPlaceholder.Visibility = string.IsNullOrEmpty(TxtCmdInput.Text) ? Visibility.Visible : Visibility.Collapsed;

    private async void TxtCmdInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await ExecuteInteractiveCmdAsync();
        }
    }

    private async void RunCmd_Click(object sender, RoutedEventArgs e)
        => await ExecuteInteractiveCmdAsync();

    private async System.Threading.Tasks.Task ExecuteInteractiveCmdAsync()
    {
        string raw = TxtCmdInput.Text.Trim();
        if (string.IsNullOrEmpty(raw)) return;
        if (raw.StartsWith("adb ", StringComparison.OrdinalIgnoreCase))
            raw = raw[4..].Trim();

        TxtCmdInput.Clear();
        bool useSerial = !raw.StartsWith("devices", StringComparison.OrdinalIgnoreCase) &&
                         !raw.StartsWith("connect", StringComparison.OrdinalIgnoreCase) &&
                         !raw.StartsWith("pair", StringComparison.OrdinalIgnoreCase) &&
                         !raw.StartsWith("disconnect", StringComparison.OrdinalIgnoreCase) &&
                         !raw.StartsWith("start-server", StringComparison.OrdinalIgnoreCase) &&
                         !raw.StartsWith("kill-server", StringComparison.OrdinalIgnoreCase) &&
                         !raw.StartsWith("version", StringComparison.OrdinalIgnoreCase);

        await _adbService.ExecuteAsync(raw, null, useSerial, true, 30);
    }

    private void OpenPlatformTools_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(_adbService.PlatformToolsDirectory);
        Process.Start(new ProcessStartInfo { FileName = _adbService.PlatformToolsDirectory, UseShellExecute = true });
    }

    private async void RefreshTelemetry_Click(object sender, RoutedEventArgs e)
    {
        _adbService.LogMessage("Refreshing device telemetry...");
        await _monitorService.RefreshNowAsync(true);
    }

    private async void WirelessConnect_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new WirelessConnectWindow(_adbService) { Owner = this };
        if (dlg.ShowDialog() == true)
            await _monitorService.RefreshNowAsync(true);
    }

    private async void DisconnectWireless_Click(object sender, RoutedEventArgs e)
    {
        await _adbService.DisconnectWirelessAsync();
        await _monitorService.RefreshNowAsync(true);
    }

    private void BtnReboot_Click(object sender, RoutedEventArgs e)
    {
        if (BtnReboot.ContextMenu != null)
        {
            BtnReboot.ContextMenu.PlacementTarget = BtnReboot;
            BtnReboot.ContextMenu.IsOpen = true;
        }
    }

    private async void RebootMenu_Click(object sender, RoutedEventArgs e)
    {
        if (!_monitorService.CurrentDevice.IsConnected)
        {
            MessageBox.Show("No connected Android device to reboot.", "Reboot Device", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (sender is not MenuItem mi) return;
        string mode = mi.Tag?.ToString() ?? string.Empty;
        string label = mi.Header?.ToString() ?? "Normal";

        if (MessageBox.Show($"Reboot device ({_monitorService.CurrentDevice.DisplayModel}) into {label}?",
            "Confirm Reboot", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        await _adbService.RebootAsync(mode);
        await _monitorService.RefreshNowAsync(true);
    }

    private void OpenShell_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string serialArg = string.IsNullOrWhiteSpace(_adbService.ActiveSerial) ? "" : $"-s \"{_adbService.ActiveSerial}\" ";
            string cmdArgs = $"/K \"set PATH={_adbService.PlatformToolsDirectory};%PATH% && title H-ADB - Interactive ADB Shell && echo H-ADB Interactive Shell Ready && adb {serialArg}shell\"";
            Process.Start(new ProcessStartInfo { FileName = "cmd.exe", Arguments = cmdArgs, UseShellExecute = true });
            _adbService.LogMessage("[INFO] Launched interactive ADB Shell prompt window.");
        }
        catch (Exception ex)
        {
            _adbService.LogMessage($"[ERROR] Failed to open shell prompt: {ex.Message}");
        }
    }

    private async void CaptureScreenshot_Click(object sender, RoutedEventArgs e)
    {
        if (!_monitorService.CurrentDevice.IsAuthorized)
        {
            MessageBox.Show("No authorized Android device connected.", "Device Required", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var dlg = new SaveFileDialog
        {
            Title = "Save Device Screenshot",
            Filter = "PNG Image (*.png)|*.png",
            FileName = $"HADB_Screenshot_{DateTime.Now:yyyyMMdd_HHmmss}.png"
        };
        if (dlg.ShowDialog() != true) return;

        byte[]? png = await _adbService.CaptureScreenshotPngAsync();
        if (png != null)
        {
            await File.WriteAllBytesAsync(dlg.FileName, png);
            _adbService.LogMessage($"[OK] Screenshot saved to {dlg.FileName}");
        }
    }

    private async void StartServer_Click(object sender, RoutedEventArgs e)
    {
        await _adbService.StartServerAsync();
        await _monitorService.RefreshNowAsync(true);
    }

    private async void KillServer_Click(object sender, RoutedEventArgs e)
    {
        await _adbService.KillServerAsync();
        await _monitorService.RefreshNowAsync(true);
    }

    private async void RestartServer_Click(object sender, RoutedEventArgs e)
    {
        await _adbService.RestartServerAsync();
        await _monitorService.RefreshNowAsync(true);
    }

    private async void ListDevices_Click(object sender, RoutedEventArgs e)
        => await _adbService.GetConnectedDevicesAsync(true);

    private async void ShowAdbVersion_Click(object sender, RoutedEventArgs e)
        => await _adbService.ExecuteAsync("version", null, false, true, 10);

    private void ShowTroubleshoot_Click(object sender, RoutedEventArgs e)
    {
        var loc = LocalizationService.Instance;
        MessageBox.Show(loc["TroubleshootBody"], loc["MenuTroubleshoot"], MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void ShowAbout_Click(object sender, RoutedEventArgs e)
    {
        var loc = LocalizationService.Instance;
        MessageBox.Show(loc["AboutBody"], loc["MenuAbout"], MessageBoxButton.OK, MessageBoxImage.Information);
    }
}
