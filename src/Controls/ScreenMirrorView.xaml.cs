using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using H_ADB.Models;
using H_ADB.Resources;
using H_ADB.Services;
using H_ADB.Windows;
using Microsoft.Win32;

namespace H_ADB.Controls;

public partial class ScreenMirrorView : UserControl, IDisposable
{
    private readonly AdbService _adb;
    private readonly ScreenMirrorService _mirrorService;
    private DeviceInfo _currentDevice = DeviceInfo.Disconnected();
    private ScreenMirrorPopupWindow? _popupWindow;
    private bool _isRecording;

    public event Action? RequestFocusMirrorTab;

    public ScreenMirrorView(AdbService adb)
    {
        _adb = adb;
        _mirrorService = new ScreenMirrorService(adb);
        InitializeComponent();

        EmbeddedViewportHost.HostResized += (w, h) =>
        {
            if (_popupWindow == null && _mirrorService.IsRunning)
                _mirrorService.ResizeEmbeddedWindow(w, h);
        };

        _mirrorService.OnMirrorStateChanged += running =>
        {
            Dispatcher.BeginInvoke(() => UpdateRunningUi(running));
        };

        if (!_mirrorService.IsAvailable)
        {
            LblEngineStatus.Text = "Engine Missing: Place scrcpy files in ./scrcpy";
            LblEngineStatus.Foreground = new SolidColorBrush(Color.FromRgb(0xC0, 0x39, 0x2B));
        }

        LocalizationService.Instance.LanguageChanged += (_, _) => UpdatePopupToggleText();
    }

    public void OnDeviceTelemetryChanged(DeviceInfo info)
    {
        _currentDevice = info;
        if (_mirrorService.IsRunning) return;

        if (info.IsAuthorized)
            LblPlaceholder.Text = $"H-ADB Live Screen Mirror\n\nReady to mirror {info.DisplayModel} ({info.Serial})\nClick 'Start Mirror' to stream live display.";
        else
            LblPlaceholder.Text = LocalizationService.Instance["MirrorPlaceholder"];
    }

    private ScreenMirrorOptions BuildOptions(string? recordPath = null)
    {
        int maxSize = ParseSelectedTag(CmbResolution, 1280);
        int bitrate = ParseSelectedTag(CmbBitrate, 8);
        int fps = ParseSelectedTag(CmbFps, 60);

        return new ScreenMirrorOptions
        {
            MaxSize = maxSize,
            BitrateMbps = bitrate,
            MaxFps = fps,
            ForwardAudio = ChkAudio.IsChecked == true,
            StayAwake = ChkStayAwake.IsChecked == true,
            TurnScreenOff = ChkScreenOff.IsChecked == true,
            AlwaysOnTop = ChkAlwaysOnTop.IsChecked == true,
            ReadOnly = ChkReadOnly.IsChecked == true,
            StartEmbedded = RbEmbedded.IsChecked == true,
            RecordFilePath = recordPath
        };
    }

    private static int ParseSelectedTag(ComboBox cmb, int fallback)
    {
        if (cmb.SelectedItem is ComboBoxItem item && int.TryParse(item.Tag?.ToString(), out int val))
            return val;
        return fallback;
    }

    private async void Start_Click(object sender, RoutedEventArgs e) => await StartMirrorAsync(null);

