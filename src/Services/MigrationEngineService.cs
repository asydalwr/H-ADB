using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using H_ADB.Models;

namespace H_ADB.Services;

/// <summary>
/// Brand-agnostic pipelined phone-to-phone migration engine with pause/resume, skip,
/// split-APK + OBB support, Companion Helper bridge, and verification reporting.
/// </summary>
public sealed class MigrationEngineService
{
    private readonly AdbService _adb;
    private readonly CompanionBridgeService _bridge;

    private volatile bool _isPaused;
    private CancellationTokenSource? _itemSkipCts;
    private readonly object _sync = new();

    public bool IsPaused => _isPaused;

    public MigrationEngineService(AdbService adb, CompanionBridgeService bridge)
    {
        _adb = adb;
        _bridge = bridge;
    }

    public void SetPaused(bool paused) => _isPaused = paused;

    public void SkipCurrentItem()
    {
        lock (_sync)
        {
            try { _itemSkipCts?.Cancel(); } catch { }
        }
    }

    private async Task WaitIfPausedAsync(CancellationToken ct)
    {
        while (_isPaused && !ct.IsCancellationRequested)
            await Task.Delay(200, ct);
    }

    public async Task<(long FreeBytes, long TotalBytes)> GetDeviceStorageAsync(string serial, CancellationToken ct = default)
    {
        var res = await _adb.ExecuteAsync("shell \"df -k /data 2>/dev/null | tail -n 1\"", serial, true, false, 8, ct);
        if (!res.Success) return (0, 0);
        var parts = Regex.Split(res.StdOut.Trim(), @"\s+");
        if (parts.Length >= 4 && long.TryParse(parts[1], out long totalKb) && long.TryParse(parts[3], out long availKb))
            return (availKb * 1024L, totalKb * 1024L);
        return (0, 0);
    }

    public async Task<long> EstimateRemotePathsBytesAsync(string serial, IEnumerable<string> remotePaths, CancellationToken ct = default)
    {
        long total = 0;
        foreach (string rp in remotePaths)
        {
            string esc = rp.Replace("'", "'\\''");
            var res = await _adb.ExecuteAsync($"shell \"du -sk '{esc}' 2>/dev/null | head -n 1\"", serial, true, false, 12, ct);
            if (!res.Success) continue;
            var m = Regex.Match(res.StdOut.Trim(), @"^(\d+)");
            if (m.Success && long.TryParse(m.Groups[1].Value, out long kb))
                total += kb * 1024L;
        }
        return total;
    }

    public async Task<List<RemoteFolderEntry>> ListSdcardFoldersAsync(string serial, string basePath = "/sdcard", CancellationToken ct = default)
    {
        var list = new List<RemoteFolderEntry>();
        string esc = basePath.Replace("'", "'\\''");
        var res = await _adb.ExecuteAsync($"shell \"ls -1p '{esc}' 2>/dev/null\"", serial, true, false, 12, ct);
        if (!res.Success) return list;

        var dirs = res.StdOut.Replace("\r\n", "\n").Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.EndsWith("/", StringComparison.Ordinal))
            .Select(l => l.TrimEnd('/'))
            .Where(l => !string.IsNullOrEmpty(l) && l is not "Android" and not ".")
            .OrderBy(l => l, StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (string d in dirs)
        {
            string full = $"{basePath.TrimEnd('/')}/{d}";
            long sz = await EstimateRemotePathsBytesAsync(serial, new[] { full }, ct);
            list.Add(new RemoteFolderEntry { Name = d, FullPath = full, SizeBytes = sz });
        }
        return list;
    }

    public async Task<List<AccountChecklistItem>> GetRegisteredAccountsAsync(string serial, CancellationToken ct = default)
    {
        var items = new List<AccountChecklistItem>();
        var res = await _adb.ExecuteAsync("shell dumpsys account", serial, true, false, 15, ct);
        if (!res.Success) return items;

        var rx = new Regex(@"Account\s*\{name=([^,}]+),\s*type=([^}]+)\}");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (Match m in rx.Matches(res.StdOut))
        {
            string name = m.Groups[1].Value.Trim();
            string type = m.Groups[2].Value.Trim();
            string key = $"{type}|{name}";
            if (seen.Add(key))
                items.Add(new AccountChecklistItem { AccountName = name, AccountType = type });
        }
        return items;
    }

