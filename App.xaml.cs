using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using H_ADB.Resources;
using H_ADB.Services;
using H_ADB.Windows;

namespace H_ADB;

public partial class App : Application
{
    private AdbService? _adbService;
    private DeviceMonitorService? _monitorService;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Length > 0 && string.Equals(e.Args[0], "--self-test", StringComparison.OrdinalIgnoreCase))
        {
            int code = SelfTestRunner.Run();
            Shutdown(code);
            return;
        }

        if (e.Args.Length > 0 && string.Equals(e.Args[0], "--live-device-test", StringComparison.OrdinalIgnoreCase))
        {
            int code = await SelfTestRunner.RunLiveDeviceTestAsync();
            Shutdown(code);
            return;
        }

        if (e.Args.Length > 0 && string.Equals(e.Args[0], "--uninstall", StringComparison.OrdinalIgnoreCase))
        {
            RunUninstall();
            Shutdown(0);
            return;
        }

        DispatcherUnhandledException += (_, ex) =>
        {
            MessageBox.Show($"An unexpected error occurred:\n\n{ex.Exception.Message}", "H-ADB Error", MessageBoxButton.OK, MessageBoxImage.Error);
            ex.Handled = true;
        };

        var splash = new SplashWindow();
        splash.Show();
        await splash.FadeInAsync();

        try
        {
            var loc = LocalizationService.Instance;
            splash.UpdateProgress(20, loc["SplashInitTheme"]);
            await Task.Delay(180);

            _adbService = new AdbService();
            _monitorService = new DeviceMonitorService(_adbService);

            splash.UpdateProgress(50, loc["SplashInitAdb"]);
            if (_adbService.IsAdbAvailable)
            {
                await _adbService.StartServerAsync();
            }

            splash.UpdateProgress(80, loc["SplashInitModules"]);
            var mainWindow = new MainWindow(_adbService, _monitorService);
            MainWindow = mainWindow;
            ShutdownMode = ShutdownMode.OnMainWindowClose;

            _monitorService.Start();

            splash.UpdateProgress(100, loc["SplashReady"]);
            await Task.Delay(180);

            mainWindow.Show();
            await splash.FadeOutAndCloseAsync();
        }
        catch (Exception ex)
        {
            try { splash.Close(); } catch { }
            MessageBox.Show($"Failed to start H-ADB:\n\n{ex.Message}", "H-ADB Startup Error", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _monitorService?.Dispose(); } catch { }
        ProcessTracker.CleanupAll();
        base.OnExit(e);
    }

    private static void RunUninstall()
    {
        string installDir = AppContext.BaseDirectory.TrimEnd('\\');
        if (MessageBox.Show($"Uninstall H-ADB from:\n{installDir}?", "H-ADB Uninstall", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        try
        {
            string startMenu = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "H-ADB");
            if (Directory.Exists(startMenu)) Directory.Delete(startMenu, true);

            string desktopLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "H-ADB.lnk");
            if (File.Exists(desktopLnk)) File.Delete(desktopLnk);

            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\H-ADB", false);

            // Schedule self-cleanup after exit
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c timeout /t 2 /nobreak >nul & rmdir /s /q \"{installDir}\"",
                CreateNoWindow = true,
                UseShellExecute = false
            });
            MessageBox.Show("H-ADB has been uninstalled.", "H-ADB Uninstall", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Uninstall error: {ex.Message}", "H-ADB Uninstall", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
