using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace H_ADB.Models;

public sealed class ContactInfo : INotifyPropertyChanged
{
    private bool _isSelected = true;

    public bool IsSelected
    {
        get => _isSelected;
        set { if (_isSelected != value) { _isSelected = value; OnPropertyChanged(); } }
    }

    public string DisplayName { get; set; } = string.Empty;
    public List<string> PhoneNumbers { get; set; } = new();
    public List<string> Emails { get; set; } = new();
    public string Organization { get; set; } = string.Empty;

    public string PhonesDisplay => PhoneNumbers.Count == 0 ? "—" : string.Join(", ", PhoneNumbers);
    public string EmailsDisplay => Emails.Count == 0 ? "—" : string.Join(", ", Emails);
    public string Initial => string.IsNullOrWhiteSpace(DisplayName) ? "?" : DisplayName.Trim()[0].ToString().ToUpperInvariant();

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public enum ThreatRiskLevel
{
    Low = 0,
    Medium = 1,
    High = 2,
    Critical = 3
}

public sealed class AdwareThreatInfo : INotifyPropertyChanged
{
    private bool _isSelected;

    public bool IsSelected
    {
        get => _isSelected;
        set { if (_isSelected != value) { _isSelected = value; OnPropertyChanged(); } }
    }

    public ThreatRiskLevel RiskLevel { get; set; }
    public string PackageName { get; set; } = string.Empty;
    public List<string> Indicators { get; set; } = new();
    public bool HasHiddenLauncher { get; set; }
    public bool HasOverlayPermission { get; set; }
    public bool HasInstallPackagesPermission { get; set; }
    public bool IsDeviceAdmin { get; set; }
    public string DeviceAdminComponent { get; set; } = string.Empty;
    public string InstallPath { get; set; } = string.Empty;
    public int RiskScore { get; set; }

    public string RiskLevelDisplay => RiskLevel switch
    {
        ThreatRiskLevel.Critical => "CRITICAL",
        ThreatRiskLevel.High => "HIGH",
        ThreatRiskLevel.Medium => "MEDIUM",
        _ => "LOW"
    };

    public string IndicatorsDisplay => Indicators.Count == 0 ? "Suspicious behavior" : string.Join(" | ", Indicators);
    public string DeviceAdminDisplay => IsDeviceAdmin ? $"Active Admin ({DeviceAdminComponent})" : "No";

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class SideloadPackageItem : INotifyPropertyChanged
{
    private bool _isSelected = true;
    private string _status = "Pending";

    public bool IsSelected
    {
        get => _isSelected;
        set { if (_isSelected != value) { _isSelected = value; OnPropertyChanged(); } }
    }

    public string FileName { get; set; } = string.Empty;
    public string FilePath { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public string PackageKind { get; set; } = "ZIP Package";
    public bool IsVerified { get; set; }

    public string Status
    {
        get => _status;
        set { if (_status != value) { _status = value; OnPropertyChanged(); } }
    }

    public string FormattedSize => AppPackageInfo.FormatBytes(SizeBytes);

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class ScreenMirrorOptions
{
    public int MaxSize { get; set; } = 1280;
    public int BitrateMbps { get; set; } = 8;
    public int MaxFps { get; set; } = 60;
    public bool ForwardAudio { get; set; } = true;
    public bool StayAwake { get; set; } = true;
    public bool TurnScreenOff { get; set; }
    public bool ReadOnly { get; set; }
    public bool AlwaysOnTop { get; set; }
    public string? RecordFilePath { get; set; }
    public bool StartEmbedded { get; set; } = true;
}