    public Task OpenAddAccountOnTargetAsync(string targetSerial, CancellationToken ct = default)
        => _adb.ExecuteAsync("shell am start -a android.settings.ADD_ACCOUNT_SETTINGS", targetSerial, true, true, 10, ct);

    public async Task<List<MigrationItemResult>> ExecuteMigrationAsync(
        MigrationPlan plan,
        IProgress<MigrationProgressSnapshot>? progress,
        CancellationToken ct)
    {
        var results = new List<MigrationItemResult>();
        var sw = Stopwatch.StartNew();
        long transferredBytes = 0;
        long totalEstBytes = Math.Max(1, plan.EstimatedTotalBytes);

        int appsTotal = plan.SelectedApps.Count;
        int msgTasksTotal = (plan.MigrateContacts ? 1 : 0) + (plan.MigrateSms ? 1 : 0) + (plan.MigrateCallLogs ? 1 : 0);
        int mediaTotal = plan.MediaCategories.Count + plan.CustomFolders.Count + (plan.MigrateSafeSettings ? 1 : 0);
        int grandTotal = Math.Max(1, appsTotal + msgTasksTotal + mediaTotal);
        int grandDone = 0, appsDone = 0, msgDone = 0, mediaDone = 0;

        void Report(string stage, string item)
        {
            double sec = Math.Max(0.25, sw.Elapsed.TotalSeconds);
            double mbps = (transferredBytes / (1024.0 * 1024.0)) / sec;
            long remainingBytes = Math.Max(0, totalEstBytes - transferredBytes);
            string eta = mbps > 0.05
                ? TimeSpan.FromSeconds(remainingBytes / (mbps * 1024.0 * 1024.0)).ToString(@"mm\:ss")
                : "—";

            progress?.Report(new MigrationProgressSnapshot
            {
                OverallPercent = Math.Clamp(100.0 * grandDone / grandTotal, 0, 100),
                AppsPercent = appsTotal > 0 ? Math.Clamp(100.0 * appsDone / appsTotal, 0, 100) : 100,
                MessagesPercent = msgTasksTotal > 0 ? Math.Clamp(100.0 * msgDone / msgTasksTotal, 0, 100) : 100,
                MediaPercent = mediaTotal > 0 ? Math.Clamp(100.0 * mediaDone / mediaTotal, 0, 100) : 100,
                CurrentStage = stage,
                CurrentItem = item,
                SpeedMbps = mbps,
                EtaDisplay = eta,
                TransferredBytes = transferredBytes,
                TotalBytes = totalEstBytes
            });
        }

        // 1. Applications Pipeline (Base + Split APKs + OBB, zero disk bloat)
        foreach (var app in plan.SelectedApps)
        {
            ct.ThrowIfCancellationRequested();
            await WaitIfPausedAsync(ct);

            Report("Applications", $"{app.AppName} ({app.PackageName})");
            using var skipCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            lock (_sync) _itemSkipCts = skipCts;

            try
            {
                var outcome = await MigrateSingleAppAsync(plan.SourceSerial, plan.TargetSerial, app, skipCts.Token);
                results.Add(outcome);
                if (outcome.Outcome == MigrationItemOutcome.Succeeded)
                    transferredBytes += Math.Max(0, app.SizeBytes);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                results.Add(new MigrationItemResult
                {
                    Category = "App",
                    ItemKey = app.PackageName,
                    ItemName = app.AppName,
                    Outcome = MigrationItemOutcome.Skipped,
                    Reason = "Skipped by user"
                });
            }
            finally
            {
                lock (_sync) _itemSkipCts = null;
                appsDone++;
                grandDone++;
                Report("Applications", app.AppName);
            }
        }

        // 2. Contacts, SMS & Call Logs Pipeline (Companion Helper over adb forward + fallback)
        if (msgTasksTotal > 0)
        {
            const int srcPort = 27191;
            const int dstPort = 27192;
            bool bridgeReady = false;

            if (plan.UseCompanionHelper)
            {
                Report("Messages & Contacts", "Starting H-ADB Helper bridge...");
                bool sOk = await _bridge.EnsureInstalledAndStartedAsync(plan.SourceSerial, srcPort, ct);
                bool tOk = await _bridge.EnsureInstalledAndStartedAsync(plan.TargetSerial, dstPort, ct);
                bridgeReady = sOk && tOk;
            }

            try
            {
                if (plan.MigrateContacts)
                {
                    await WaitIfPausedAsync(ct);
                    Report("Messages & Contacts", "Contacts");
                    results.Add(await MigrateContactsAsync(plan.SourceSerial, plan.TargetSerial, bridgeReady, srcPort, dstPort, ct));
                    msgDone++; grandDone++;
                    Report("Messages & Contacts", "Contacts");
                }

                if (plan.MigrateSms)
                {
                    await WaitIfPausedAsync(ct);
                    Report("Messages & Contacts", "SMS Messages");
                    results.Add(await MigrateSmsAsync(bridgeReady, srcPort, dstPort, plan.TargetSerial, ct));
                    msgDone++; grandDone++;
                    Report("Messages & Contacts", "SMS Messages");
                }

                if (plan.MigrateCallLogs)
                {
                    await WaitIfPausedAsync(ct);
                    Report("Messages & Contacts", "Call Logs");
                    results.Add(await MigrateCallsAsync(bridgeReady, srcPort, dstPort, ct));
                    msgDone++; grandDone++;
                    Report("Messages & Contacts", "Call Logs");
                }
            }
            finally
            {
                if (plan.UseCompanionHelper)
                {
                    await _bridge.RemoveForwardAsync(plan.SourceSerial, srcPort);
                    await _bridge.RemoveForwardAsync(plan.TargetSerial, dstPort);
                }
            }
        }

        // 3. Files, Media & Custom /sdcard Folders Pipeline (auto-cleaned per folder)
        foreach (var cat in plan.MediaCategories)
        {
            ct.ThrowIfCancellationRequested();
            await WaitIfPausedAsync(ct);
            Report("Files & Media", cat.Title);

            using var skipCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            lock (_sync) _itemSkipCts = skipCts;
            try
            {
                var res = await MigrateRemotePathsGroupAsync(plan.SourceSerial, plan.TargetSerial, "Media", cat.Id, cat.Title, cat.RemotePaths, skipCts.Token);
                results.Add(res);
                if (res.Outcome == MigrationItemOutcome.Succeeded)
                    transferredBytes += Math.Max(0, cat.EstimatedBytes);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                results.Add(new MigrationItemResult { Category = "Media", ItemKey = cat.Id, ItemName = cat.Title, Outcome = MigrationItemOutcome.Skipped, Reason = "Skipped by user" });
            }
            finally
            {
                lock (_sync) _itemSkipCts = null;
                mediaDone++; grandDone++;
                Report("Files & Media", cat.Title);
            }
        }

        foreach (var folder in plan.CustomFolders)
        {
            ct.ThrowIfCancellationRequested();
            await WaitIfPausedAsync(ct);
            Report("Custom Folders", folder.FullPath);

            using var skipCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            lock (_sync) _itemSkipCts = skipCts;
            try
            {
                var res = await MigrateRemotePathsGroupAsync(plan.SourceSerial, plan.TargetSerial, "CustomFolder", folder.FullPath, folder.FullPath, new[] { folder.FullPath }, skipCts.Token);
                results.Add(res);
                if (res.Outcome == MigrationItemOutcome.Succeeded)
                    transferredBytes += Math.Max(0, folder.SizeBytes);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                results.Add(new MigrationItemResult { Category = "CustomFolder", ItemKey = folder.FullPath, ItemName = folder.FullPath, Outcome = MigrationItemOutcome.Skipped, Reason = "Skipped by user" });
            }
            finally
            {
                lock (_sync) _itemSkipCts = null;
                mediaDone++; grandDone++;
                Report("Custom Folders", folder.FullPath);
            }
        }

        if (plan.MigrateSafeSettings)
        {
            await WaitIfPausedAsync(ct);
            Report("Settings", "Safe UI & Display Preferences");
            string tmpSet = Path.Combine(Path.GetTempPath(), $"HADB_Set_{Guid.NewGuid():N}.txt");
            try
            {
                int exp = await _adb.ExportSafeSettingsAsync(plan.SourceSerial, tmpSet, ct);
                int imp = exp > 0 ? await _adb.ImportSafeSettingsAsync(plan.TargetSerial, tmpSet, ct) : 0;
                results.Add(new MigrationItemResult
                {
                    Category = "Settings",
                    ItemKey = "safe_settings",
                    ItemName = "Display & UI Preferences",
                    Outcome = imp > 0 ? MigrationItemOutcome.Succeeded : MigrationItemOutcome.Skipped,
                    Reason = $"Applied {imp}/{exp} preferences"
                });
            }
            finally
            {
                try { if (File.Exists(tmpSet)) File.Delete(tmpSet); } catch { }
                mediaDone++; grandDone++;
                Report("Settings", "Completed");
            }
        }

        return results;
    }

