using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using H_ADB.Models;

namespace H_ADB.Services;

public sealed record AdbResult(int ExitCode, string StdOut, string StdErr, bool Success, string CombinedOutput);

public sealed class AdbService
{
    private const int MaxLogCharsPerResponse = 4000;

    public event Action<string>? OnCommandLogged;
    public string? ActiveSerial { get; set; }

    public string PlatformToolsDirectory => Path.Combine(AppContext.BaseDirectory, "platform-tools");

    public string AdbExecutablePath
    {
        get
        {
            string local = Path.Combine(PlatformToolsDirectory, "adb.exe");
            if (File.Exists(local)) return local;
            return "adb";
        }
    }

    public bool IsAdbAvailable
    {
        get
        {
            string local = Path.Combine(PlatformToolsDirectory, "adb.exe");
            if (File.Exists(local)) return true;
            string? pathEnv = Environment.GetEnvironmentVariable("PATH");
            if (string.IsNullOrWhiteSpace(pathEnv)) return false;
            return pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
                .Any(dir => File.Exists(Path.Combine(dir.Trim(), "adb.exe")));
        }
    }

    public void LogMessage(string msg)
    {
        string line = $"[{DateTime.Now:HH:mm:ss}] {msg}";
        OnCommandLogged?.Invoke(line);
    }

