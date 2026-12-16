using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using H_ADB.Models;

namespace H_ADB.Services;

/// <summary>
/// Manages scrcpy.exe live screen mirroring and zero-drop Win32 HWND reparenting
/// between the embedded viewport host and the detachable Popup / PiP window.
/// </summary>
public sealed class ScreenMirrorService : IDisposable
{
    private const int GWL_STYLE = -16;
    private const uint WS_CHILD = 0x40000000;
    private const uint WS_VISIBLE = 0x10000000;
    private const uint WS_CAPTION = 0x00C00000;
    private const uint WS_THICKFRAME = 0x00040000;
    private const uint WS_POPUP = 0x80000000;

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr SetParent(IntPtr hWndChild, IntPtr hWndNewParent);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool MoveWindow(IntPtr hWnd, int x, int y, int width, int height, bool repaint);

    private readonly AdbService _adb;
    private Process? _process;
    private IntPtr _mirrorHwnd = IntPtr.Zero;
    private IntPtr _currentHostHwnd = IntPtr.Zero;

    public event Action<bool>? OnMirrorStateChanged;

    public bool IsRunning => _process != null && !_process.HasExited;
    public IntPtr MirrorHwnd => _mirrorHwnd;

    public string ScrcpyDirectory => Path.Combine(AppContext.BaseDirectory, "scrcpy");
    public string ScrcpyExecutablePath => Path.Combine(ScrcpyDirectory, "scrcpy.exe");
    public bool IsAvailable => File.Exists(ScrcpyExecutablePath);

    public ScreenMirrorService(AdbService adb)
    {
        _adb = adb;
    }