    private async Task<MigrationItemResult> MigrateSingleAppAsync(string src, string dst, AppPackageInfo app, CancellationToken ct)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"HADB_App_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var pathRes = await _adb.ExecuteAsync($"shell pm path {app.PackageName}", src, true, false, 15, ct);
            if (!pathRes.Success)
                return new MigrationItemResult { Category = "App", ItemKey = app.PackageName, ItemName = app.AppName, Outcome = MigrationItemOutcome.Failed, Reason = "Could not resolve APK paths on Source" };

            var remoteApks = pathRes.StdOut.Replace("\r\n", "\n").Split('\n')
                .Select(l => l.Trim())
                .Where(l => l.StartsWith("package:", StringComparison.Ordinal))
                .Select(l => l[8..].Trim())
                .Where(l => !string.IsNullOrEmpty(l))
                .ToList();

            if (remoteApks.Count == 0)
                return new MigrationItemResult { Category = "App", ItemKey = app.PackageName, ItemName = app.AppName, Outcome = MigrationItemOutcome.Failed, Reason = "No APK paths returned" };

            var localApks = new List<string>();
            foreach (string rp in remoteApks)
            {
                string localFile = Path.Combine(tempDir, Path.GetFileName(rp));
                var pull = await _adb.PullPathAsync(rp, localFile, src, ct);
                if (!pull.Success || !File.Exists(localFile))
                    return new MigrationItemResult { Category = "App", ItemKey = app.PackageName, ItemName = app.AppName, Outcome = MigrationItemOutcome.Failed, Reason = $"Pull failed: {pull.StdErr}" };
                localApks.Add(localFile);
            }