    private void LogOutputBlock(string text, bool isError)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        string trimmed = text.Trim();
        if (trimmed.Length > MaxLogCharsPerResponse)
        {
            int lines = trimmed.Split('\n').Length;
            trimmed = trimmed[..MaxLogCharsPerResponse] + $"\n... ({lines} lines total, output truncated in console)";
        }
        foreach (string rawLine in trimmed.Replace("\r\n", "\n").Split('\n'))
        {
            if (string.IsNullOrWhiteSpace(rawLine)) continue;
            LogMessage(isError ? $"[STDERR] {rawLine}" : $"  {rawLine}");
        }
    }

    private string FormatArgs(string args, string? serialOverride, bool useDeviceSerial)
    {
        string? serial = serialOverride ?? ActiveSerial;
        if (useDeviceSerial && !string.IsNullOrWhiteSpace(serial) && !args.StartsWith("-s ", StringComparison.Ordinal))
            return $"-s \"{serial}\" {args}";
        return args;
    }

    public async Task<AdbResult> ExecuteAsync(
        string arguments,
        string? serialOverride = null,
        bool useDeviceSerial = true,
        bool logOutput = true,
        int timeoutSeconds = 60,
        CancellationToken ct = default)
    {
        string fullArgs = FormatArgs(arguments, serialOverride, useDeviceSerial);
        if (logOutput) LogMessage($"> adb {fullArgs}");

        var psi = new ProcessStartInfo
        {
            FileName = AdbExecutablePath,
            Arguments = fullArgs,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        try
        {
            using var proc = new Process { StartInfo = psi };
            var stdoutSb = new StringBuilder();
            var stderrSb = new StringBuilder();
            proc.OutputDataReceived += (_, e) => { if (e.Data != null) lock (stdoutSb) stdoutSb.AppendLine(e.Data); };
            proc.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (stderrSb) stderrSb.AppendLine(e.Data); };

            if (!proc.Start())
            {
                if (logOutput) LogMessage("[ERROR] Failed to start adb.exe process.");
                return new AdbResult(-1, string.Empty, "Failed to start adb.exe process.", false, "Failed to start adb.exe process.");
            }

            ProcessTracker.Register(proc);
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            if (timeoutSeconds > 0) timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

            try
            {
                await proc.WaitForExitAsync(timeoutCts.Token);
                // Allow brief flush of async line events without hanging on inherited daemon pipe handles
                await Task.Delay(30, CancellationToken.None);
            }
            catch (OperationCanceledException)
            {
                try { if (!proc.HasExited) proc.Kill(true); } catch { }
                string msg = ct.IsCancellationRequested ? "Operation cancelled by user." : $"Command timed out after {timeoutSeconds}s.";
                if (logOutput) LogMessage($"[WARN] {msg}");
                return new AdbResult(-1, string.Empty, msg, false, msg);
            }
            finally
            {
                ProcessTracker.Unregister(proc);
            }

            string stdout;
            string stderr;
            lock (stdoutSb) stdout = stdoutSb.ToString();
            lock (stderrSb) stderr = stderrSb.ToString();
            if (logOutput)
            {
                LogOutputBlock(stdout, false);
                if (!string.IsNullOrWhiteSpace(stderr) && !stderr.TrimStart().StartsWith("* daemon", StringComparison.Ordinal))
                    LogOutputBlock(stderr, true);
            }

            bool ok = proc.ExitCode == 0;
            string combined = string.IsNullOrWhiteSpace(stderr) ? stdout : $"{stdout}\n{stderr}".Trim();
            return new AdbResult(proc.ExitCode, stdout, stderr, ok, combined);
        }
        catch (Exception ex)
        {
            string err = $"Unable to locate or execute adb.exe ({AdbExecutablePath}): {ex.Message}. Place Android Platform-Tools inside the platform-tools folder.";
            if (logOutput) LogMessage($"[ERROR] {err}");
            return new AdbResult(-1, string.Empty, err, false, err);
        }
    }

    public async Task<byte[]?> ExecuteBinaryAsync(
        string arguments,
        string? serialOverride = null,
        int timeoutSeconds = 20,
        CancellationToken ct = default)
    {
        string fullArgs = FormatArgs(arguments, serialOverride, true);
        var psi = new ProcessStartInfo
        {
            FileName = AdbExecutablePath,
            Arguments = fullArgs,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        try
        {
            using var proc = new Process { StartInfo = psi };
            if (!proc.Start()) return null;
            ProcessTracker.Register(proc);

            using var ms = new MemoryStream();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            if (timeoutSeconds > 0) cts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

            var copyTask = proc.StandardOutput.BaseStream.CopyToAsync(ms, cts.Token);
            var errTask = proc.StandardError.ReadToEndAsync(cts.Token);

            await Task.WhenAll(copyTask, proc.WaitForExitAsync(cts.Token));
            _ = await errTask;
            ProcessTracker.Unregister(proc);

            return proc.ExitCode == 0 ? ms.ToArray() : null;
        }
        catch
        {
            return null;
        }
    }

    // ==================== Server & Discovery ====================

    public async Task<bool> IsAdbServerRunningAsync()
    {
        try
        {
            using var tcp = new System.Net.Sockets.TcpClient();
            var connectTask = tcp.ConnectAsync("127.0.0.1", 5037);
            var completed = await Task.WhenAny(connectTask, Task.Delay(350));
            return completed == connectTask && tcp.Connected;
        }
        catch
        {
            return false;
        }
    }

    public Task<AdbResult> StartServerAsync(CancellationToken ct = default)
        => ExecuteAsync("start-server", null, false, true, 15, ct);

    public Task<AdbResult> KillServerAsync(CancellationToken ct = default)
        => ExecuteAsync("kill-server", null, false, true, 15, ct);

    public async Task<AdbResult> RestartServerAsync(CancellationToken ct = default)
    {
        LogMessage("Restarting ADB daemon (Port 5037)...");
        await KillServerAsync(ct);
        await Task.Delay(350, ct);
        var res = await StartServerAsync(ct);
        if (res.Success) LogMessage("[OK] ADB server restarted successfully.");
        return res;
    }

    public Task<AdbResult> PairWirelessAsync(string ipPort, string pairingCode, CancellationToken ct = default)
        => ExecuteAsync($"pair {ipPort.Trim()} {pairingCode.Trim()}", null, false, true, 20, ct);

    public Task<AdbResult> ConnectWirelessAsync(string ipPort, CancellationToken ct = default)
        => ExecuteAsync($"connect {ipPort.Trim()}", null, false, true, 15, ct);

    public Task<AdbResult> DisconnectWirelessAsync(CancellationToken ct = default)
        => ExecuteAsync("disconnect", null, false, true, 10, ct);

    public async Task<List<ConnectedDeviceEntry>> GetConnectedDevicesAsync(bool logOutput = false, CancellationToken ct = default)
    {
        var list = new List<ConnectedDeviceEntry>();
        var res = await ExecuteAsync("devices -l", null, false, logOutput, 10, ct);
        if (!res.Success) return list;

        foreach (string rawLine in res.StdOut.Replace("\r\n", "\n").Split('\n'))
        {
            string line = rawLine.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith("List of devices", StringComparison.OrdinalIgnoreCase) || line.StartsWith('*'))
                continue;

            var tokens = Regex.Split(line, @"\s+");
            if (tokens.Length < 2) continue;

            var entry = new ConnectedDeviceEntry
            {
                Serial = tokens[0],
                State = tokens[1]
            };

            for (int i = 2; i < tokens.Length; i++)
            {
                int colon = tokens[i].IndexOf(':');
                if (colon <= 0) continue;
                string key = tokens[i][..colon];
                string val = tokens[i][(colon + 1)..];
                switch (key)
                {
                    case "model": entry.Model = val; break;
                    case "product": entry.Product = val; break;
                    case "device": entry.DeviceCodeName = val; break;
                    case "transport_id": entry.TransportId = val; break;
                }
            }
            list.Add(entry);
        }
        return list;
    }

    public async Task<DeviceInfo> GetDeviceInfoAsync(ConnectedDeviceEntry entry, CancellationToken ct = default)
    {
        var info = new DeviceInfo
        {
            IsConnected = true,
            ConnectionState = entry.State,
            Serial = entry.Serial,
            Model = string.IsNullOrWhiteSpace(entry.Model) ? "Unknown Device" : entry.Model.Replace('_', ' ')
        };

        if (!entry.IsAuthorized) return info;

        // Single-roundtrip shell telemetry command (fast + rich hardware info)
        const string cmd = "shell \"echo MODEL=$(getprop ro.product.model); echo MFR=$(getprop ro.product.manufacturer); echo REL=$(getprop ro.build.version.release); echo SDK=$(getprop ro.build.version.sdk); echo PATCH=$(getprop ro.build.version.security_patch); echo ABI=$(getprop ro.product.cpu.abi); echo SU=$(which su 2>/dev/null); echo WMSIZE=$(wm size 2>/dev/null | tail -n 1); echo WMDENS=$(wm density 2>/dev/null | tail -n 1); echo MEM=$(head -n 1 /proc/meminfo 2>/dev/null); echo DF=$(df -k /data 2>/dev/null | tail -n 1); dumpsys battery | grep -E 'level:|temperature:'\"";
        var res = await ExecuteAsync(cmd, entry.Serial, true, false, 8, ct);
        if (res.Success)
        {
            foreach (string rawLine in res.StdOut.Replace("\r\n", "\n").Split('\n'))
            {
                string line = rawLine.Trim();
                if (line.StartsWith("MODEL=", StringComparison.Ordinal)) info.Model = EmptyFallback(line[6..], info.Model);
                else if (line.StartsWith("MFR=", StringComparison.Ordinal)) info.Manufacturer = line[4..].Trim();
                else if (line.StartsWith("REL=", StringComparison.Ordinal)) info.AndroidVersion = line[4..].Trim();
                else if (line.StartsWith("SDK=", StringComparison.Ordinal)) info.SdkLevel = line[4..].Trim();
                else if (line.StartsWith("PATCH=", StringComparison.Ordinal)) info.SecurityPatch = line[6..].Trim();
                else if (line.StartsWith("ABI=", StringComparison.Ordinal)) info.CpuAbi = line[4..].Trim();
                else if (line.StartsWith("SU=", StringComparison.Ordinal)) info.IsRooted = line[3..].Contains("su", StringComparison.OrdinalIgnoreCase);
                else if (line.StartsWith("WMSIZE=", StringComparison.Ordinal))
                {
                    var m = Regex.Match(line, @"(\d+)x(\d+)");
                    if (m.Success && int.TryParse(m.Groups[1].Value, out int w) && int.TryParse(m.Groups[2].Value, out int h))
                    {
                        info.ScreenWidth = w;
                        info.ScreenHeight = h;
                    }
                }
                else if (line.StartsWith("WMDENS=", StringComparison.Ordinal))
                {
                    var m = Regex.Match(line, @"(\d+)");
                    if (m.Success && int.TryParse(m.Groups[1].Value, out int d))
                        info.ScreenDensity = d;
                }
                else if (line.StartsWith("MEM=", StringComparison.Ordinal))
                {
                    var m = Regex.Match(line, @"(\d+)");
                    if (m.Success && long.TryParse(m.Groups[1].Value, out long kb))
                        info.RamTotalMb = kb / 1024;
                }
                else if (line.StartsWith("DF=", StringComparison.Ordinal))
                {
                    var parts = Regex.Split(line[3..].Trim(), @"\s+");
                    if (parts.Length >= 4 && long.TryParse(parts[1], out long totalKb) && long.TryParse(parts[2], out long usedKb))
                    {
                        info.StorageTotalBytes = totalKb * 1024L;
                        info.StorageUsedBytes = usedKb * 1024L;
                    }
                }
                else
                {
                    var mLvl = Regex.Match(line, @"^\s*level:\s*(\d+)");
                    if (mLvl.Success && int.TryParse(mLvl.Groups[1].Value, out int lvl))
                        info.BatteryLevel = lvl;
                    var mTemp = Regex.Match(line, @"^\s*temperature:\s*(\d+)");
                    if (mTemp.Success && double.TryParse(mTemp.Groups[1].Value, out double tempTenths))
                        info.BatteryTempC = tempTenths / 10.0;
                }
            }
        }
        return info;
    }

    private static string EmptyFallback(string val, string fallback)
        => string.IsNullOrWhiteSpace(val) ? fallback : val.Trim();

    public Task<AdbResult> RebootAsync(string mode = "", string? serial = null, CancellationToken ct = default)
    {
        string arg = string.IsNullOrWhiteSpace(mode) ? "reboot" : $"reboot {mode}";
        return ExecuteAsync(arg, serial, true, true, 15, ct);
    }

    public async Task<byte[]?> CaptureScreenshotPngAsync(string? serial = null, CancellationToken ct = default)
    {
        // Direct binary stream via exec-out — avoids writing temp files on /sdcard
        var data = await ExecuteBinaryAsync("exec-out screencap -p", serial, 15, ct);
        if (data != null && data.Length > 8 && data[0] == 0x89 && data[1] == 0x50)
            return data;
        return null;
    }

    public Task<AdbResult> SendKeyEventAsync(int keyCode, string? serial = null, CancellationToken ct = default)
        => ExecuteAsync($"shell input keyevent {keyCode}", serial, true, false, 5, ct);

    public Task<AdbResult> LaunchAppAsync(string packageName, string? serial = null, CancellationToken ct = default)
        => ExecuteAsync($"shell monkey -p {packageName} -c android.intent.category.LAUNCHER 1", serial, true, true, 15, ct);

    public Task<AdbResult> SetDisplayDensityAsync(int dpi, string? serial = null, CancellationToken ct = default)
        => ExecuteAsync($"shell wm density {dpi}", serial, true, true, 10, ct);

    public Task<AdbResult> ResetDisplayAsync(string? serial = null, CancellationToken ct = default)
        => ExecuteAsync("shell \"wm size reset; wm density reset\"", serial, true, true, 10, ct);

    public async Task<(int SmsCount, int CallCount, string? Note)> ExportSmsAndCallLogsAsync(string serial, string outFolder, CancellationToken ct = default)
    {
        Directory.CreateDirectory(outFolder);
        int smsCount = 0, callCount = 0;
        string? note = null;

        var smsRes = await ExecuteAsync("shell content query --uri content://sms --projection address:date:type:body", serial, true, false, 20, ct);
        if (smsRes.Success && !smsRes.CombinedOutput.Contains("SecurityException", StringComparison.OrdinalIgnoreCase) &&
            !smsRes.CombinedOutput.Contains("Permission Denial", StringComparison.OrdinalIgnoreCase))
        {
            var lines = smsRes.StdOut.Replace("\r\n", "\n").Split('\n').Where(l => l.StartsWith("Row:", StringComparison.Ordinal)).ToList();
            smsCount = lines.Count;
            if (smsCount > 0)
                await File.WriteAllLinesAsync(Path.Combine(outFolder, "sms_backup.txt"), lines, ct);
        }
        else
        {
            note = "SMS/CallLog provider restricted by Android/OEM security policy.";
        }

        var callRes = await ExecuteAsync("shell content query --uri content://call_log/calls --projection number:date:duration:type:name", serial, true, false, 20, ct);
        if (callRes.Success && !callRes.CombinedOutput.Contains("SecurityException", StringComparison.OrdinalIgnoreCase) &&
            !callRes.CombinedOutput.Contains("Permission Denial", StringComparison.OrdinalIgnoreCase))
        {
            var lines = callRes.StdOut.Replace("\r\n", "\n").Split('\n').Where(l => l.StartsWith("Row:", StringComparison.Ordinal)).ToList();
            callCount = lines.Count;
            if (callCount > 0)
                await File.WriteAllLinesAsync(Path.Combine(outFolder, "call_log_backup.txt"), lines, ct);
        }

        return (smsCount, callCount, note);
    }

    public async Task<int> ExportSafeSettingsAsync(string serial, string outFile, CancellationToken ct = default)
    {
        var keys = new (string Ns, string Key)[]
        {
            ("system", "font_scale"),
            ("system", "screen_off_timeout"),
            ("system", "accelerometer_rotation"),
            ("system", "haptic_feedback_enabled"),
            ("secure", "ui_night_mode"),
            ("global", "animator_duration_scale"),
            ("global", "transition_animation_scale"),
            ("global", "window_animation_scale")
        };

        var lines = new List<string>();
        foreach (var (ns, key) in keys)
        {
            var r = await ExecuteAsync($"shell settings get {ns} {key}", serial, true, false, 5, ct);
            string val = r.StdOut.Trim();
            if (r.Success && !string.IsNullOrEmpty(val) && !string.Equals(val, "null", StringComparison.OrdinalIgnoreCase))
                lines.Add($"{ns}|{key}|{val}");
        }
        await File.WriteAllLinesAsync(outFile, lines, ct);
        return lines.Count;
    }

    public async Task<int> ImportSafeSettingsAsync(string serial, string inFile, CancellationToken ct = default)
    {
        if (!File.Exists(inFile)) return 0;
        int applied = 0;
        foreach (string line in await File.ReadAllLinesAsync(inFile, ct))
        {
            var p = line.Split('|');
            if (p.Length != 3) continue;
            var res = await ExecuteAsync($"shell settings put {p[0]} {p[1]} {p[2]}", serial, true, false, 5, ct);
            if (res.Success) applied++;
        }
        return applied;
    }

    // ==================== App Manager ====================

    public async Task<List<AppPackageInfo>> GetInstalledPackagesAsync(
        string? serial = null,
        IProgress<string>? status = null,
        CancellationToken ct = default)
    {
        status?.Report("Querying package lists...");

        // Run all 4 pm list queries in parallel for instant enumeration
        var tAll = ExecuteAsync("shell pm list packages -f", serial, true, false, 25, ct);
        var tUser = ExecuteAsync("shell pm list packages -3 -f", serial, true, false, 20, ct);
        var tSys = ExecuteAsync("shell pm list packages -s", serial, true, false, 20, ct);
        var tDisabled = ExecuteAsync("shell pm list packages -d", serial, true, false, 15, ct);

        await Task.WhenAll(tAll, tUser, tSys, tDisabled);

        var allRes = await tAll;
        var userRes = await tUser;
        if ((!allRes.Success || string.IsNullOrWhiteSpace(allRes.StdOut)) &&
            (!userRes.Success || string.IsNullOrWhiteSpace(userRes.StdOut)))
        {
            // Last-resort fallback for restricted multi-user/OEM profiles
            userRes = await ExecuteAsync("shell pm list packages --user 0 -3", serial, true, false, 20, ct);
            if (!userRes.Success || string.IsNullOrWhiteSpace(userRes.StdOut))
            {
                LogMessage($"[ERROR] Failed to enumerate packages: {allRes.StdErr}");
                return new List<AppPackageInfo>();
            }
        }

        var userSet = ParsePackageNameSet(userRes.StdOut);
        var sysSet = ParsePackageNameSet((await tSys).StdOut);
        var disabledSet = ParsePackageNameSet((await tDisabled).StdOut);

        string sourceLines = !string.IsNullOrWhiteSpace(allRes.StdOut) ? allRes.StdOut : userRes.StdOut;
        var map = new Dictionary<string, AppPackageInfo>(StringComparer.Ordinal);
        void AddPackageLines(string stdout, bool forceUser)
        {
            foreach (string rawLine in stdout.Replace("\r\n", "\n").Split('\n'))
            {
                string line = rawLine.Trim();
                if (!line.StartsWith("package:", StringComparison.Ordinal)) continue;
                string body = line[8..].Trim();
                int eq = body.LastIndexOf('=');
                string apkPath = eq > 0 ? body[..eq].Trim() : string.Empty;
                string pkg = eq > 0 ? body[(eq + 1)..].Trim() : body;
                if (string.IsNullOrEmpty(pkg) || map.ContainsKey(pkg)) continue;

                AppPackageType pkgType = forceUser ? AppPackageType.User : AppPackageType.System;
                if (userSet.Contains(pkg))
                    pkgType = sysSet.Contains(pkg) ? AppPackageType.SystemUpdate : AppPackageType.User;
                else if (!forceUser && apkPath.StartsWith("/data/app", StringComparison.Ordinal))
                    pkgType = AppPackageType.User;

                map[pkg] = new AppPackageInfo
                {
                    PackageName = pkg,
                    AppName = AppPackageInfo.DeriveFriendlyName(pkg),
                    InstallPath = apkPath,
                    PackageType = pkgType,
                    IsDisabled = disabledSet.Contains(pkg)
                };
            }
        }

        AddPackageLines(sourceLines, !allRes.Success);
        // Ensure any third-party package from `-3` missing from `-f` is still included
        if (!string.IsNullOrWhiteSpace(userRes.StdOut))
            AddPackageLines(userRes.StdOut, true);

        status?.Report($"Reading version metadata for {map.Count} packages...");
        // Filter dumpsys output on-device to cut transfer from ~20MB to ~50KB
        var dumpsysRes = await ExecuteAsync("shell \"dumpsys package packages | grep -E 'Package \\[|versionCode=|versionName='\"", serial, true, false, 30, ct);
        if (!dumpsysRes.Success || string.IsNullOrWhiteSpace(dumpsysRes.StdOut))
            dumpsysRes = await ExecuteAsync("shell dumpsys package packages", serial, true, false, 45, ct);
        if (dumpsysRes.Success)
            ParsePackageVersionsFromDumpsys(dumpsysRes.StdOut, map);

        status?.Report("Calculating package APK sizes...");
        var paths = map.Values.Where(p => !string.IsNullOrWhiteSpace(p.InstallPath)).ToList();
        const int batchSize = 150;
        var batches = new List<List<AppPackageInfo>>();
        for (int i = 0; i < paths.Count; i += batchSize)
            batches.Add(paths.Skip(i).Take(batchSize).ToList());

        using var statSem = new SemaphoreSlim(3);
        await Task.WhenAll(batches.Select(async batch =>
        {
            await statSem.WaitAsync(ct);
            try
            {
                ct.ThrowIfCancellationRequested();
                var sb = new StringBuilder();
                foreach (var item in batch)
                {
                    string escaped = item.InstallPath.Replace("'", "'\\''");
                    sb.Append($"stat -c '%s|{escaped}' '{escaped}' 2>/dev/null; ");
                }
                var statRes = await ExecuteAsync($"shell \"{sb}\"", serial, true, false, 15, ct);
                if (!statRes.Success) return;

                var byPath = batch.GroupBy(x => x.InstallPath).ToDictionary(g => g.Key, g => g.First());
                foreach (string line in statRes.StdOut.Replace("\r\n", "\n").Split('\n'))
                {
                    int sep = line.IndexOf('|');
                    if (sep <= 0) continue;
                    if (long.TryParse(line[..sep].Trim(), out long sz))
                    {
                        string p = line[(sep + 1)..].Trim();
                        if (byPath.TryGetValue(p, out var pkg))
                            pkg.SizeBytes = sz;
                    }
                }
            }
            finally { statSem.Release(); }
        }));

        var sorted = map.Values
            .OrderBy(p => p.PackageType == AppPackageType.User ? 0 : 1)
            .ThenBy(p => p.AppName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        LogMessage($"[OK] Loaded {sorted.Count} packages ({sorted.Count(p => p.PackageType == AppPackageType.User)} user, {sorted.Count(p => p.PackageType != AppPackageType.User)} system, {sorted.Count(p => p.IsDisabled)} disabled).");
        return sorted;
    }

    public static HashSet<string> ParsePackageNameSet(string stdout)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(stdout)) return set;
        foreach (string raw in stdout.Replace("\r\n", "\n").Split('\n'))
        {
            string line = raw.Trim();
            if (!line.StartsWith("package:", StringComparison.Ordinal)) continue;
            string name = line[8..].Trim();
            int eq = name.LastIndexOf('=');
            if (eq > 0) name = name[(eq + 1)..].Trim();
            if (!string.IsNullOrEmpty(name)) set.Add(name);
        }
        return set;
    }

    public static void ParsePackageVersionsFromDumpsys(string dumpsysOutput, Dictionary<string, AppPackageInfo> packages)
    {
        if (string.IsNullOrWhiteSpace(dumpsysOutput)) return;
        AppPackageInfo? current = null;

        foreach (string raw in dumpsysOutput.Replace("\r\n", "\n").Split('\n'))
        {
            string line = raw.Trim();
            if (line.StartsWith("Package [", StringComparison.Ordinal))
            {
                int end = line.IndexOf(']', 9);
                if (end > 9)
                {
                    string pkgName = line[9..end].Trim();
                    packages.TryGetValue(pkgName, out current);
                }
                else current = null;
            }
            else if (current != null)
            {
                if (line.StartsWith("versionCode=", StringComparison.Ordinal))
                {
                    var m = Regex.Match(line, @"versionCode=(\d+)");
                    if (m.Success && long.TryParse(m.Groups[1].Value, out long vc))
                        current.VersionCode = vc;
                }
                else if (line.StartsWith("versionName=", StringComparison.Ordinal))
                {
                    string ver = line[12..].Trim();
                    if (!string.IsNullOrEmpty(ver) && !string.Equals(ver, "null", StringComparison.OrdinalIgnoreCase))
                        current.Version = ver;
                }
            }
        }
    }

    public async Task<AdbResult> InstallApkAsync(string localPath, string? serial = null, CancellationToken ct = default)
    {
        string ext = Path.GetExtension(localPath).ToLowerInvariant();
        if (ext == ".apk")
            return await ExecuteAsync($"install -r \"{localPath}\"", serial, true, true, 180, ct);

        if (ext is ".apks" or ".xapk")
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"HADB_Split_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            try
            {
                LogMessage($"Extracting split package archive: {Path.GetFileName(localPath)}");
                ZipFile.ExtractToDirectory(localPath, tempDir, true);
                var apks = Directory.GetFiles(tempDir, "*.apk", SearchOption.AllDirectories);
                if (apks.Length == 0)
                {
                    const string err = "Archive does not contain any .apk files.";
                    LogMessage($"[ERROR] {err}");
                    return new AdbResult(-1, string.Empty, err, false, err);
                }

                string args = "install-multiple -r " + string.Join(" ", apks.Select(a => $"\"{a}\""));
                var res = await ExecuteAsync(args, serial, true, true, 240, ct);

                // Push OBBs if present in .xapk
                foreach (var obb in Directory.GetFiles(tempDir, "*.obb", SearchOption.AllDirectories))
                {
                    string pkgDir = Path.GetFileName(Path.GetDirectoryName(obb) ?? "");
                    if (!string.IsNullOrWhiteSpace(pkgDir))
                    {
                        await ExecuteAsync($"shell mkdir -p \"/sdcard/Android/obb/{pkgDir}\"", serial, true, false, 15, ct);
                        await PushPathAsync(obb, $"/sdcard/Android/obb/{pkgDir}/{Path.GetFileName(obb)}", serial, ct);
                    }
                }
                return res;
            }
            finally
            {
                try { Directory.Delete(tempDir, true); } catch { }
            }
        }

        string unsupported = $"Unsupported package format: {ext}";
        return new AdbResult(-1, string.Empty, unsupported, false, unsupported);
    }

    public async Task<AdbResult> UninstallPackageAsync(string packageName, bool keepData = false, string? serial = null, CancellationToken ct = default)
    {
        string flags = keepData ? "-k --user 0" : "--user 0";
        var res = await ExecuteAsync($"uninstall {flags} {packageName}", serial, true, true, 45, ct);
        if (!res.Success)
            res = await ExecuteAsync($"shell pm uninstall {flags} {packageName}", serial, true, true, 45, ct);
        return res;
    }

    public Task<AdbResult> DisablePackageAsync(string packageName, string? serial = null, CancellationToken ct = default)
        => ExecuteAsync($"shell pm disable-user --user 0 {packageName}", serial, true, true, 20, ct);

    public Task<AdbResult> EnablePackageAsync(string packageName, string? serial = null, CancellationToken ct = default)
        => ExecuteAsync($"shell pm enable {packageName}", serial, true, true, 20, ct);

    public Task<AdbResult> ForceStopPackageAsync(string packageName, string? serial = null, CancellationToken ct = default)
        => ExecuteAsync($"shell am force-stop {packageName}", serial, true, true, 15, ct);

    public Task<AdbResult> ClearPackageDataAsync(string packageName, string? serial = null, CancellationToken ct = default)
        => ExecuteAsync($"shell pm clear {packageName}", serial, true, true, 20, ct);

    public async Task<AdbResult> ExtractApkAsync(string packageName, string destinationFolder, string? serial = null, CancellationToken ct = default)
    {
        var pathRes = await ExecuteAsync($"shell pm path {packageName}", serial, true, false, 15, ct);
        if (!pathRes.Success)
            return new AdbResult(-1, string.Empty, $"Could not resolve APK path for {packageName}.", false, pathRes.CombinedOutput);

        var paths = pathRes.StdOut.Replace("\r\n", "\n").Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.StartsWith("package:", StringComparison.Ordinal))
            .Select(l => l[8..].Trim())
            .Where(l => !string.IsNullOrEmpty(l))
            .ToList();

        if (paths.Count == 0)
            return new AdbResult(-1, string.Empty, $"No APK paths returned for {packageName}.", false, "No APK paths returned.");

        Directory.CreateDirectory(destinationFolder);
        if (paths.Count == 1)
        {
            string outFile = Path.Combine(destinationFolder, $"{packageName}.apk");
            return await PullPathAsync(paths[0], outFile, serial, ct);
        }

        string splitDir = Path.Combine(destinationFolder, $"{packageName}_splits");
        Directory.CreateDirectory(splitDir);
        int ok = 0;
        foreach (string p in paths)
        {
            string outFile = Path.Combine(splitDir, Path.GetFileName(p));
            var r = await PullPathAsync(p, outFile, serial, ct);
            if (r.Success) ok++;
        }
        LogMessage($"[OK] Extracted {ok}/{paths.Count} split APKs to {splitDir}");
        return new AdbResult(ok > 0 ? 0 : -1, splitDir, string.Empty, ok > 0, splitDir);
    }

    // ==================== Files & Data Backup ====================

    public async Task<bool> RemotePathExistsAsync(string remotePath, string? serial = null, CancellationToken ct = default)
    {
        string escaped = remotePath.Replace("'", "'\\''");
        var res = await ExecuteAsync($"shell \"[ -e '{escaped}' ] && echo EXISTS\"", serial, true, false, 10, ct);
        return res.Success && res.StdOut.Contains("EXISTS", StringComparison.Ordinal);
    }

    public Task<AdbResult> PullPathAsync(string remotePath, string localPath, string? serial = null, CancellationToken ct = default)
        => ExecuteAsync($"pull \"{remotePath}\" \"{localPath}\"", serial, true, true, 600, ct);

    public Task<AdbResult> PushPathAsync(string localPath, string remotePath, string? serial = null, CancellationToken ct = default)
        => ExecuteAsync($"push \"{localPath}\" \"{remotePath}\"", serial, true, true, 600, ct);

    // ==================== Contacts ====================

    public async Task<(List<ContactInfo> Contacts, string? ErrorMessage)> QueryContactsAsync(string? serial = null, CancellationToken ct = default)
    {
        var contacts = new List<ContactInfo>();
        var res = await ExecuteAsync("shell content query --uri content://com.android.contacts/data --projection display_name:data1:mimetype", serial, true, false, 30, ct);
        string combined = res.CombinedOutput;

        if (!res.Success ||
            combined.Contains("SecurityException", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("Permission Denial", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("Error while accessing provider", StringComparison.OrdinalIgnoreCase))
        {
            string err = "Direct shell contacts query was restricted by this device's OEM ROM or Android security policy (common on MIUI/HyperOS, Samsung Knox, ColorOS, or Android 14+ restricted profiles). Enable 'USB Debugging (Security Settings)' if available, or export contacts to .vcf from the phone's Contacts app and pull via Data Backup.";
            return (contacts, err);
        }

        if (combined.Contains("No result found", StringComparison.OrdinalIgnoreCase))
        {
            LogMessage("[INFO] Contacts provider returned 0 rows.");
            return (contacts, null);
        }

        var map = new Dictionary<string, ContactInfo>(StringComparer.OrdinalIgnoreCase);
        var rowRegex = new Regex(@"^Row:\s*\d+\s+display_name=(?<name>.*?),\s*data1=(?<data1>.*?),\s*mimetype=(?<mime>.*)$");

        foreach (string raw in res.StdOut.Replace("\r\n", "\n").Split('\n'))
        {
            var m = rowRegex.Match(raw.Trim());
            if (!m.Success) continue;

            string name = m.Groups["name"].Value.Trim();
            string data1 = m.Groups["data1"].Value.Trim();
            string mime = m.Groups["mime"].Value.Trim();
            if (string.IsNullOrEmpty(name) || string.Equals(name, "NULL", StringComparison.OrdinalIgnoreCase))
                name = "Unnamed Contact";

            if (!map.TryGetValue(name, out var contact))
            {
                contact = new ContactInfo { DisplayName = name };
                map[name] = contact;
            }

            if (string.IsNullOrEmpty(data1) || string.Equals(data1, "NULL", StringComparison.OrdinalIgnoreCase))
                continue;

            if (mime.Contains("phone_v2", StringComparison.OrdinalIgnoreCase) && !contact.PhoneNumbers.Contains(data1))
                contact.PhoneNumbers.Add(data1);
            else if (mime.Contains("email_v2", StringComparison.OrdinalIgnoreCase) && !contact.Emails.Contains(data1))
                contact.Emails.Add(data1);
            else if (mime.Contains("organization", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(contact.Organization))
                contact.Organization = data1;
        }

        contacts = map.Values.OrderBy(c => c.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
        LogMessage($"[OK] Parsed {contacts.Count} unique contacts from device.");
        return (contacts, null);
    }

    public async Task ExportContactsToVcfAsync(IEnumerable<ContactInfo> contacts, string filePath)
    {
        var sb = new StringBuilder();
        int count = 0;
        foreach (var c in contacts)
        {
            sb.AppendLine("BEGIN:VCARD");
            sb.AppendLine("VERSION:3.0");
            sb.AppendLine($"N:{EscapeVCardValue(c.DisplayName)};;;");
            sb.AppendLine($"FN:{EscapeVCardValue(c.DisplayName)}");
            foreach (string phone in c.PhoneNumbers)
                sb.AppendLine($"TEL;TYPE=CELL:{phone.Trim()}");
            foreach (string email in c.Emails)
                sb.AppendLine($"EMAIL;TYPE=INTERNET:{email.Trim()}");
            if (!string.IsNullOrWhiteSpace(c.Organization))
                sb.AppendLine($"ORG:{EscapeVCardValue(c.Organization)}");
            sb.AppendLine("END:VCARD");
            count++;
        }

        await File.WriteAllTextAsync(filePath, sb.ToString(), new UTF8Encoding(false));
        LogMessage($"[OK] Exported {count} contacts to vCard 3.0 file: {filePath}");
    }

    private static string EscapeVCardValue(string val)
        => (val ?? string.Empty).Replace("\\", "\\\\").Replace(";", "\\;").Replace(",", "\\,").Replace("\r", "").Replace("\n", "\\n");

    public async Task<AdbResult> ImportVcfToDeviceAsync(string localVcfPath, string? serial = null, CancellationToken ct = default)
    {
        const string remotePath = "/sdcard/Download/hadb_import.vcf";
        var pushRes = await PushPathAsync(localVcfPath, remotePath, serial, ct);
        if (!pushRes.Success) return pushRes;

        var intentRes = await ExecuteAsync(
            $"shell am start -t text/x-vcard -d file://{remotePath} -a android.intent.action.VIEW",
            serial, true, true, 15, ct);

        if (intentRes.CombinedOutput.Contains("FileUriExposedException", StringComparison.OrdinalIgnoreCase))
        {
            LogMessage($"[WARN] Android blocked direct file:// URI intent (Android 7+ FileUriExposedException). File pushed to {remotePath} — open Files/Contacts on device to import.");
            return new AdbResult(0, remotePath, string.Empty, true, remotePath);
        }

        LogMessage("[OK] Contacts import intent triggered on device. Confirm import on the phone screen if prompted.");
        return intentRes;
    }

    // ==================== Adware Scanner ====================

    public async Task<List<AdwareThreatInfo>> ScanForAdwareAsync(
        string? serial = null,
        IProgress<(int Percent, string Message)>? progress = null,
        CancellationToken ct = default)
    {
        var threats = new List<AdwareThreatInfo>();
        progress?.Report((5, "Enumerating installed packages..."));

        var pkgList = await GetInstalledPackagesAsync(serial, null, ct);
        if (pkgList.Count == 0) return threats;

        progress?.Report((20, "Inspecting active Device Administrators (dumpsys device_policy)..."));
        var dpmRes = await ExecuteAsync("shell dumpsys device_policy", serial, true, false, 20, ct);
        var adminMap = ParseActiveDeviceAdmins(dpmRes.StdOut);

        progress?.Report((35, "Checking launcher activity registrations..."));
        var launcherRes = await ExecuteAsync("shell cmd package query-activities --brief -a android.intent.action.MAIN -c android.intent.category.LAUNCHER", serial, true, false, 20, ct);
        var launcherPackages = new HashSet<string>(StringComparer.Ordinal);
        bool launcherCheckSupported = launcherRes.Success && !launcherRes.CombinedOutput.Contains("Unknown command", StringComparison.OrdinalIgnoreCase);

        if (launcherCheckSupported)
        {
            foreach (string raw in launcherRes.StdOut.Replace("\r\n", "\n").Split('\n'))
            {
                string line = raw.Trim();
                int slash = line.IndexOf('/');
                if (slash > 0) launcherPackages.Add(line[..slash].Trim());
            }
        }

        var candidates = pkgList
            .Where(p => p.PackageType == AppPackageType.User || adminMap.ContainsKey(p.PackageName))
            .ToList();

        LogMessage($"[INFO] Scanning {candidates.Count} user/admin packages for adware indicators...");

        for (int i = 0; i < candidates.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var pkg = candidates[i];
            int pct = 40 + (int)(55.0 * i / Math.Max(1, candidates.Count));
            progress?.Report((pct, $"Analyzing ({i + 1}/{candidates.Count}): {pkg.PackageName}"));

            var dumpRes = await ExecuteAsync($"shell dumpsys package {pkg.PackageName}", serial, true, false, 10, ct);
            string dump = dumpRes.StdOut;

            bool isHiddenLauncher = launcherCheckSupported
                && !launcherPackages.Contains(pkg.PackageName)
                && !dump.Contains("android.intent.category.LAUNCHER", StringComparison.Ordinal)
                && !pkg.InstallPath.Contains("/overlay/", StringComparison.OrdinalIgnoreCase)
                && !pkg.PackageName.Contains("auto_generated_rro", StringComparison.OrdinalIgnoreCase);

            bool hasOverlay = IsPermissionGrantedInDumpsys(dump, "android.permission.SYSTEM_ALERT_WINDOW");
            bool hasInstaller = IsPermissionGrantedInDumpsys(dump, "android.permission.REQUEST_INSTALL_PACKAGES");
            bool isAdmin = adminMap.TryGetValue(pkg.PackageName, out string? adminComp);

            var indicators = new List<string>();
            int score = 0;

            if (isHiddenLauncher) { indicators.Add("Hidden Launcher Icon"); score += 35; }
            if (hasOverlay) { indicators.Add("Overlay Abuse (SYSTEM_ALERT_WINDOW)"); score += 30; }
            if (hasInstaller) { indicators.Add("Silent App Dropper (REQUEST_INSTALL_PACKAGES)"); score += 25; }
            if (isAdmin) { indicators.Add("Active Device Admin Lock"); score += 45; }

            if (score == 0) continue;

            var risk = score >= 80 ? ThreatRiskLevel.Critical
                     : score >= 55 ? ThreatRiskLevel.High
                     : score >= 30 ? ThreatRiskLevel.Medium
                     : ThreatRiskLevel.Low;

            threats.Add(new AdwareThreatInfo
            {
                PackageName = pkg.PackageName,
                InstallPath = pkg.InstallPath,
                HasHiddenLauncher = isHiddenLauncher,
                HasOverlayPermission = hasOverlay,
                HasInstallPackagesPermission = hasInstaller,
                IsDeviceAdmin = isAdmin,
                DeviceAdminComponent = adminComp ?? string.Empty,
                Indicators = indicators,
                RiskScore = score,
                RiskLevel = risk,
                IsSelected = risk >= ThreatRiskLevel.High
            });
        }

        threats = threats.OrderByDescending(t => t.RiskScore).ToList();
        progress?.Report((100, $"Scan complete. {threats.Count} suspicious package(s) detected."));
        LogMessage($"[OK] Adware scan complete: {threats.Count} suspicious package(s) detected ({threats.Count(t => t.RiskLevel >= ThreatRiskLevel.High)} High/Critical).");
        return threats;
    }

    public static Dictionary<string, string> ParseActiveDeviceAdmins(string dumpsysOutput)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(dumpsysOutput)) return map;

        bool inAdminSection = false;
        var compRegex = new Regex(@"ComponentInfo\{([a-zA-Z0-9._]+)/([a-zA-Z0-9._$]+)\}");
        foreach (string raw in dumpsysOutput.Replace("\r\n", "\n").Split('\n'))
        {
            string line = raw.Trim();
            if (line.Contains("Enabled Device Admins", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("mAdminList", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("Active admins", StringComparison.OrdinalIgnoreCase))
                inAdminSection = true;

            if (!inAdminSection) continue;
            var m = compRegex.Match(line);
            if (m.Success)
            {
                string pkg = m.Groups[1].Value;
                string comp = $"{pkg}/{m.Groups[2].Value}";
                map[pkg] = comp;
            }
        }
        return map;
    }

    public static bool IsPermissionGrantedInDumpsys(string dumpsysText, string permission)
    {
        if (string.IsNullOrWhiteSpace(dumpsysText)) return false;
        int idx = 0;
        while ((idx = dumpsysText.IndexOf(permission, idx, StringComparison.Ordinal)) >= 0)
        {
            int lineEnd = dumpsysText.IndexOf('\n', idx);
            string line = lineEnd > idx ? dumpsysText[idx..lineEnd] : dumpsysText[idx..];
            if (line.Contains("granted=true", StringComparison.OrdinalIgnoreCase))
                return true;
            idx += permission.Length;
        }
        return false;
    }

    public async Task<AdbResult> RemoveAdminAndUninstallAsync(AdwareThreatInfo threat, string? serial = null, CancellationToken ct = default)
    {
        if (threat.IsDeviceAdmin && !string.IsNullOrWhiteSpace(threat.DeviceAdminComponent))
        {
            LogMessage($"Removing active Device Admin lock: {threat.DeviceAdminComponent}");
            await ExecuteAsync($"shell dpm remove-active-admin {threat.DeviceAdminComponent}", serial, true, true, 15, ct);
        }
        return await UninstallPackageAsync(threat.PackageName, false, serial, ct);
    }

    // ==================== Sideload & TWRP ====================

    public Task<AdbResult> StartTwrpSideloadModeAsync(string? serial = null, CancellationToken ct = default)
        => ExecuteAsync("shell twrp sideload", serial, true, true, 15, ct);

    public async Task<AdbResult> WipeTwrpCachesAsync(string? serial = null, CancellationToken ct = default)
    {
        LogMessage("[INFO] Running TWRP cache & Dalvik/ART cache wipe...");
        var r1 = await ExecuteAsync("shell twrp wipe cache", serial, true, true, 60, ct);
        var r2 = await ExecuteAsync("shell twrp wipe dalvik", serial, true, true, 60, ct);
        return r1.Success && r2.Success ? r2 : (r1.Success ? r2 : r1);
    }

    public async Task<AdbResult> SideloadZipAsync(
        string zipPath,
        string? serial = null,
        IProgress<(int Percent, string Status)>? progress = null,
        CancellationToken ct = default)
    {
        string args = FormatArgs($"sideload \"{zipPath}\"", serial, true);
        LogMessage($"> adb {args}");

        var psi = new ProcessStartInfo
        {
            FileName = AdbExecutablePath,
            Arguments = args,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        try
        {
            using var proc = new Process { StartInfo = psi };
            if (!proc.Start())
                return new AdbResult(-1, string.Empty, "Failed to launch adb.exe for sideload.", false, "Failed to launch adb.exe for sideload.");
            ProcessTracker.Register(proc);

            var pctRegex = new Regex(@"~(\d{1,3})%");
            var outputSb = new StringBuilder();

            void HandleLine(string? data, bool isErr)
            {
                if (string.IsNullOrWhiteSpace(data)) return;
                lock (outputSb) outputSb.AppendLine(data);
                LogMessage(isErr ? $"[STDERR] {data}" : $"  {data}");
                var m = pctRegex.Match(data);
                if (m.Success && int.TryParse(m.Groups[1].Value, out int pct))
                    progress?.Report((Math.Clamp(pct, 0, 100), $"Sideloading {Path.GetFileName(zipPath)} ({pct}%)..."));
                else if (data.Contains("Total xfer:", StringComparison.OrdinalIgnoreCase))
                    progress?.Report((100, $"Completed: {data.Trim()}"));
            }

            proc.OutputDataReceived += (_, e) => HandleLine(e.Data, false);
            proc.ErrorDataReceived += (_, e) => HandleLine(e.Data, true);
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();

            try
            {
                await proc.WaitForExitAsync(ct);
            }
            catch (OperationCanceledException)
            {
                try { if (!proc.HasExited) proc.Kill(true); } catch { }
                LogMessage("[WARN] ADB Sideload cancelled by user.");
                return new AdbResult(-1, string.Empty, "Sideload cancelled by user.", false, "Sideload cancelled by user.");
            }
            finally
            {
                ProcessTracker.Unregister(proc);
            }

            string all = outputSb.ToString();
            bool ok = proc.ExitCode == 0;
            if (ok) LogMessage($"[OK] ADB Sideload finished for {Path.GetFileName(zipPath)}.");
            else LogMessage($"[ERROR] ADB Sideload failed (exit code {proc.ExitCode}).");

            return new AdbResult(proc.ExitCode, all, string.Empty, ok, all);
        }
        catch (Exception ex)
        {
            LogMessage($"[ERROR] Sideload exception: {ex.Message}");
            return new AdbResult(-1, string.Empty, ex.Message, false, ex.Message);
        }
    }
}
