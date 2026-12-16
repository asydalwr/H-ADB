using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using H_ADB.Models;
using SkiaSharp;

namespace H_ADB.Services;

public sealed record AppMetadataResult(ImageSource? Icon, string? RealLabel);

/// <summary>
/// High-speed async app icon and real label extractor with memory + disk caching keyed by (packageName + versionCode),
/// bounded worker pool concurrency, adaptive icon compositing, and frozen WPF BitmapSources.
/// </summary>
public sealed class AppIconService
{
    private readonly AdbService _adb;
    private readonly string _cacheDir;
    private readonly ConcurrentDictionary<string, ImageSource> _memIcons = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _memLabels = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, bool> _deviceHasUnzip = new(StringComparer.Ordinal);

    private static readonly SKColor[] Palette =
    {
        SKColor.Parse("#2563EB"),
        SKColor.Parse("#0D9488"),
        SKColor.Parse("#7C3AED"),
        SKColor.Parse("#D97706"),
        SKColor.Parse("#DB2777"),
        SKColor.Parse("#059669"),
        SKColor.Parse("#4F46E5"),
        SKColor.Parse("#0284C7")
    };

    public AppIconService(AdbService adb)
    {
        _adb = adb;
        _cacheDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "H-ADB",
            "IconCache_v3");
        Directory.CreateDirectory(_cacheDir);
    }

    public string GetIconCachePath(string cacheKey)
    {
        string safe = Regex.Replace(cacheKey, @"[^a-zA-Z0-9._-]", "_");
        return Path.Combine(_cacheDir, $"{safe}.png");
    }

    public string GetLabelCachePath(string cacheKey)
    {
        string safe = Regex.Replace(cacheKey, @"[^a-zA-Z0-9._-]", "_");
        return Path.Combine(_cacheDir, $"{safe}.label");
    }

    public bool HasRealCachedIcon(string cacheKey)
        => _memIcons.ContainsKey(cacheKey) || File.Exists(GetIconCachePath(cacheKey));

    public string? GetCachedLabel(string cacheKey)
    {
        if (_memLabels.TryGetValue(cacheKey, out var lbl)) return lbl;
        string path = GetLabelCachePath(cacheKey);
        if (File.Exists(path))
        {
            string val = File.ReadAllText(path).Trim();
            if (!string.IsNullOrEmpty(val))
            {
                _memLabels[cacheKey] = val;
                return val;
            }
        }
        return null;
    }

    public ImageSource GetImmediateIcon(AppPackageInfo pkg)
    {
        if (_memIcons.TryGetValue(pkg.CacheKey, out var cached))
            return cached;

        string diskPath = GetIconCachePath(pkg.CacheKey);
        if (File.Exists(diskPath))
        {
            try
            {
                var bytes = File.ReadAllBytes(diskPath);
                var img = CreateFrozenBitmapFromPngBytes(bytes);
                if (img != null)
                {
                    _memIcons[pkg.CacheKey] = img;
                    return img;
                }
            }
            catch { }
        }

        return CreateFallbackIcon(pkg);
    }

    /// <summary>
    /// Extracts icons and real app labels across a parallel worker pool without freezing the UI.
    /// </summary>
    public async Task ExtractBatchAsync(
        IReadOnlyList<AppPackageInfo> packages,
        string serial,
        int maxConcurrency,
        Action<AppPackageInfo, AppMetadataResult> onResolved,
        IProgress<(int Done, int Total)>? progress,
        CancellationToken ct)
    {
        int total = packages.Count;
        int done = 0;

        using var sem = new SemaphoreSlim(Math.Clamp(maxConcurrency, 2, 10));
        var tasks = packages.Select(async pkg =>
        {
            await sem.WaitAsync(ct);
            try
            {
                ct.ThrowIfCancellationRequested();
                var meta = await ExtractRealMetadataAsync(pkg, serial, ct);
                if (meta.Icon != null || !string.IsNullOrWhiteSpace(meta.RealLabel))
                    onResolved(pkg, meta);
            }
            catch (OperationCanceledException) { }
            catch { }
            finally
            {
                int current = Interlocked.Increment(ref done);
                progress?.Report((current, total));
                sem.Release();
            }
        });

        await Task.WhenAll(tasks);
    }

    public async Task<AppMetadataResult> ExtractRealMetadataAsync(AppPackageInfo pkg, string serial, CancellationToken ct)
    {
        string? cachedLabel = GetCachedLabel(pkg.CacheKey);
        if (HasRealCachedIcon(pkg.CacheKey) && !string.IsNullOrWhiteSpace(cachedLabel))
            return new AppMetadataResult(GetImmediateIcon(pkg), cachedLabel);

        if (string.IsNullOrWhiteSpace(pkg.InstallPath))
            return new AppMetadataResult(null, cachedLabel);

        bool hasUnzip = await CheckDeviceHasUnzipAsync(serial, ct);
        if (hasUnzip)
        {
            var fast = await ExtractViaOnDeviceUnzipAsync(pkg, serial, ct);
            if (fast.Icon != null || !string.IsNullOrWhiteSpace(fast.RealLabel))
                return fast;
        }

        return await ExtractViaLocalTempPullAsync(pkg, serial, ct);
    }

    private async Task<bool> CheckDeviceHasUnzipAsync(string serial, CancellationToken ct)
    {
        if (_deviceHasUnzip.TryGetValue(serial, out bool cached)) return cached;
        var res = await _adb.ExecuteAsync("shell which unzip", serial, true, false, 5, ct);
        bool ok = res.Success && res.StdOut.Contains("unzip", StringComparison.OrdinalIgnoreCase);
        _deviceHasUnzip[serial] = ok;
        return ok;
    }

    private async Task<AppMetadataResult> ExtractViaOnDeviceUnzipAsync(AppPackageInfo pkg, string serial, CancellationToken ct)
    {
        // Pull AndroidManifest.xml and resources.arsc in parallel via exec-out unzip -p
        var manifestTask = ReadRemoteZipEntryAsync(pkg.InstallPath, "AndroidManifest.xml", serial, ct);
        var arscTask = ReadRemoteZipEntryAsync(pkg.InstallPath, "resources.arsc", serial, ct);
        await Task.WhenAll(manifestTask, arscTask);

        byte[]? manifestBytes = await manifestTask;
        byte[]? arscBytes = await arscTask;
        if (manifestBytes == null || arscBytes == null)
            return new AppMetadataResult(null, null);

        var mInfo = ApkMetadataParser.ParseManifest(manifestBytes);
        var resIds = new List<uint>();
        if (mInfo.LabelResId.HasValue) resIds.Add(mInfo.LabelResId.Value);
        if (mInfo.IconResId.HasValue) resIds.Add(mInfo.IconResId.Value);
        if (mInfo.RoundIconResId.HasValue) resIds.Add(mInfo.RoundIconResId.Value);

        var resolved = ApkMetadataParser.ResolveResources(arscBytes, resIds);

        string? realLabel = mInfo.LabelRaw;
        if (string.IsNullOrWhiteSpace(realLabel) && mInfo.LabelResId.HasValue && resolved.TryGetValue(mInfo.LabelResId.Value, out var lblCandidates))
            realLabel = ApkMetadataParser.SelectBestLabel(lblCandidates);

        SaveLabelCache(pkg.CacheKey, realLabel);

        string? iconEntry = null;
        if (mInfo.RoundIconResId.HasValue && resolved.TryGetValue(mInfo.RoundIconResId.Value, out var roundCands))
            iconEntry = ApkMetadataParser.SelectBestIconPath(roundCands);
        if (iconEntry == null && mInfo.IconResId.HasValue && resolved.TryGetValue(mInfo.IconResId.Value, out var iconCands))
            iconEntry = ApkMetadataParser.SelectBestIconPath(iconCands);

        ImageSource? iconImg = null;
        if (!string.IsNullOrEmpty(iconEntry))
        {
            if (iconEntry.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            {
                byte[]? xmlBytes = await ReadRemoteZipEntryAsync(pkg.InstallPath, iconEntry, serial, ct);
                if (xmlBytes != null)
                {
                    var adapt = ApkMetadataParser.ParseAdaptiveIconXml(xmlBytes);
                    iconImg = await ResolveAndCompositeAdaptiveRemoteAsync(pkg, arscBytes, adapt, serial, ct);
                }
            }
            else
            {
                byte[]? imgBytes = await ReadRemoteZipEntryAsync(pkg.InstallPath, iconEntry, serial, ct);
                if (imgBytes == null)
                    imgBytes = await TryReadFromSplitApksAsync(pkg.InstallPath, iconEntry, serial, ct);
                if (imgBytes != null)
                    iconImg = DecodeAndCacheIcon(pkg.CacheKey, imgBytes, null);
            }
        }

        if (iconImg == null)
        {
            string? heuristic = await FindHeuristicIconEntryAsync(pkg.InstallPath, serial, ct);
            if (!string.IsNullOrEmpty(heuristic))
            {
                byte[]? imgBytes = await ReadRemoteZipEntryAsync(pkg.InstallPath, heuristic, serial, ct);
                if (imgBytes != null)
                    iconImg = DecodeAndCacheIcon(pkg.CacheKey, imgBytes, null);
            }
        }

        return new AppMetadataResult(iconImg, realLabel);
    }

    private async Task<ImageSource?> ResolveAndCompositeAdaptiveRemoteAsync(
        AppPackageInfo pkg,
        byte[] arscBytes,
        AdaptiveIconRefs adapt,
        string serial,
        CancellationToken ct)
    {
        var ids = new List<uint>();
        if (adapt.ForegroundResId.HasValue) ids.Add(adapt.ForegroundResId.Value);
        if (adapt.BackgroundResId.HasValue) ids.Add(adapt.BackgroundResId.Value);
        var map = ApkMetadataParser.ResolveResources(arscBytes, ids);

        string? fgPath = adapt.ForegroundResId.HasValue && map.TryGetValue(adapt.ForegroundResId.Value, out var fgCands)
            ? ApkMetadataParser.SelectBestIconPath(fgCands) : null;
        string? bgPath = adapt.BackgroundResId.HasValue && map.TryGetValue(adapt.BackgroundResId.Value, out var bgCands)
            ? ApkMetadataParser.SelectBestIconPath(bgCands) : null;

        SKColor? bgCol = null;
        if (adapt.BackgroundColor.HasValue)
            bgCol = new SKColor(adapt.BackgroundColor.Value);
        else if (adapt.BackgroundResId.HasValue && ApkMetadataParser.TryResolveColor(arscBytes, adapt.BackgroundResId.Value, out uint colVal))
            bgCol = new SKColor(colVal);

        if (!string.IsNullOrEmpty(fgPath) && !fgPath.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
        {
            byte[]? fgBytes = await ReadRemoteZipEntryAsync(pkg.InstallPath, fgPath, serial, ct)
                              ?? await TryReadFromSplitApksAsync(pkg.InstallPath, fgPath, serial, ct);
            if (fgBytes != null)
                return DecodeAndCacheIcon(pkg.CacheKey, fgBytes, bgCol);
        }
        if (!string.IsNullOrEmpty(bgPath) && !bgPath.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
        {
            byte[]? bgBytes = await ReadRemoteZipEntryAsync(pkg.InstallPath, bgPath, serial, ct);
            if (bgBytes != null)
                return DecodeAndCacheIcon(pkg.CacheKey, bgBytes, null);
        }
        return null;
    }

    private async Task<AppMetadataResult> ExtractViaLocalTempPullAsync(AppPackageInfo pkg, string serial, CancellationToken ct)
    {
        string tempApk = Path.Combine(Path.GetTempPath(), $"HADB_Meta_{Guid.NewGuid():N}.apk");
        try
        {
            var pull = await _adb.PullPathAsync(pkg.InstallPath, tempApk, serial, ct);
            if (!pull.Success || !File.Exists(tempApk))
                return new AppMetadataResult(null, null);

            using var zip = ZipFile.OpenRead(tempApk);
            byte[]? manifestBytes = ReadLocalZipEntry(zip, "AndroidManifest.xml");
            byte[]? arscBytes = ReadLocalZipEntry(zip, "resources.arsc");
            if (manifestBytes == null || arscBytes == null)
                return new AppMetadataResult(null, null);

            var mInfo = ApkMetadataParser.ParseManifest(manifestBytes);
            var ids = new List<uint>();
            if (mInfo.LabelResId.HasValue) ids.Add(mInfo.LabelResId.Value);
            if (mInfo.IconResId.HasValue) ids.Add(mInfo.IconResId.Value);
            if (mInfo.RoundIconResId.HasValue) ids.Add(mInfo.RoundIconResId.Value);

            var resolved = ApkMetadataParser.ResolveResources(arscBytes, ids);
            string? realLabel = mInfo.LabelRaw;
            if (string.IsNullOrWhiteSpace(realLabel) && mInfo.LabelResId.HasValue && resolved.TryGetValue(mInfo.LabelResId.Value, out var lCands))
                realLabel = ApkMetadataParser.SelectBestLabel(lCands);

            SaveLabelCache(pkg.CacheKey, realLabel);

            string? iconEntry = null;
            if (mInfo.RoundIconResId.HasValue && resolved.TryGetValue(mInfo.RoundIconResId.Value, out var rCands))
                iconEntry = ApkMetadataParser.SelectBestIconPath(rCands);
            if (iconEntry == null && mInfo.IconResId.HasValue && resolved.TryGetValue(mInfo.IconResId.Value, out var iCands))
                iconEntry = ApkMetadataParser.SelectBestIconPath(iCands);

            ImageSource? img = null;
            if (!string.IsNullOrEmpty(iconEntry))
            {
                if (iconEntry.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                {
                    byte[]? xml = ReadLocalZipEntry(zip, iconEntry);
                    if (xml != null)
                    {
                        var adapt = ApkMetadataParser.ParseAdaptiveIconXml(xml);
                        var adaptIds = new List<uint>();
                        if (adapt.ForegroundResId.HasValue) adaptIds.Add(adapt.ForegroundResId.Value);
                        var amap = ApkMetadataParser.ResolveResources(arscBytes, adaptIds);
                        string? fg = adapt.ForegroundResId.HasValue && amap.TryGetValue(adapt.ForegroundResId.Value, out var fgc)
                            ? ApkMetadataParser.SelectBestIconPath(fgc) : null;
                        SKColor? bgCol = null;
                        if (adapt.BackgroundColor.HasValue) bgCol = new SKColor(adapt.BackgroundColor.Value);
                        else if (adapt.BackgroundResId.HasValue && ApkMetadataParser.TryResolveColor(arscBytes, adapt.BackgroundResId.Value, out uint col))
                            bgCol = new SKColor(col);

                        if (!string.IsNullOrEmpty(fg))
                        {
                            byte[]? fgBytes = ReadLocalZipEntry(zip, fg);
                            if (fgBytes != null) img = DecodeAndCacheIcon(pkg.CacheKey, fgBytes, bgCol);
                        }
                    }
                }
                else
                {
                    byte[]? iconBytes = ReadLocalZipEntry(zip, iconEntry);
                    if (iconBytes != null) img = DecodeAndCacheIcon(pkg.CacheKey, iconBytes, null);
                }
            }

            if (img == null)
            {
                string? heur = PickHeuristicEntry(zip.Entries.Select(e => e.FullName).ToList());
                if (!string.IsNullOrEmpty(heur))
                {
                    byte[]? hb = ReadLocalZipEntry(zip, heur);
                    if (hb != null) img = DecodeAndCacheIcon(pkg.CacheKey, hb, null);
                }
            }

            return new AppMetadataResult(img, realLabel);
        }
        finally
        {
            try { if (File.Exists(tempApk)) File.Delete(tempApk); } catch { }
        }
    }

    private async Task<byte[]?> ReadRemoteZipEntryAsync(string apkPath, string entryPath, string serial, CancellationToken ct)
    {
        string escApk = apkPath.Replace("'", "'\\''");
        string escEntry = entryPath.Replace("'", "'\\''");
        return await _adb.ExecuteBinaryAsync($"exec-out \"unzip -p '{escApk}' '{escEntry}' 2>/dev/null\"", serial, 12, ct);
    }

    private async Task<byte[]?> TryReadFromSplitApksAsync(string baseApkPath, string entryPath, string serial, CancellationToken ct)
    {
        string? dir = Path.GetDirectoryName(baseApkPath)?.Replace('\\', '/');
        if (string.IsNullOrEmpty(dir)) return null;
        var ls = await _adb.ExecuteAsync($"shell ls \"{dir}/split_config.*.apk\" 2>/dev/null", serial, true, false, 6, ct);
        if (!ls.Success) return null;

        foreach (string line in ls.StdOut.Replace("\r\n", "\n").Split('\n'))
        {
            string split = line.Trim();
            if (!split.EndsWith(".apk", StringComparison.OrdinalIgnoreCase)) continue;
            if (split.Contains("dpi", StringComparison.OrdinalIgnoreCase))
            {
                var bytes = await ReadRemoteZipEntryAsync(split, entryPath, serial, ct);
                if (bytes != null && bytes.Length > 32) return bytes;
            }
        }
        return null;
    }

    private async Task<string?> FindHeuristicIconEntryAsync(string apkPath, string serial, CancellationToken ct)
    {
        string esc = apkPath.Replace("'", "'\\''");
        var res = await _adb.ExecuteAsync($"shell \"unzip -l '{esc}' 2>/dev/null\"", serial, true, false, 10, ct);
        if (!res.Success) return null;

        var entries = new List<string>();
        var rx = new Regex(@"(res/[^\s]+\.(?:png|webp))$", RegexOptions.IgnoreCase);
        foreach (string line in res.StdOut.Replace("\r\n", "\n").Split('\n'))
        {
            var m = rx.Match(line.Trim());
            if (m.Success) entries.Add(m.Groups[1].Value);
        }
        return PickHeuristicEntry(entries);
    }

    private static string? PickHeuristicEntry(List<string> entries)
    {
        string? best = null;
        int bestScore = int.MinValue;
        foreach (string e in entries)
        {
            if (e.Contains("_bg", StringComparison.OrdinalIgnoreCase) ||
                e.Contains("monochrome", StringComparison.OrdinalIgnoreCase) ||
                e.Contains("notif", StringComparison.OrdinalIgnoreCase) ||
                e.Contains("stat_", StringComparison.OrdinalIgnoreCase) ||
                e.EndsWith(".9.png", StringComparison.OrdinalIgnoreCase))
                continue;

            int score = 0;
            if (e.Contains("ic_launcher_round", StringComparison.OrdinalIgnoreCase)) score += 600;
            else if (e.Contains("ic_launcher", StringComparison.OrdinalIgnoreCase)) score += 500;
            else if (e.Contains("app_icon", StringComparison.OrdinalIgnoreCase) || e.Contains("appicon", StringComparison.OrdinalIgnoreCase)) score += 450;
            else continue;

            if (e.Contains("mipmap", StringComparison.OrdinalIgnoreCase)) score += 150;
            if (e.Contains("xxhdpi", StringComparison.OrdinalIgnoreCase)) score += 120;
            else if (e.Contains("xhdpi", StringComparison.OrdinalIgnoreCase)) score += 100;
            else if (e.Contains("hdpi", StringComparison.OrdinalIgnoreCase)) score += 80;

            if (score > bestScore)
            {
                bestScore = score;
                best = e;
            }
        }
        return best;
    }

    private ImageSource? DecodeAndCacheIcon(string cacheKey, byte[] rawBytes, SKColor? backgroundColor)
    {
        if (rawBytes.Length < 16) return null;
        try
        {
            using var decoded = SKBitmap.Decode(rawBytes);
            if (decoded == null || decoded.Width <= 0 || decoded.Height <= 0) return null;

            const int size = 48;
            using var surface = SKSurface.Create(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul));
            var canvas = surface.Canvas;
            canvas.Clear(SKColors.Transparent);

            using var clipPath = new SKPath();
            clipPath.AddRoundRect(new SKRoundRect(new SKRect(0, 0, size, size), 10, 10));
            canvas.ClipPath(clipPath, antialias: true);

            if (backgroundColor.HasValue)
                canvas.Clear(backgroundColor.Value);

            using var paint = new SKPaint { IsAntialias = true };
            var dest = backgroundColor.HasValue ? new SKRect(-4, -4, size + 4, size + 4) : new SKRect(0, 0, size, size);
            canvas.DrawBitmap(decoded, dest, paint);

            using var img = surface.Snapshot();
            using var pngData = img.Encode(SKEncodedImageFormat.Png, 95);
            byte[] pngBytes = pngData.ToArray();

            File.WriteAllBytes(GetIconCachePath(cacheKey), pngBytes);
            var wpfImg = CreateFrozenBitmapFromPngBytes(pngBytes);
            if (wpfImg != null) _memIcons[cacheKey] = wpfImg;
            return wpfImg;
        }
        catch
        {
            return null;
        }
    }

    private static BitmapSource? CreateFrozenBitmapFromPngBytes(byte[] pngBytes)
    {
        using var ms = new MemoryStream(pngBytes);
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.StreamSource = ms;
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    private void SaveLabelCache(string cacheKey, string? label)
    {
        if (string.IsNullOrWhiteSpace(label)) return;
        string trimmed = label.Trim();
        _memLabels[cacheKey] = trimmed;
        try { File.WriteAllText(GetLabelCachePath(cacheKey), trimmed); } catch { }
    }

    private static byte[]? ReadLocalZipEntry(ZipArchive zip, string entryPath)
    {
        var entry = zip.GetEntry(entryPath);
        if (entry == null) return null;
        using var s = entry.Open();
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    public ImageSource CreateFallbackIcon(AppPackageInfo pkg)
    {
        string key = $"_fallback_{pkg.PackageType}_{(string.IsNullOrEmpty(pkg.AppName) ? "?" : pkg.AppName[..1].ToUpperInvariant())}_{Math.Abs(pkg.PackageName.GetHashCode()) % Palette.Length}";
        if (_memIcons.TryGetValue(key, out var cached)) return cached;

        const int size = 36;
        using var surface = SKSurface.Create(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);

        SKColor bg = pkg.PackageType == AppPackageType.User
            ? Palette[Math.Abs(pkg.PackageName.GetHashCode()) % Palette.Length]
            : SKColor.Parse("#334155");

        using var bgPaint = new SKPaint { Color = bg, IsAntialias = true };
        canvas.DrawRoundRect(new SKRoundRect(new SKRect(1, 1, size - 1, size - 1), 8, 8), bgPaint);

        string ch = string.IsNullOrWhiteSpace(pkg.AppName) ? "?" : pkg.AppName.Trim()[0].ToString().ToUpperInvariant();
        using var typeface = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold);
        using var font = new SKFont(typeface, 17);
        using var txtPaint = new SKPaint
        {
            Color = SKColors.White,
            IsAntialias = true
        };
        var fm = font.Metrics;
        float y = size / 2f - (fm.Ascent + fm.Descent) / 2f;
        canvas.DrawText(ch, size / 2f, y, SKTextAlign.Center, font, txtPaint);

        using var snap = surface.Snapshot();
        using var data = snap.Encode(SKEncodedImageFormat.Png, 90);
        var bmp = CreateFrozenBitmapFromPngBytes(data.ToArray())!;
        _memIcons[key] = bmp;
        return bmp;
    }

    public void ClearCache()
    {
        _memIcons.Clear();
        _memLabels.Clear();
        try
        {
            if (Directory.Exists(_cacheDir))
            {
                foreach (var f in Directory.GetFiles(_cacheDir))
                {
                    try { File.Delete(f); } catch { }
                }
            }
        }
        catch { }
    }
}