            AdbResult installRes;
            if (localApks.Count == 1)
                installRes = await _adb.ExecuteAsync($"install -r \"{localApks[0]}\"", dst, true, true, 180, ct);
            else
                installRes = await _adb.ExecuteAsync("install-multiple -r " + string.Join(" ", localApks.Select(a => $"\"{a}\"")), dst, true, true, 240, ct);

            if (!installRes.Success)
                return new MigrationItemResult
                {
                    Category = "App",
                    ItemKey = app.PackageName,
                    ItemName = app.AppName,
                    Outcome = MigrationItemOutcome.Failed,
                    Reason = ClassifyInstallFailure(installRes.CombinedOutput)
                };

            // Migrate matching OBB directory if present on Source
            string remoteObb = $"/sdcard/Android/obb/{app.PackageName}";
            if (await _adb.RemotePathExistsAsync(remoteObb, src, ct))
            {
                string localObb = Path.Combine(tempDir, "obb");
                Directory.CreateDirectory(localObb);
                var obbPull = await _adb.PullPathAsync(remoteObb, localObb, src, ct);
                if (obbPull.Success)
                {
                    await _adb.ExecuteAsync("shell mkdir -p \"/sdcard/Android/obb\"", dst, true, false, 10, ct);
                    await _adb.PushPathAsync(localObb, $"/sdcard/Android/obb/{app.PackageName}", dst, ct);
                }
            }