    public async Task<bool> StartAsync(
        ScreenMirrorOptions options,
        IntPtr initialHostHwnd,
        int hostWidth,
        int hostHeight,
        string deviceLabel,
        CancellationToken ct = default)
    {
        Stop();

        if (!IsAvailable)
        {
            _adb.LogMessage($"[ERROR] Screen Mirror engine not found at: {ScrcpyExecutablePath}");
            return false;
        }

        string? serial = _adb.ActiveSerial;
        if (string.IsNullOrWhiteSpace(serial))
        {
            _adb.LogMessage("[ERROR] No active authorized device selected for Screen Mirror.");
            return false;
        }

        var args = new StringBuilder();
        args.Append($"--serial=\"{serial}\" ");
        args.Append($"--window-title=\"H-ADB Mirror ({deviceLabel})\" ");
        if (options.MaxSize > 0) args.Append($"--max-size={options.MaxSize} ");
        if (options.BitrateMbps > 0) args.Append($"--video-bit-rate={options.BitrateMbps}M ");
        if (options.MaxFps > 0) args.Append($"--max-fps={options.MaxFps} ");
        if (!options.ForwardAudio) args.Append("--no-audio ");
        if (options.StayAwake) args.Append("--stay-awake ");
        if (options.TurnScreenOff) args.Append("--turn-screen-off ");
        if (options.ReadOnly) args.Append("--no-control ");
        args.Append("--window-borderless --window-x=-32000 --window-y=-32000 ");
        if (!string.IsNullOrWhiteSpace(options.RecordFilePath))
            args.Append($"--record=\"{options.RecordFilePath}\" ");

        var psi = new ProcessStartInfo
        {
            FileName = ScrcpyExecutablePath,
            Arguments = args.ToString().Trim(),
            WorkingDirectory = ScrcpyDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        psi.Environment["ADB"] = _adb.AdbExecutablePath;

        _adb.LogMessage($"[INFO] Starting H-ADB Screen Mirror ({serial})...");

        try
        {
            _process = new Process { StartInfo = psi, EnableRaisingEvents = true };
            _process.OutputDataReceived += (_, e) =>
            {
                if (!string.IsNullOrWhiteSpace(e.Data))
                    _adb.LogMessage($"  [Mirror] {e.Data}");
            };
            _process.ErrorDataReceived += (_, e) =>
            {
                if (!string.IsNullOrWhiteSpace(e.Data) &&
                    (e.Data.Contains("ERROR:", StringComparison.OrdinalIgnoreCase) ||
                     e.Data.Contains("WARN:", StringComparison.OrdinalIgnoreCase)))
                    _adb.LogMessage($"[WARN] [Mirror] {e.Data}");
            };
            _process.Exited += (_, _) =>
            {
                _mirrorHwnd = IntPtr.Zero;
                _currentHostHwnd = IntPtr.Zero;
                OnMirrorStateChanged?.Invoke(false);
            };

            if (!_process.Start())
            {
                _adb.LogMessage("[ERROR] Failed to launch Screen Mirror engine.");
                return false;
            }

            ProcessTracker.Register(_process);
            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();

            _mirrorHwnd = await WaitForProcessWindowAsync((uint)_process.Id, 12000, ct);
            if (_mirrorHwnd == IntPtr.Zero)
            {
                _adb.LogMessage("[WARN] Screen Mirror window closed or did not appear. Check device USB authorization.");
                Stop();
                return false;
            }

            ReparentTo(initialHostHwnd, hostWidth, hostHeight);
            _adb.LogMessage("[OK] Live Screen Mirror session active.");
            OnMirrorStateChanged?.Invoke(true);
            return true;
        }
        catch (Exception ex)
        {
            _adb.LogMessage($"[ERROR] Screen Mirror start failed: {ex.Message}");
            Stop();
            return false;
        }
    }

    /// <summary>
    /// Instantly moves the live scrcpy SDL3 HWND into a different host container (embedded tab or Popup PiP window)
    /// without restarting scrcpy or interrupting the video stream.
    /// </summary>
    public bool ReparentTo(IntPtr targetHostHwnd, int width, int height)
    {
        if (_mirrorHwnd == IntPtr.Zero || targetHostHwnd == IntPtr.Zero) return false;
        try
        {
            int style = GetWindowLong(_mirrorHwnd, GWL_STYLE);
            uint newStyle = ((uint)style & ~(WS_CAPTION | WS_THICKFRAME | WS_POPUP)) | WS_CHILD | WS_VISIBLE;
            SetWindowLong(_mirrorHwnd, GWL_STYLE, unchecked((int)newStyle));
            SetParent(_mirrorHwnd, targetHostHwnd);
            _currentHostHwnd = targetHostHwnd;
            ResizeEmbeddedWindow(width, height);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void ResizeEmbeddedWindow(int width, int height)
    {
        if (_mirrorHwnd == IntPtr.Zero || _currentHostHwnd == IntPtr.Zero) return;
        int w = Math.Max(100, width);
        int h = Math.Max(100, height);
        MoveWindow(_mirrorHwnd, 0, 0, w, h, true);
    }

    public void Stop()
    {
        try
        {
            if (_process != null)
            {
                ProcessTracker.Unregister(_process);
                if (!_process.HasExited)
                    _process.Kill(entireProcessTree: true);
                _process.Dispose();
                _process = null;
                _adb.LogMessage("[INFO] Screen Mirror session stopped.");
            }
        }
        catch { }
        finally
        {
            _mirrorHwnd = IntPtr.Zero;
            _currentHostHwnd = IntPtr.Zero;
            OnMirrorStateChanged?.Invoke(false);
        }
    }

    private async Task<IntPtr> WaitForProcessWindowAsync(uint pid, int timeoutMs, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs && !ct.IsCancellationRequested)
        {
            if (_process == null || _process.HasExited) return IntPtr.Zero;

            IntPtr found = IntPtr.Zero;
            EnumWindows((hWnd, _) =>
            {
                if (!IsWindowVisible(hWnd)) return true;
                GetWindowThreadProcessId(hWnd, out uint winPid);
                if (winPid == pid)
                {
                    found = hWnd;
                    return false;
                }
                return true;
            }, IntPtr.Zero);

            if (found != IntPtr.Zero) return found;
            await Task.Delay(80, ct);
        }
        return IntPtr.Zero;
    }

    public void Dispose() => Stop();
}
