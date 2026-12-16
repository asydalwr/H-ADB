using System.Windows;
using System.Windows.Media;
using H_ADB.Services;

namespace H_ADB.Windows;

public partial class WirelessConnectWindow : Window
{
    private readonly AdbService _adb;

    public WirelessConnectWindow(AdbService adb)
    {
        _adb = adb;
        InitializeComponent();
    }

    private async void Pair_Click(object sender, RoutedEventArgs e)
    {
        string addr = TxtPairAddr.Text.Trim();
        string code = TxtPairCode.Text.Trim();
        if (string.IsNullOrWhiteSpace(addr) || !addr.Contains(':') || string.IsNullOrWhiteSpace(code))
        {
            LblStatus.Foreground = new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));
            LblStatus.Text = "Enter valid Pairing IP:Port and 6-digit code.";
            return;
        }

        BtnPair.IsEnabled = false;
        LblStatus.Text = $"Pairing with {addr}...";
        try
        {
            var res = await _adb.PairWirelessAsync(addr, code);
            LblStatus.Foreground = res.Success
                ? new SolidColorBrush(Color.FromRgb(0x2E, 0xCC, 0x71))
                : new SolidColorBrush(Color.FromRgb(0xC0, 0x39, 0x2B));
            LblStatus.Text = string.IsNullOrWhiteSpace(res.CombinedOutput) ? "Pairing completed." : res.CombinedOutput.Trim();
        }
        finally { BtnPair.IsEnabled = true; }
    }

    private async void Connect_Click(object sender, RoutedEventArgs e)
    {
        string addr = TxtConnectAddr.Text.Trim();
        if (string.IsNullOrWhiteSpace(addr) || !addr.Contains(':'))
        {
            LblStatus.Foreground = new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));
            LblStatus.Text = "Please enter a valid IP:Port address.";
            return;
        }

        BtnConnect.IsEnabled = false;
        LblStatus.Text = $"Connecting to {addr}...";
        try
        {
            var res = await _adb.ConnectWirelessAsync(addr);
            bool ok = res.Success && res.StdOut.Contains("connected", System.StringComparison.OrdinalIgnoreCase);
            LblStatus.Foreground = ok
                ? new SolidColorBrush(Color.FromRgb(0x2E, 0xCC, 0x71))
                : new SolidColorBrush(Color.FromRgb(0xC0, 0x39, 0x2B));
            LblStatus.Text = res.CombinedOutput.Trim();
            if (ok) DialogResult = true;
        }
        finally { BtnConnect.IsEnabled = true; }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