            return new MigrationItemResult
            {
                Category = "App",
                ItemKey = app.PackageName,
                ItemName = $"{app.AppName} ({localApks.Count} APK{(localApks.Count > 1 ? "s" : "")})",
                Outcome = MigrationItemOutcome.Succeeded,
                Reason = localApks.Count > 1 ? $"Installed {localApks.Count} split APKs" : "Installed"
            };
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    private async Task<MigrationItemResult> MigrateContactsAsync(string src, string dst, bool bridgeReady, int srcPort, int dstPort, CancellationToken ct)
    {
        if (bridgeReady)
        {
            var exp = await _bridge.SendCommandAsync(srcPort, new JsonObject { ["cmd"] = "export_contacts" }, 60000, ct);
            if (exp?["ok"]?.GetValue<bool>() == true && exp["items"] is JsonArray items)
            {
                if (items.Count == 0)
                    return new MigrationItemResult { Category = "Contacts", ItemKey = "contacts", ItemName = "Contacts", Outcome = MigrationItemOutcome.Skipped, Reason = "0 contacts on Source" };

                var imp = await _bridge.SendCommandAsync(dstPort, new JsonObject { ["cmd"] = "import_contacts", ["items"] = items.DeepClone() }, 120000, ct);
                if (imp?["ok"]?.GetValue<bool>() == true)
                {
                    int cnt = imp["imported"]?.GetValue<int>() ?? items.Count;
                    return new MigrationItemResult { Category = "Contacts", ItemKey = "contacts", ItemName = "Contacts", Outcome = MigrationItemOutcome.Succeeded, Reason = $"Migrated {cnt} contacts via Helper" };
                }
                return new MigrationItemResult { Category = "Contacts", ItemKey = "contacts", ItemName = "Contacts", Outcome = MigrationItemOutcome.Failed, Reason = imp?["error"]?.GetValue<string>() ?? "Helper import failed" };
            }
        }

        // Fallback: direct ADB content query + VCF push
        var (contacts, err) = await _adb.QueryContactsAsync(src, ct);
        if (contacts.Count == 0)
            return new MigrationItemResult { Category = "Contacts", ItemKey = "contacts", ItemName = "Contacts", Outcome = string.IsNullOrEmpty(err) ? MigrationItemOutcome.Skipped : MigrationItemOutcome.Failed, Reason = err ?? "0 contacts" };

        string vcf = Path.Combine(Path.GetTempPath(), $"HADB_Contacts_{Guid.NewGuid():N}.vcf");
        try
        {
            await _adb.ExportContactsToVcfAsync(contacts, vcf);
            var res = await _adb.ImportVcfToDeviceAsync(vcf, dst, ct);
            return new MigrationItemResult
            {
                Category = "Contacts",
                ItemKey = "contacts",
                ItemName = "Contacts (vCard)",
                Outcome = res.Success ? MigrationItemOutcome.Succeeded : MigrationItemOutcome.Failed,
                Reason = res.Success ? $"Pushed {contacts.Count} contacts (.vcf)" : res.StdErr
            };
        }
        finally
        {
            try { if (File.Exists(vcf)) File.Delete(vcf); } catch { }
        }
    }

