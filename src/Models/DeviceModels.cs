using System;
using System.Collections.Generic;

namespace H_ADB.Models;

/// <summary>
/// Android API level to marketing version / codename catalog up to Android 17 (API 37).
/// </summary>
public static class AndroidVersionCatalog
{
    private static readonly Dictionary<int, (string Version, string Codename)> ApiMap = new()
    {
        [21] = ("5.0", "Lollipop"),
        [22] = ("5.1", "Lollipop"),
        [23] = ("6.0", "Marshmallow"),
        [24] = ("7.0", "Nougat"),
        [25] = ("7.1", "Nougat"),
        [26] = ("8.0", "Oreo"),
        [27] = ("8.1", "Oreo"),
        [28] = ("9", "Pie"),
        [29] = ("10", "Android 10"),
        [30] = ("11", "Android 11"),
        [31] = ("12", "Android 12"),
        [32] = ("12L", "Android 12L"),
        [33] = ("13", "Tiramisu"),
        [34] = ("14", "Upside Down Cake"),
        [35] = ("15", "Vanilla Ice Cream"),
        [36] = ("16", "Baklava"),
        [37] = ("17", "Cinnamon Bun")
    };

    public static string ResolveFriendlyVersion(string? rawRelease, string? rawSdk)
    {
        if (int.TryParse(rawSdk?.Trim(), out int api) && ApiMap.TryGetValue(api, out var info))
        {
            string rel = string.IsNullOrWhiteSpace(rawRelease) ? info.Version : rawRelease.Trim();
            return $"{rel} ({info.Codename})";
        }
        if (!string.IsNullOrWhiteSpace(rawRelease))
            return rawRelease.Trim();
        return "Unknown";
    }

    public static bool SupportsWirelessPairing(string? rawSdk)
        => int.TryParse(rawSdk?.Trim(), out int api) && api >= 30;

    public static bool SupportsDeviceAudioForwarding(string? rawSdk)
        => int.TryParse(rawSdk?.Trim(), out int api) && api >= 30;

    public static bool UsesScopedStorageRestrictions(string? rawSdk)
        => int.TryParse(rawSdk?.Trim(), out int api) && api >= 30;
}

public sealed class ConnectedDeviceEntry
{
    public string Serial { get; set; } = string.Empty;
    public string State { get; set; } = "unknown";
    public string Model { get; set; } = string.Empty;
    public string Product { get; set; } = string.Empty;
    public string DeviceCodeName { get; set; } = string.Empty;
    public string TransportId { get; set; } = string.Empty;

    public bool IsAuthorized => string.Equals(State, "device", StringComparison.OrdinalIgnoreCase);
    public bool IsRecovery => string.Equals(State, "recovery", StringComparison.OrdinalIgnoreCase);
    public bool IsSideload => string.Equals(State, "sideload", StringComparison.OrdinalIgnoreCase);
    public bool IsWireless => Serial.Contains(':', StringComparison.Ordinal);

    public string DisplayName => string.IsNullOrWhiteSpace(Model)
        ? (string.IsNullOrWhiteSpace(DeviceCodeName) ? Serial : $"{DeviceCodeName} [{Serial}]")
        : $"{Model.Replace('_', ' ')} [{Serial}]";

    public override string ToString() => $"{DisplayName} ({State})";
}

public sealed class DeviceInfo
{
    public bool IsConnected { get; set; }
    public string ConnectionState { get; set; } = "disconnected";
    public string Serial { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public string Manufacturer { get; set; } = string.Empty;
    public string AndroidVersion { get; set; } = string.Empty;
    public string SdkLevel { get; set; } = string.Empty;
    public string SecurityPatch { get; set; } = string.Empty;
    public string CpuAbi { get; set; } = string.Empty;
    public int BatteryLevel { get; set; } = -1;
    public double BatteryTempC { get; set; } = -1;
    public bool IsRooted { get; set; }
    public int ScreenWidth { get; set; } = 1080;
    public int ScreenHeight { get; set; } = 2400;
    public int ScreenDensity { get; set; } = 420;
    public long StorageTotalBytes { get; set; }
    public long StorageUsedBytes { get; set; }
    public long RamTotalMb { get; set; }

    public bool IsAuthorized => IsConnected && string.Equals(ConnectionState, "device", StringComparison.OrdinalIgnoreCase);
    public bool IsRecovery => IsConnected && string.Equals(ConnectionState, "recovery", StringComparison.OrdinalIgnoreCase);
    public bool IsSideload => IsConnected && string.Equals(ConnectionState, "sideload", StringComparison.OrdinalIgnoreCase);

    public double AspectRatio => ScreenHeight > 0 && ScreenWidth > 0 ? (double)ScreenWidth / ScreenHeight : 0.45;

    public string DisplayModel
    {
        get
        {
            if (!IsConnected) return "No Device";
            string m = string.IsNullOrWhiteSpace(Model) ? Serial : Model;
            if (!string.IsNullOrWhiteSpace(Manufacturer) && !m.StartsWith(Manufacturer, StringComparison.OrdinalIgnoreCase))
                return $"{Manufacturer} {m}";
            return m;
        }
    }

    public string FriendlyAndroidVersion => AndroidVersionCatalog.ResolveFriendlyVersion(AndroidVersion, SdkLevel);

    public static DeviceInfo Disconnected() => new()
    {
        IsConnected = false,
        ConnectionState = "disconnected"
    };
}
