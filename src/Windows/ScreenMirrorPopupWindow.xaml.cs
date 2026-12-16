using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using H_ADB.Controls;
using H_ADB.Resources;

namespace H_ADB.Windows;

public partial class ScreenMirrorPopupWindow : Window
{
    private double _aspectRatio;
    private bool _isLandscape;

    public bool IsDocking { get; set; }
    public MirrorHwndHost ViewportHost => PopupViewportHost;

    public event Action? OnDockRequested;
    public event Action<int>? OnHardwareKeyPressed;
    public event Action<int, int>? OnViewportResized;

    public ScreenMirrorPopupWindow(string deviceName, bool alwaysOnTop, double deviceAspectRatio = 0.45)
    {
        InitializeComponent();
        _aspectRatio = Math.Clamp(deviceAspectRatio, 0.35, 2.2);
        LblTitle.Text = deviceName;
        Title = $"H-ADB Mirror — {deviceName}";
        Topmost = alwaysOnTop;
        UpdatePinStyle();

        ApplyResponsivePhoneSize();
        PopupViewportHost.HostResized += (w, h) => OnViewportResized?.Invoke(w, h);
    }

    public void ApplyResponsivePhoneSize()
    {
        var work = SystemParameters.WorkArea;
        double chromeHeight = 78; // 36 titlebar + 40 hw keys + 2 border
        double ratio = _isLandscape ? (1.0 / _aspectRatio) : _aspectRatio;

        double targetViewportH = _isLandscape
            ? Math.Min(work.Height * 0.56, 460)
            : Math.Min(work.Height * 0.80, 660);

        double targetViewportW = Math.Round(targetViewportH * ratio);
        double maxW = work.Width * 0.88;
        if (targetViewportW > maxW)
        {
            targetViewportW = maxW;
            targetViewportH = Math.Round(targetViewportW / ratio);
        }

        Width = Math.Max(310, targetViewportW + 2);
        Height = Math.Max(360, targetViewportH + chromeHeight);

        Left = Math.Max(work.Left + 20, work.Right - Width - 28);
        Top = work.Top + Math.Max(16, (work.Height - Height) / 2);
    }

    public void SetAlwaysOnTop(bool top)
    {
        Topmost = top;
        UpdatePinStyle();
    }

    private void UpdatePinStyle()
    {
        var loc = LocalizationService.Instance;
        BtnPin.Content = Topmost ? loc["BtnPinned"] : loc["BtnPin"];
        BtnPin.Style = (Style)FindResource(Topmost ? "PrimaryButton" : "DarkButton");
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
            DragMove();
    }

    private void BtnFitRatio_Click(object sender, RoutedEventArgs e) => ApplyResponsivePhoneSize();

    private void BtnRotate_Click(object sender, RoutedEventArgs e)
    {
        _isLandscape = !_isLandscape;
        ApplyResponsivePhoneSize();
    }

    private void BtnPin_Click(object sender, RoutedEventArgs e)
    {
        Topmost = !Topmost;
        UpdatePinStyle();
    }

    private void BtnDock_Click(object sender, RoutedEventArgs e)
    {
        IsDocking = true;
        OnDockRequested?.Invoke();
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

    private void HwKey_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && int.TryParse(btn.Tag?.ToString(), out int keyCode))
            OnHardwareKeyPressed?.Invoke(keyCode);
    }
}