    private async Task StartMirrorAsync(string? recordPath)
    {
        if (!_currentDevice.IsAuthorized)
        {
            MessageBox.Show("No authorized Android device connected.", "Device Required", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (!_mirrorService.IsAvailable)
        {
            MessageBox.Show($"Mirror runtime not found in:\n{_mirrorService.ScrcpyDirectory}", "Engine Missing", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        var opts = BuildOptions(recordPath);
        _isRecording = !string.IsNullOrWhiteSpace(recordPath);

        IntPtr initialHost;
        int w, h;
        if (opts.StartEmbedded)
        {
            EmbeddedViewportHost.Visibility = Visibility.Visible;
            PlaceholderOverlay.Visibility = Visibility.Collapsed;
            UpdateLayout();
            initialHost = EmbeddedViewportHost.Handle;
            (w, h) = EmbeddedViewportHost.GetPhysicalSize();
        }
        else
        {
            CreateAndShowPopupWindow(_currentDevice.DisplayModel);
            initialHost = _popupWindow!.ViewportHost.Handle;
            (w, h) = _popupWindow.ViewportHost.GetPhysicalSize();
        }

        LblPlaceholder.Text = string.IsNullOrWhiteSpace(recordPath)
            ? $"Connecting to {_currentDevice.DisplayModel}..."
            : $"Connecting to {_currentDevice.DisplayModel} & starting MP4 recording...";

        bool started = await _mirrorService.StartAsync(opts, initialHost, w, h, _currentDevice.DisplayModel);
        if (!started)
        {
            _isRecording = false;
            ClosePopupWindowOnly();
            EmbeddedViewportHost.Visibility = Visibility.Collapsed;
            PlaceholderOverlay.Visibility = Visibility.Visible;
        }
        UpdateRunningUi(started);
    }

    private void CreateAndShowPopupWindow(string deviceName)
    {
        ClosePopupWindowOnly();
        var popup = new ScreenMirrorPopupWindow(deviceName, ChkAlwaysOnTop.IsChecked == true, _currentDevice.AspectRatio);
        popup.OnDockRequested += DockBackFromPopup;
        popup.OnHardwareKeyPressed += async code => await SendKeyEventAsync(code);
        popup.OnViewportResized += (w, h) =>
        {
            if (_mirrorService.IsRunning)
                _mirrorService.ResizeEmbeddedWindow(w, h);
        };
        popup.Closed += (_, _) =>
        {
            bool docking = popup.IsDocking;
            _popupWindow = null;
            if (!docking && _mirrorService.IsRunning)
                _mirrorService.Stop();
            UpdateRunningUi(_mirrorService.IsRunning);
        };
        _popupWindow = popup;
        popup.Show();
        popup.UpdateLayout();

        PlaceholderOverlay.Visibility = Visibility.Visible;
        EmbeddedViewportHost.Visibility = Visibility.Collapsed;
        LblPlaceholder.Text = LocalizationService.Instance["MirrorInPopup"];
    }

    private void PopupToggle_Click(object sender, RoutedEventArgs e)
    {
        if (!_mirrorService.IsRunning)
        {
            RbFloating.IsChecked = RbFloating.IsChecked != true;
            RbEmbedded.IsChecked = RbFloating.IsChecked != true;
            return;
        }

        if (_popupWindow == null)
        {
            // Seamless detach from embedded host to Popup PiP window without dropping stream
            CreateAndShowPopupWindow(_currentDevice.DisplayModel);
            var (w, h) = _popupWindow!.ViewportHost.GetPhysicalSize();
            _mirrorService.ReparentTo(_popupWindow.ViewportHost.Handle, w, h);
            _adb.LogMessage("[INFO] Switched live Screen Mirror to Popup Window seamlessly.");
            UpdateRunningUi(true);
        }
        else
        {
            DockBackFromPopup();
        }
    }

    private void DockBackFromPopup()
    {
        if (_popupWindow == null) return;
        var popup = _popupWindow;
        popup.IsDocking = true;

        RequestFocusMirrorTab?.Invoke();
        EmbeddedViewportHost.Visibility = Visibility.Visible;
        PlaceholderOverlay.Visibility = Visibility.Collapsed;
        UpdateLayout();

        if (_mirrorService.IsRunning && EmbeddedViewportHost.Handle != IntPtr.Zero)
        {
            var (w, h) = EmbeddedViewportHost.GetPhysicalSize();
            _mirrorService.ReparentTo(EmbeddedViewportHost.Handle, w, h);
            _adb.LogMessage("[INFO] Docked live Screen Mirror back inside H-ADB seamlessly.");
        }

        ClosePopupWindowOnly();
        UpdateRunningUi(_mirrorService.IsRunning);
    }

    private void ClosePopupWindowOnly()
    {
        if (_popupWindow == null) return;
        var p = _popupWindow;
        _popupWindow = null;
        p.IsDocking = true;
        try { p.Close(); } catch { }
    }

    private void ChkAlwaysOnTop_Changed(object sender, RoutedEventArgs e)
    {
        _popupWindow?.SetAlwaysOnTop(ChkAlwaysOnTop.IsChecked == true);
    }

    private async void Record_Click(object sender, RoutedEventArgs e)
    {
        if (_mirrorService.IsRunning && _isRecording)
        {
            StopMirror();
            return;
        }
        if (!_currentDevice.IsAuthorized)
        {
            MessageBox.Show("No authorized Android device connected.", "Device Required", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var dlg = new SaveFileDialog
        {
            Title = "Save Screen Recording (MP4)",
            Filter = "MP4 Video (*.mp4)|*.mp4",
            FileName = $"HADB_Record_{DateTime.Now:yyyyMMdd_HHmmss}.mp4"
        };
        if (dlg.ShowDialog() != true) return;

        await StartMirrorAsync(dlg.FileName);
    }

    private void Stop_Click(object sender, RoutedEventArgs e) => StopMirror();

    private void StopMirror()
    {
        _isRecording = false;
        _mirrorService.Stop();
        ClosePopupWindowOnly();
        UpdateRunningUi(false);
    }

    private void UpdateRunningUi(bool running)
    {
        var loc = LocalizationService.Instance;
        BtnStart.IsEnabled = !running;
        BtnStop.IsEnabled = running;
        BtnRecord.Content = (running && _isRecording) ? loc["BtnStopRecord"] : loc["BtnRecordMp4"];
        UpdatePopupToggleText();

        if (!running)
        {
            _isRecording = false;
            ClosePopupWindowOnly();
            EmbeddedViewportHost.Visibility = Visibility.Collapsed;
            PlaceholderOverlay.Visibility = Visibility.Visible;
            OnDeviceTelemetryChanged(_currentDevice);
        }
        else if (_popupWindow == null)
        {
            EmbeddedViewportHost.Visibility = Visibility.Visible;
            PlaceholderOverlay.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdatePopupToggleText()
    {
        var loc = LocalizationService.Instance;
        BtnPopupToggle.Content = _popupWindow != null ? loc["BtnDockBack"] : loc["BtnPopOut"];
    }

    private async void HwKey_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && int.TryParse(btn.Tag?.ToString(), out int keyCode))
            await SendKeyEventAsync(keyCode);
    }

    private async Task SendKeyEventAsync(int keyCode)
    {
        if (_currentDevice.IsAuthorized)
            await _adb.SendKeyEventAsync(keyCode);
    }

    private async void Screenshot_Click(object sender, RoutedEventArgs e)
    {
        if (!_currentDevice.IsAuthorized)
        {
            MessageBox.Show("No authorized Android device connected.", "Device Required", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var dlg = new SaveFileDialog
        {
            Title = "Save Device Screenshot",
            Filter = "PNG Image (*.png)|*.png",
            FileName = $"HADB_Screen_{DateTime.Now:yyyyMMdd_HHmmss}.png"
        };
        if (dlg.ShowDialog() != true) return;

        byte[]? png = await _adb.CaptureScreenshotPngAsync();
        if (png != null)
        {
            await File.WriteAllBytesAsync(dlg.FileName, png);
            _adb.LogMessage($"[OK] Screenshot saved to: {dlg.FileName}");
        }
        else
        {
            _adb.LogMessage("[ERROR] Failed to capture device screenshot.");
        }
    }

    public void Dispose()
    {
        ClosePopupWindowOnly();
        _mirrorService.Dispose();
    }
}
