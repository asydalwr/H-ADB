using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace H_ADB.Models;

public enum AppPackageType
{
    User,
    System,
    SystemUpdate
}

public enum PackageFilter
{
    All,
    User,
    System,
    Disabled
}

public sealed class AppPackageInfo : INotifyPropertyChanged
{
    private bool _isSelected;
    private string _appName = string.Empty;
    private ImageSource? _icon;

    public bool IsSelected
    {
        get => _isSelected;
        set { if (_isSelected != value) { _isSelected = value; OnPropertyChanged(); } }
    }

    public string AppName
    {
        get => _appName;
        set { if (_appName != value) { _appName = value; OnPropertyChanged(); } }
    }

    public ImageSource? Icon
    {
        get => _icon;
        set { if (!ReferenceEquals(_icon, value)) { _icon = value; OnPropertyChanged(); } }
    }

    public string PackageName { get; set; } = string.Empty;
    public string Version { get; set; } = "—";
    public long VersionCode { get; set; }
    public long SizeBytes { get; set; }
    public AppPackageType PackageType { get; set; } = AppPackageType.User;
    public bool IsDisabled { get; set; }
    public string InstallPath { get; set; } = string.Empty;

    public string CacheKey => VersionCode > 0 ? $"{PackageName}_v{VersionCode}" : PackageName;

    public string FormattedSize => FormatBytes(SizeBytes);

    public string TypeKey => PackageType switch
    {
        AppPackageType.User => "Type_User",
        AppPackageType.SystemUpdate => "Type_SystemUpdate",
        _ => "Type_System"
    };

    public string StatusKey => IsDisabled ? "Status_Disabled" : "Status_Active";

    public string TypeDisplay => H_ADB.Resources.LocalizationService.Instance[TypeKey];
    public string StatusDisplay => H_ADB.Resources.LocalizationService.Instance[StatusKey];

    public void RefreshLocalizedProperties()
    {
        OnPropertyChanged(nameof(TypeDisplay));
        OnPropertyChanged(nameof(StatusDisplay));
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes <= 0) return "—";
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:0.0} KB";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024.0):0.0} MB";
        return $"{bytes / (1024.0 * 1024.0 * 1024.0):0.00} GB";
    }

    public static string DeriveFriendlyName(string packageName)
    {
        if (string.IsNullOrWhiteSpace(packageName)) return "Unknown";
        var known = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["com.whatsapp"] = "WhatsApp",
            ["com.whatsapp.w4b"] = "WhatsApp Business",
            ["com.facebook.katana"] = "Facebook",
            ["com.facebook.orca"] = "Messenger",
            ["com.instagram.android"] = "Instagram",
            ["com.google.android.youtube"] = "YouTube",
            ["com.android.chrome"] = "Google Chrome",
            ["com.google.android.gm"] = "Gmail",
            ["com.google.android.apps.maps"] = "Google Maps",
            ["com.google.android.apps.photos"] = "Google Photos",
            ["com.google.android.apps.docs"] = "Google Drive",
            ["com.android.vending"] = "Google Play Store",
            ["com.google.android.gms"] = "Google Play Services",
            ["com.google.android.gsf"] = "Google Services Framework",
            ["com.android.settings"] = "Settings",
            ["com.android.systemui"] = "System UI",
            ["com.android.phone"] = "Phone Services",
            ["com.android.contacts"] = "Contacts",
            ["com.android.mms"] = "Messages",
            ["com.google.android.apps.messaging"] = "Google Messages",
            ["com.google.android.dialer"] = "Phone by Google",
            ["com.zhiliaoapp.musically"] = "TikTok",
            ["com.ss.android.ugc.trill"] = "TikTok",
            ["org.telegram.messenger"] = "Telegram",
            ["com.snapchat.android"] = "Snapchat",
            ["com.twitter.android"] = "X (Twitter)",
            ["com.spotify.music"] = "Spotify",
            ["com.netflix.mediaclient"] = "Netflix",
            ["com.sec.android.app.launcher"] = "One UI Home",
            ["com.sec.android.gallery3d"] = "Samsung Gallery",
            ["com.sec.android.app.camera"] = "Samsung Camera",
            ["com.miui.home"] = "MIUI System Launcher"
        };
        if (known.TryGetValue(packageName, out var friendly))
            return friendly;

        var parts = packageName.Split('.', StringSplitOptions.RemoveEmptyEntries);
        for (int i = parts.Length - 1; i >= 0; i--)
        {
            string p = parts[i];
            if (p is "android" or "app" or "mobile" or "client") continue;
            return char.ToUpperInvariant(p[0]) + p[1..];
        }
        return packageName;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