    private async Task<MigrationItemResult> MigrateSmsAsync(bool bridgeReady, int srcPort, int dstPort, string dstSerial, CancellationToken ct)
    {
        if (!bridgeReady)
            return new MigrationItemResult { Category = "Messages", ItemKey = "sms", ItemName = "SMS Messages", Outcome = MigrationItemOutcome.Failed, Reason = "H-ADB Helper bridge required for SMS migration" };

        var exp = await _bridge.SendCommandAsync(srcPort, new JsonObject { ["cmd"] = "export_sms" }, 60000, ct);
        if (exp?["ok"]?.GetValue<bool>() != true || exp["items"] is not JsonArray items)
            return new MigrationItemResult { Category = "Messages", ItemKey = "sms", ItemName = "SMS Messages", Outcome = MigrationItemOutcome.Failed, Reason = exp?["error"]?.GetValue<string>() ?? "Grant READ_SMS permission in H-ADB Helper on Source" };

        if (items.Count == 0)
            return new MigrationItemResult { Category = "Messages", ItemKey = "sms", ItemName = "SMS Messages", Outcome = MigrationItemOutcome.Skipped, Reason = "0 SMS messages on Source" };

        // Check if Target helper holds Default SMS role; if not, prompt on Target and wait up to 20s
        var ping = await _bridge.PingAsync(dstPort, ct);
        if (!ping.IsDefaultSms)
        {
            await _bridge.RequestDefaultSmsRoleAsync(dstSerial, ct);
            for (int i = 0; i < 20; i++)
            {
                ct.ThrowIfCancellationRequested();
                await Task.Delay(1000, ct);
                ping = await _bridge.PingAsync(dstPort, ct);
                if (ping.IsDefaultSms) break;
            }
        }

        var imp = await _bridge.SendCommandAsync(dstPort, new JsonObject { ["cmd"] = "import_sms", ["items"] = items.DeepClone() }, 180000, ct);
        if (imp?["ok"]?.GetValue<bool>() == true)
        {
            int cnt = imp["imported"]?.GetValue<int>() ?? items.Count;
            return new MigrationItemResult { Category = "Messages", ItemKey = "sms", ItemName = "SMS Messages", Outcome = MigrationItemOutcome.Succeeded, Reason = $"Migrated {cnt} SMS messages (restore default SMS app on Target when ready)" };
        }
        return new MigrationItemResult { Category = "Messages", ItemKey = "sms", ItemName = "SMS Messages", Outcome = MigrationItemOutcome.Failed, Reason = imp?["error"]?.GetValue<string>() ?? "SMS import denied" };
    }

    private async Task<MigrationItemResult> MigrateCallsAsync(bool bridgeReady, int srcPort, int dstPort, CancellationToken ct)
    {
        if (!bridgeReady)
            return new MigrationItemResult { Category = "CallLogs", ItemKey = "calls", ItemName = "Call Logs", Outcome = MigrationItemOutcome.Failed, Reason = "H-ADB Helper bridge required for Call Logs" };

        var exp = await _bridge.SendCommandAsync(srcPort, new JsonObject { ["cmd"] = "export_calls" }, 60000, ct);
        if (exp?["ok"]?.GetValue<bool>() != true || exp["items"] is not JsonArray items)
            return new MigrationItemResult { Category = "CallLogs", ItemKey = "calls", ItemName = "Call Logs", Outcome = MigrationItemOutcome.Failed, Reason = exp?["error"]?.GetValue<string>() ?? "Grant READ_CALL_LOG permission in H-ADB Helper on Source" };

        if (items.Count == 0)
            return new MigrationItemResult { Category = "CallLogs", ItemKey = "calls", ItemName = "Call Logs", Outcome = MigrationItemOutcome.Skipped, Reason = "0 call logs on Source" };

        var imp = await _bridge.SendCommandAsync(dstPort, new JsonObject { ["cmd"] = "import_calls", ["items"] = items.DeepClone() }, 120000, ct);
        if (imp?["ok"]?.GetValue<bool>() == true)
        {
            int cnt = imp["imported"]?.GetValue<int>() ?? items.Count;
            return new MigrationItemResult { Category = "CallLogs", ItemKey = "calls", ItemName = "Call Logs", Outcome = MigrationItemOutcome.Succeeded, Reason = $"Migrated {cnt} call log entries" };
        }
        return new MigrationItemResult { Category = "CallLogs", ItemKey = "calls", ItemName = "Call Logs", Outcome = MigrationItemOutcome.Failed, Reason = imp?["error"]?.GetValue<string>() ?? "Call log import failed" };
    }

