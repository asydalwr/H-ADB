using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace H_ADB.Models;

public enum MigrationItemOutcome
{
    Succeeded,
    Skipped,
    Failed
}

public sealed class MigrationMediaCategory : INotifyPropertyChanged
{
    private bool _isSelected = true;
    private long _estimatedBytes;
    private string _sizeDisplay = "—";

    public string Id { get; init; } = string.Empty;
    public string TitleKey { get; init; } = string.Empty;
    public string[] RemotePaths { get; init; } = Array.Empty<string>();

    public bool IsSelected
    {
        get => _isSelected;
        set { if (_isSelected != value) { _isSelected = value; OnPropertyChanged(); } }
    }

    public long EstimatedBytes
    {
        get => _estimatedBytes;
        set
        {
            if (_estimatedBytes != value)
            {
                _estimatedBytes = value;
                SizeDisplay = value > 0 ? AppPackageInfo.FormatBytes(value) : "0 B";
                OnPropertyChanged();
            }
        }
    }

    public string SizeDisplay
    {
        get => _sizeDisplay;
        set { if (_sizeDisplay != value) { _sizeDisplay = value; OnPropertyChanged(); } }
    }

    public string Title => H_ADB.Resources.LocalizationService.Instance[TitleKey];

    public void RefreshTitle() => OnPropertyChanged(nameof(Title));

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class RemoteFolderEntry : INotifyPropertyChanged
{
    private bool _isSelected;
    public string Name { get; set; } = string.Empty;
    public string FullPath { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public string SizeDisplay => SizeBytes > 0 ? AppPackageInfo.FormatBytes(SizeBytes) : "—";

    public bool IsSelected
    {
        get => _isSelected;
        set { if (_isSelected != value) { _isSelected = value; OnPropertyChanged(); } }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class AccountChecklistItem : INotifyPropertyChanged
{
    private bool _isSignedIn;
    public string AccountName { get; set; } = string.Empty;
    public string AccountType { get; set; } = string.Empty;
    public string DisplayType => AccountType switch
    {
        "com.google" => "Google Account",
        "com.whatsapp" => "WhatsApp",
        "org.telegram.messenger" => "Telegram",
        "com.facebook.auth.login" => "Facebook",
        "com.instagram.android" => "Instagram",
        "com.osp.app.signin" => "Samsung Account",
        "com.xiaomi" => "Xiaomi / Mi Account",
        _ => AccountType
    };

    public bool IsSignedIn
    {
        get => _isSignedIn;
        set { if (_isSignedIn != value) { _isSignedIn = value; OnPropertyChanged(); } }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class MigrationItemResult
{
    public string Category { get; init; } = string.Empty;
    public string ItemKey { get; init; } = string.Empty;
    public string ItemName { get; init; } = string.Empty;
    public MigrationItemOutcome Outcome { get; init; }
    public string Reason { get; init; } = string.Empty;
    public string OutcomeText => Outcome.ToString().ToUpperInvariant();
}

public sealed class MigrationProgressSnapshot
{
    public double OverallPercent { get; init; }
    public double AppsPercent { get; init; }
    public double MessagesPercent { get; init; }
    public double MediaPercent { get; init; }
    public string CurrentStage { get; init; } = string.Empty;
    public string CurrentItem { get; init; } = string.Empty;
    public double SpeedMbps { get; init; }
    public string EtaDisplay { get; init; } = "—";
    public long TransferredBytes { get; init; }
    public long TotalBytes { get; init; }
}

public sealed class MigrationPlan
{
    public string SourceSerial { get; init; } = string.Empty;
    public string TargetSerial { get; init; } = string.Empty;
    public List<AppPackageInfo> SelectedApps { get; init; } = new();
    public bool MigrateContacts { get; init; }
    public bool MigrateSms { get; init; }
    public bool MigrateCallLogs { get; init; }
    public bool UseCompanionHelper { get; init; }
    public List<MigrationMediaCategory> MediaCategories { get; init; } = new();
    public List<RemoteFolderEntry> CustomFolders { get; init; } = new();
    public bool MigrateSafeSettings { get; init; }
    public long EstimatedTotalBytes { get; init; }
}