    private async Task<MigrationItemResult> MigrateRemotePathsGroupAsync(
        string src,
        string dst,
        string category,
        string key,
        string displayName,
        string[] remotePaths,
        CancellationToken ct)
    {
        int copied = 0;
        int skipped = 0;
        foreach (string rp in remotePaths)
        {
            ct.ThrowIfCancellationRequested();
            if (!await _adb.RemotePathExistsAsync(rp, src, ct))
            {
                skipped++;
                continue;
            }

            string tempDir = Path.Combine(Path.GetTempPath(), $"HADB_Media_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            try
            {
                string folderName = Path.GetFileName(rp.TrimEnd('/'));
                string localFolder = Path.Combine(tempDir, folderName);
                Directory.CreateDirectory(localFolder);

                var pull = await _adb.PullPathAsync(rp, localFolder, src, ct);
                if (!pull.Success)
                    return new MigrationItemResult { Category = category, ItemKey = key, ItemName = displayName, Outcome = MigrationItemOutcome.Failed, Reason = $"Pull failed for {rp}: {pull.StdErr}" };

                string remoteParent = rp.StartsWith("/sdcard/Android/media/", StringComparison.Ordinal)
                    ? "/sdcard/Android/media"
                    : Path.GetDirectoryName(rp)?.Replace('\\', '/') ?? "/sdcard";

                await _adb.ExecuteAsync($"shell mkdir -p \"{remoteParent}\"", dst, true, false, 10, ct);
                var push = await _adb.PushPathAsync(localFolder, remoteParent, dst, ct);
                if (!push.Success)
                    return new MigrationItemResult { Category = category, ItemKey = key, ItemName = displayName, Outcome = MigrationItemOutcome.Failed, Reason = $"Push failed for {rp}: {push.StdErr}" };

                copied++;
            }
            finally
            {
                try { Directory.Delete(tempDir, true); } catch { }
            }
        }

        if (copied == 0 && skipped > 0)
            return new MigrationItemResult { Category = category, ItemKey = key, ItemName = displayName, Outcome = MigrationItemOutcome.Skipped, Reason = "Not present on Source" };

        return new MigrationItemResult { Category = category, ItemKey = key, ItemName = displayName, Outcome = MigrationItemOutcome.Succeeded, Reason = $"Transferred {copied} folder(s)" };
    }

    public static string ClassifyInstallFailure(string combinedOutput)
    {
        if (combinedOutput.Contains("INSTALL_FAILED_NO_MATCHING_ABIS", StringComparison.OrdinalIgnoreCase))
            return "Incompatible CPU ABI on Target device";
        if (combinedOutput.Contains("INSTALL_FAILED_INSUFFICIENT_STORAGE", StringComparison.OrdinalIgnoreCase))
            return "Insufficient storage on Target device";
        if (combinedOutput.Contains("INSTALL_FAILED_VERSION_DOWNGRADE", StringComparison.OrdinalIgnoreCase))
            return "Newer version already installed on Target";
        if (combinedOutput.Contains("INSTALL_FAILED_UPDATE_INCOMPATIBLE", StringComparison.OrdinalIgnoreCase))
            return "Signature mismatch with existing app on Target";
        if (combinedOutput.Contains("INSTALL_FAILED_OLDER_SDK", StringComparison.OrdinalIgnoreCase) ||
            combinedOutput.Contains("INSTALL_FAILED_NEWER_SDK", StringComparison.OrdinalIgnoreCase))
            return "Android SDK version incompatible";
        return string.IsNullOrWhiteSpace(combinedOutput) ? "Install failed" : combinedOutput.Trim();
    }
}
