using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows;

namespace H_ADB.Resources;

public sealed class LocalizationService : INotifyPropertyChanged
{
    public static LocalizationService Instance { get; } = new();

    private string _currentLanguage = "en";

    public string CurrentLanguage => _currentLanguage;
    public bool IsRtl => string.Equals(_currentLanguage, "ar", StringComparison.OrdinalIgnoreCase);
    public FlowDirection FlowDirection => IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
    public double DirectionalScaleX => IsRtl ? -1.0 : 1.0;
    public string ToggleButtonText => IsRtl ? "EN" : "عربي";
    public string FontFamilyName => IsRtl ? "Segoe UI, Tahoma" : "Segoe UI";

    public string this[string key]
    {
        get
        {
            var dict = IsRtl ? Arabic : English;
            if (dict.TryGetValue(key, out var val)) return val;
            if (English.TryGetValue(key, out var fallback)) return fallback;
            return key;
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler? LanguageChanged;

    public void SetLanguage(string langCode)
    {
        string normalized = string.Equals(langCode, "ar", StringComparison.OrdinalIgnoreCase) ? "ar" : "en";
        if (_currentLanguage == normalized) return;
        _currentLanguage = normalized;

        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentLanguage)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsRtl)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FlowDirection)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DirectionalScaleX)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ToggleButtonText)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FontFamilyName)));
        LanguageChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ToggleLanguage() => SetLanguage(IsRtl ? "en" : "ar");

    public static IReadOnlyDictionary<string, string> EnglishStrings => English;
    public static IReadOnlyDictionary<string, string> ArabicStrings => Arabic;

    private static readonly Dictionary<string, string> English = new(StringComparer.Ordinal)
    {
        ["AppTitle"] = "H-ADB v1.0.0 — Android Servicing & Mirroring Utility",
        ["BrandName"] = "H-ADB",
        ["BrandHeritage"] = "Re-engineered from Adb Pro",
        ["VersionBadge"] = "v1.0.0 • Offline-First",
        ["SplashSubtitle"] = "Android Servicing, Diagnostics & Live Mirroring Suite",
        ["SplashInitTheme"] = "Loading dark workspace & RTL/LTR localization...",
        ["SplashInitAdb"] = "Initializing bundled ADB 37.0.3 engine (Port 5037)...",
        ["SplashInitModules"] = "Preparing App Manager, Sideload & Screen Mirror...",
        ["SplashReady"] = "Launching H-ADB...",

        // Menus
        ["MenuFile"] = "File",
        ["MenuOpenPlatformTools"] = "Open Platform-Tools Folder",
        ["MenuExportLog"] = "Export Terminal Log...",
        ["MenuExit"] = "Exit",
        ["MenuDevice"] = "Device",
        ["MenuSelectDevice"] = "Active Device",
        ["MenuRefreshTelemetry"] = "Refresh Device Telemetry",
        ["MenuWirelessConnect"] = "Wireless ADB Connect / Pair...",
        ["MenuDisconnectWireless"] = "Disconnect Wireless Devices",
        ["MenuReboot"] = "Reboot Device",
        ["RebootNormal"] = "Normal System",
        ["RebootRecovery"] = "Recovery Mode",
        ["RebootBootloader"] = "Bootloader / Fastboot",
        ["RebootDownload"] = "Download Mode",
        ["RebootEdl"] = "EDL Mode",
        ["MenuTools"] = "Tools",
        ["MenuOpenShell"] = "Open ADB Shell Prompt",
        ["MenuCaptureScreenshot"] = "Capture Device Screenshot...",
        ["MenuAdbCommands"] = "ADB Commands",
        ["MenuStartServer"] = "Start ADB Server",
        ["MenuKillServer"] = "Kill ADB Server",
        ["MenuRestartServer"] = "Restart ADB Server",
        ["MenuListDevices"] = "List Connected Devices (adb devices -l)",
        ["MenuShowAdbVersion"] = "Show ADB Version",
        ["MenuHelp"] = "Help",
        ["MenuTroubleshoot"] = "USB Debugging & Android 17 Guide",
        ["MenuAbout"] = "About H-ADB",

        // Telemetry & Footer
        ["StateDisconnected"] = "DISCONNECTED",
        ["StateConnected"] = "CONNECTED",
        ["StateUnauthorized"] = "UNAUTHORIZED",
        ["StateRecovery"] = "RECOVERY",
        ["StateSideload"] = "SIDELOAD",
        ["TelemetryNoDevice"] = "No Android device detected  |  Enable USB Debugging or use Wireless ADB (Pair/Connect)",
        ["TelemetryUnauthorized"] = "USB Debugging unauthorized  |  Unlock your phone and tap 'Allow' on the RSA prompt",
        ["BtnRefresh"] = "Refresh",
        ["BtnReboot"] = "Reboot",
        ["AdbChecking"] = "ADB Status: Checking (Port 5037)",
        ["AdbRunning"] = "ADB Status: Running (Port 5037)",
        ["AdbStopped"] = "ADB Status: Stopped (Port 5037)",
        ["AdbMissing"] = "ADB Status: adb.exe Missing",
        ["OfflinePrivacyBadge"] = "100% Local • Zero Telemetry",

        // Sidebar Tabs
        ["NavAppManager"] = "App Manager",
        ["NavDataBackup"] = "Data Backup",
        ["NavContactsBackup"] = "Contacts Backup",
        ["NavPhoneTransfer"] = "Phone Transfer",
        ["NavAdwareScanner"] = "Adware Scanner",
        ["NavSideload"] = "ADB Sideload",
        ["NavScreenMirror"] = "Screen Mirror",
        ["NavDeviceToolbox"] = "Device & Logcat",

        // Console
        ["ConsoleHeader"] = "ADB Terminal Console & Logs",
        ["BtnClearLog"] = "Clear Log",
        ["BtnExportLog"] = "Export Log",
        ["CmdRun"] = "Run",
        ["CmdPlaceholder"] = "Type ADB command (e.g. shell wm size, devices -l, shell getprop)...",

        // App Manager
        ["AppMgrTitle"] = "App Manager — Installed Applications",
        ["AppMgrSubtitle"] = "High-speed async icon & label extraction (version-cached), APK/APKS/XAPK install & package control",
        ["BtnInstallApk"] = "Install APK",
        ["BtnLaunchApp"] = "Launch",
        ["BtnSelectAllApps"] = "Select All",
        ["BtnUninstall"] = "Uninstall",
        ["BtnExtractApk"] = "Extract APK",
        ["BtnDisable"] = "Disable",
        ["BtnEnable"] = "Enable",
        ["BtnForceStop"] = "Force Stop",
        ["BtnClearData"] = "Clear Data",
        ["BtnClearIconCache"] = "Clear Icon Cache",
        ["SearchAppsPlaceholder"] = "Search package or app name...",
        ["FilterAll"] = "All",
        ["FilterUser"] = "User Apps",
        ["FilterSystem"] = "System Apps",
        ["FilterDisabled"] = "Disabled",
        ["ColSelect"] = "Sel",
        ["ColIcon"] = "Icon",
        ["ColAppName"] = "App Name",
        ["ColPackage"] = "Package Name",
        ["ColVersion"] = "Version",
        ["ColSize"] = "Size",
        ["ColType"] = "Type",
        ["ColStatus"] = "Status",
        ["ColPath"] = "Install Path",
        ["Type_User"] = "User",
        ["Type_System"] = "System",
        ["Type_SystemUpdate"] = "System (Update)",
        ["Status_Active"] = "Active",
        ["Status_Disabled"] = "Disabled",

        // Data Backup
        ["DataBackupTitle"] = "Data Backup & Restore",
        ["DataBackupSubtitle"] = "Pull Android internal storage directories directly to PC or push backups back to the device",
        ["DataSelectDirs"] = "Select Internal Storage Directories",
        ["BtnSelectAll"] = "Select All",
        ["BtnClearAll"] = "Clear All",
        ["DirDcim"] = "Camera & Photos (/sdcard/DCIM)",
        ["DirPictures"] = "Pictures & Screenshots (/sdcard/Pictures)",
        ["DirDownloads"] = "Downloads (/sdcard/Download)",
        ["DirDocuments"] = "Documents (/sdcard/Documents)",
        ["DirWhatsApp"] = "WhatsApp Media (/sdcard/Android/media/com.whatsapp)",
        ["DirCustom"] = "Custom Path:",
        ["BackupDestLabel"] = "PC Backup Destination Folder",
        ["BtnBrowse"] = "Browse...",
        ["BtnOpenFolder"] = "Open Folder",
        ["BtnStartBackup"] = "Start Backup",
        ["BtnRestoreBackup"] = "Restore Backup to Device",
        ["BtnCancel"] = "Cancel",
        ["DataBackupReady"] = "Ready. Choose directories and click Start Backup or Restore Backup to Device.",

        // Contacts Backup
        ["ContactsTitle"] = "Contacts Backup & Restore",
        ["ContactsSubtitle"] = "Query device contacts to preview & export vCard 3.0 (.vcf), or import a local .vcf file to the device",
        ["BtnLoadContacts"] = "Load Device Contacts",
        ["BtnExportVcf"] = "Export to .vcf",
        ["ContactsOemNotice"] = "Note: On MIUI/HyperOS, ColorOS, Samsung Knox, or Android 14+ restricted profiles, enable 'USB Debugging (Security Settings)' if content provider access is blocked.",
        ["SearchContactsPlaceholder"] = "Filter contacts by name, phone, or email...",
        ["ImportVcfTitle"] = "Import vCard (.vcf) File to Device",
        ["BtnBrowseVcf"] = "Browse .vcf...",
        ["BtnImportVcf"] = "Import .vcf to Device",
        ["ContactsImportHint"] = "Pushes to /sdcard/Download/hadb_import.vcf and opens Android Contacts import prompt.",
        ["ColDisplayName"] = "Display Name",
        ["ColPhones"] = "Phone Number(s)",
        ["ColEmails"] = "Email Address(es)",
        ["ColOrg"] = "Organization",

        // Phone Transfer
        ["TransferTitle"] = "Device-to-Device Migration",
        ["TransferSubtitle"] = "Migrate user apps, contacts, photos, documents, and WhatsApp media via 2-Step PC Staging or Direct Dual-USB",
        ["TransferSecurityNotice"] = "Security Notice: Google Accounts, email login tokens, banking credentials, and encrypted app sessions are hardware-protected by Android Keystore and cannot be cloned over ADB.",
        ["TransferModeTitle"] = "Transfer Mode",
        ["TransferModeAutoClone"] = "Full Auto Clone (One-Click Automatic Phone-to-Phone Migration with Report)",
        ["TransferModeStaging"] = "2-Step Staging Mode (One USB Cable: Old Phone -> PC Staging -> New Phone)",
        ["TransferModeDualUsb"] = "Direct Dual-USB Mode (Two ADB Devices Connected Simultaneously)",
        ["BtnAutoCloneStart"] = "Start Full Auto Clone",
        ["BtnAutoCloneOneCable"] = "Auto 1-Cable Clone (Pull -> Wait New Phone -> Push)",
        ["ItemSmsCallLogs"] = "SMS Messages & Call Logs (Android 5–17, subject to OEM permission)",
        ["ItemSafeSettings"] = "System Display & UI Preferences (Dark Mode, Font Scale, Screen Timeout)",
        ["BtnRotate"] = "Rotate 90°",
        ["BtnFitWindow"] = "Fit Ratio",
        ["ToolboxTitle"] = "Device Hardware Dashboard, Display Tweaks & Live Logcat",
        ["ToolboxSubtitle"] = "Inspect real-time storage/RAM/battery/security patch, adjust DPI/resolution, browse quick tools & stream logcat",
        ["BtnStartLogcat"] = "Start Logcat",
        ["BtnStopLogcat"] = "Stop Logcat",
        ["BtnApplyDpi"] = "Apply DPI",
        ["BtnResetDpi"] = "Reset Display",
        ["BtnCleanStaging"] = "Clean Staging",
        ["BtnStep1Pull"] = "Step 1: Extract from Old Phone to PC",
        ["BtnStep2Push"] = "Step 2: Push Staged Data to New Phone",
        ["SourceDeviceLabel"] = "Source (Old) Device:",
        ["TargetDeviceLabel"] = "Target (New) Device:",
        ["BtnSwap"] = "Swap",
        ["BtnStartDirectTransfer"] = "Start Direct Transfer",
        ["TransferItemsTitle"] = "Select Migration Items",
        ["ItemUserApks"] = "User Installed APKs",
        ["ItemContacts"] = "Contacts (.vcf)",
        ["ItemPhotos"] = "Camera & Photos (/sdcard/DCIM)",
        ["ItemDocsDownloads"] = "Downloads & Documents (/sdcard/Download, /sdcard/Documents)",
        ["ItemWhatsApp"] = "WhatsApp Media (/sdcard/Android/media/com.whatsapp)",
        ["TransferReady"] = "Ready for migration.",

        // Adware Scanner
        ["AdwareTitle"] = "Hidden Adware & System Threat Scanner",
        ["AdwareSubtitle"] = "Detects hidden launcher icons, overlay ad abuse, silent APK droppers, and active Device Admin locks",
        ["BtnScanDevice"] = "Scan Device",
        ["BtnRemoveSelectedThreats"] = "Remove Admin & Uninstall Selected",
        ["BtnCleanHighRisk"] = "Clean All High-Risk Threats",
        ["AdwareIdleHint"] = "Click 'Scan Device' to inspect packages via pm, dumpsys package, and dumpsys device_policy.",
        ["ColRisk"] = "Risk Level",
        ["ColIndicators"] = "Detected Threat Indicators",
        ["ColAdmin"] = "Device Admin",

        // ADB Sideload
        ["SideloadTitle"] = "ADB Sideload — TWRP & Recovery Flasher",
        ["SideloadSubtitle"] = "Flash ROMs, Magisk, GApps, kernels, and OTA ZIP packages in TWRP or Recovery Sideload mode",
        ["BtnAddZip"] = "Add ZIP",
        ["BtnRemove"] = "Remove",
        ["BtnClear"] = "Clear",
        ["BtnStartSideload"] = "Start ADB Sideload",
        ["BtnRebootRecovery"] = "Reboot to Recovery",
        ["BtnTwrpSideload"] = "Start TWRP Sideload",
        ["BtnWipeCache"] = "Wipe Cache & Dalvik",
        ["ChkAutoTwrp"] = "Auto-run 'adb shell twrp sideload' when device is detected in TWRP Recovery mode",
        ["SideloadTip"] = "Tip: Click 'Add ZIP' or drag & drop flashable .zip packages directly into the queue above.",
        ["ColFileName"] = "Package File",
        ["ColKind"] = "Detected Package Type",
        ["ColFilePath"] = "Local File Path",

        // Screen Mirror
        ["MirrorTitle"] = "Screen Mirror — Live Device Display & Control",
        ["MirrorSubtitle"] = "60 FPS real-time Android screen mirroring, seamless zero-drop PiP Popup, audio forwarding & MP4 recording",
        ["BtnStartMirror"] = "Start Mirror",
        ["BtnStopMirror"] = "Stop",
        ["BtnPopOut"] = "Pop Out",
        ["BtnDockBack"] = "Dock Back",
        ["BtnRecordMp4"] = "Record MP4",
        ["BtnStopRecord"] = "Stop Recording",
        ["BtnScreenshot"] = "Screenshot",
        ["MirrorSettingsTitle"] = "Display & Stream Settings",
        ["ChkStartEmbedded"] = "Embed Inside H-ADB",
        ["LblResolution"] = "Max Resolution:",
        ["LblBitrate"] = "Video Bitrate:",
        ["LblFps"] = "Max FPS:",
        ["ChkAudio"] = "Forward Device Audio (Android 11+)",
        ["ChkStayAwake"] = "Keep Device Awake",
        ["ChkScreenOff"] = "Turn Phone Screen Off (Battery)",
        ["ChkAlwaysOnTop"] = "Always On Top (Floating PiP)",
        ["ChkReadOnly"] = "View Only (Disable Touch Input)",
        ["MirrorPlaceholder"] = "H-ADB Live Screen Mirror\n\nConnect an authorized Android device and click 'Start Mirror' to stream live display.\nYou can pop out or dock back instantaneously without dropping the stream.",
        ["MirrorInPopup"] = "Mirroring in detachable Popup Window.\nClick 'Dock Back' to re-embed inside H-ADB seamlessly.",
        ["BtnPin"] = "Pin",
        ["BtnPinned"] = "Pinned",
        ["BtnClose"] = "Close",
        ["HwBack"] = "Back",
        ["HwHome"] = "Home",
        ["HwRecents"] = "Recents",
        ["HwPower"] = "Power",
        ["HwVolUp"] = "Vol+",
        ["HwVolDown"] = "Vol-",
        ["HwWake"] = "Wake",

        // Wireless Dialog
        ["WirelessTitle"] = "Wireless ADB (Android 11–17 Pair & Connect)",
        ["WirelessDesc"] = "Use 'Pair Device' first if connecting via Android Wireless Debugging (Settings -> Developer Options -> Wireless debugging -> Pair device with pairing code), then Connect.",
        ["WirelessPairHeader"] = "1. Pair New Device (Android 11–17)",
        ["WirelessPairAddr"] = "Pairing IP:Port (e.g., 192.168.1.45:37123):",
        ["WirelessPairCode"] = "6-Digit Pairing Code:",
        ["BtnPair"] = "Pair",
        ["WirelessConnectHeader"] = "2. Connect to Device (TCP/IP)",
        ["WirelessConnectAddr"] = "Device IP:Port (e.g., 192.168.1.45:5555):",
        ["BtnConnect"] = "Connect",

        // Dialogs
        ["AboutBody"] = "H-ADB v1.0.0 — Android Servicing & Mirroring Utility\nBuilt with C# (.NET 10 WPF + SkiaSharp) • 100% Local & Offline-First\n\nDeveloper & Contact:\n• GitHub: https://github.com/asydalwr\n• Phone / WhatsApp: +967776797221\n• Instagram & Facebook: riv.m4\n• Telegram: @riv_m4\n\nUpgrades & Capabilities:\n• Instant Runtime Arabic (RTL) & English (LTR) switching\n• High-speed async app icon & real label extraction (version-cached)\n• Android 5.0 (API 21) through Android 17 (API 37) compatibility\n• Full Auto Phone Clone & Seamless PiP Screen Mirror\n• Zero telemetry, zero external network calls, clean child process lifecycle",
        ["TroubleshootBody"] = "1. Bundled Platform-Tools:\n   H-ADB bundles Android Platform-Tools 37.0.3 (adb.exe) inside ./platform-tools.\n\n2. Enable USB Debugging on Android (including Android 15–17):\n   Settings -> About Phone -> Tap 'Build Number' 7 times -> Developer Options -> Enable 'USB Debugging'.\n\n3. Authorize RSA Fingerprint:\n   Unlock the phone and tap 'Allow' on 'Allow USB debugging?'.\n\n4. Wireless Debugging (Android 11–17):\n   Developer Options -> Wireless Debugging -> Pair device with pairing code -> Enter Pairing IP:Port & 6-digit code in H-ADB -> Then Connect using the main Wireless Debugging IP:Port.\n\n5. OEM Security Restrictions (MIUI/HyperOS/ColorOS):\n   Also enable 'Install via USB' and 'USB Debugging (Security Settings)' for APK installation & contacts queries."
    };

    private static readonly Dictionary<string, string> Arabic = new(StringComparer.Ordinal)
    {
        ["AppTitle"] = "H-ADB v1.0.0 — أداة صيانة وعرض أجهزة أندرويد",
        ["BrandName"] = "H-ADB",
        ["BrandHeritage"] = "نسخة مطوّرة من Adb Pro",
        ["VersionBadge"] = "v1.0.0 • محلي بالكامل",
        ["SplashSubtitle"] = "منصة صيانة أجهزة أندرويد وعرض الشاشة الفوري",
        ["SplashInitTheme"] = "جاري تهيئة الواجهة الداكنة ونظام اللغتين...",
        ["SplashInitAdb"] = "جاري تشغيل محرك ADB 37.0.3 المدمج (منفذ 5037)...",
        ["SplashInitModules"] = "جاري تجهيز مدير التطبيقات والتفليش وعرض الشاشة...",
        ["SplashReady"] = "جاري تشغيل H-ADB...",

        // Menus
        ["MenuFile"] = "ملف",
        ["MenuOpenPlatformTools"] = "فتح مجلد Platform-Tools",
        ["MenuExportLog"] = "تصدير سجل الطرفية...",
        ["MenuExit"] = "خروج",
        ["MenuDevice"] = "الجهاز",
        ["MenuSelectDevice"] = "الجهاز النشط",
        ["MenuRefreshTelemetry"] = "تحديث بيانات الجهاز",
        ["MenuWirelessConnect"] = "اتصال / اقتران ADB لاسلكي...",
        ["MenuDisconnectWireless"] = "قطع اتصال الأجهزة اللاسلكية",
        ["MenuReboot"] = "إعادة تشغيل الجهاز",
        ["RebootNormal"] = "النظام العادي",
        ["RebootRecovery"] = "وضع الريكفري (Recovery)",
        ["RebootBootloader"] = "وضع البوتلودر / Fastboot",
        ["RebootDownload"] = "وضع الداونلود (Download)",
        ["RebootEdl"] = "وضع EDL",
        ["MenuTools"] = "أدوات",
        ["MenuOpenShell"] = "فتح موجه أوامر ADB Shell",
        ["MenuCaptureScreenshot"] = "التقاط لقطة شاشة للجهاز...",
        ["MenuAdbCommands"] = "أوامر ADB",
        ["MenuStartServer"] = "تشغيل خادم ADB",
        ["MenuKillServer"] = "إيقاف خادم ADB",
        ["MenuRestartServer"] = "إعادة تشغيل خادم ADB",
        ["MenuListDevices"] = "عرض الأجهزة المتصلة (adb devices -l)",
        ["MenuShowAdbVersion"] = "عرض إصدار ADB",
        ["MenuHelp"] = "مساعدة",
        ["MenuTroubleshoot"] = "دليل تصحيح USB وأندرويد 17",
        ["MenuAbout"] = "حول H-ADB",

        // Telemetry & Footer
        ["StateDisconnected"] = "غير متصل",
        ["StateConnected"] = "متصل",
        ["StateUnauthorized"] = "غير مصرح",
        ["StateRecovery"] = "ريكفري",
        ["StateSideload"] = "سايدلود",
        ["TelemetryNoDevice"] = "لم يتم اكتشاف أي جهاز أندرويد  |  فعّل تصحيح أخطاء USB أو استخدم ADB اللاسلكي",
        ["TelemetryUnauthorized"] = "تصحيح USB غير مصرح  |  افتح قفل الهاتف واضغط 'سماح' على نافذة التصحيح",
        ["BtnRefresh"] = "تحديث",
        ["BtnReboot"] = "إعادة تشغيل",
        ["AdbChecking"] = "حالة ADB: جاري الفحص (منفذ 5037)",
        ["AdbRunning"] = "حالة ADB: يعمل (منفذ 5037)",
        ["AdbStopped"] = "حالة ADB: متوقف (منفذ 5037)",
        ["AdbMissing"] = "حالة ADB: ملف adb.exe مفقود",
        ["OfflinePrivacyBadge"] = "محلي 100% • بدون تتبع",

        // Sidebar Tabs
        ["NavAppManager"] = "مدير التطبيقات",
        ["NavDataBackup"] = "نسخ البيانات",
        ["NavContactsBackup"] = "نسخ جهات الاتصال",
        ["NavPhoneTransfer"] = "نقل بين هاتفين",
        ["NavAdwareScanner"] = "فاحص الإعلانات الضارة",
        ["NavSideload"] = "تفليش Sideload",
        ["NavScreenMirror"] = "عرض الشاشة",
        ["NavDeviceToolbox"] = "معلومات الجهاز وLogcat",

        // Console
        ["ConsoleHeader"] = "سجل ووحدة تحكم ADB",
        ["BtnClearLog"] = "مسح السجل",
        ["BtnExportLog"] = "تصدير السجل",
        ["CmdRun"] = "تنفيذ",
        ["CmdPlaceholder"] = "اكتب أمر ADB (مثال: shell wm size أو devices -l)...",

        // App Manager
        ["AppMgrTitle"] = "مدير التطبيقات — التطبيقات المثبتة",
        ["AppMgrSubtitle"] = "استخراج سريع ومتوازي للأيقونات والأسماء الحقيقية (مع ذاكرة مؤقتة حسب الإصدار) وتثبيت APK/APKS/XAPK",
        ["BtnInstallApk"] = "تثبيت APK",
        ["BtnLaunchApp"] = "تشغيل",
        ["BtnSelectAllApps"] = "تحديد الكل",
        ["BtnUninstall"] = "إلغاء التثبيت",
        ["BtnExtractApk"] = "استخراج APK",
        ["BtnDisable"] = "تعطيل",
        ["BtnEnable"] = "تفعيل",
        ["BtnForceStop"] = "إيقاف إجباري",
        ["BtnClearData"] = "مسح البيانات",
        ["BtnClearIconCache"] = "مسح ذاكرة الأيقونات",
        ["SearchAppsPlaceholder"] = "ابحث باسم الحزمة أو التطبيق...",
        ["FilterAll"] = "الكل",
        ["FilterUser"] = "تطبيقات المستخدم",
        ["FilterSystem"] = "تطبيقات النظام",
        ["FilterDisabled"] = "المعطّلة",
        ["ColSelect"] = "تحديد",
        ["ColIcon"] = "الأيقونة",
        ["ColAppName"] = "اسم التطبيق",
        ["ColPackage"] = "اسم الحزمة",
        ["ColVersion"] = "الإصدار",
        ["ColSize"] = "الحجم",
        ["ColType"] = "النوع",
        ["ColStatus"] = "الحالة",
        ["ColPath"] = "مسار التثبيت",
        ["Type_User"] = "مستخدم",
        ["Type_System"] = "نظام",
        ["Type_SystemUpdate"] = "نظام (محدّث)",
        ["Status_Active"] = "نشط",
        ["Status_Disabled"] = "معطّل",

        // Data Backup
        ["DataBackupTitle"] = "النسخ الاحتياطي واستعادة البيانات",
        ["DataBackupSubtitle"] = "سحب مجلدات الذاكرة الداخلية من الهاتف إلى الكمبيوتر أو استعادتها إلى الجهاز",
        ["DataSelectDirs"] = "اختر مجلدات الذاكرة الداخلية",
        ["BtnSelectAll"] = "تحديد الكل",
        ["BtnClearAll"] = "إلغاء الكل",
        ["DirDcim"] = "الكاميرا والصور (/sdcard/DCIM)",
        ["DirPictures"] = "الصور ولقطات الشاشة (/sdcard/Pictures)",
        ["DirDownloads"] = "التنزيلات (/sdcard/Download)",
        ["DirDocuments"] = "المستندات (/sdcard/Documents)",
        ["DirWhatsApp"] = "وسائط واتساب (/sdcard/Android/media/com.whatsapp)",
        ["DirCustom"] = "مسار مخصص:",
        ["BackupDestLabel"] = "مجلد حفظ النسخة الاحتياطية على الكمبيوتر",
        ["BtnBrowse"] = "استعراض...",
        ["BtnOpenFolder"] = "فتح المجلد",
        ["BtnStartBackup"] = "بدء النسخ الاحتياطي",
        ["BtnRestoreBackup"] = "استعادة النسخة للجهاز",
        ["BtnCancel"] = "إلغاء",
        ["DataBackupReady"] = "جاهز. اختر المجلدات ثم اضغط بدء النسخ الاحتياطي أو الاستعادة.",

        // Contacts Backup
        ["ContactsTitle"] = "نسخ واستعادة جهات الاتصال",
        ["ContactsSubtitle"] = "جلب جهات الاتصال ومعاينتها وتصديرها بصيغة vCard 3.0 (.vcf) أو استيراد ملف .vcf إلى الجهاز",
        ["BtnLoadContacts"] = "جلب جهات الاتصال",
        ["BtnExportVcf"] = "تصدير إلى .vcf",
        ["ContactsOemNotice"] = "ملاحظة: في أنظمة MIUI/HyperOS وColorOS وSamsung Knox وأندرويد 14+، فعّل خيار 'USB Debugging (Security Settings)' إذا تم حظر الوصول لجهات الاتصال.",
        ["SearchContactsPlaceholder"] = "تصفية بالاسم أو الرقم أو البريد...",
        ["ImportVcfTitle"] = "استيراد ملف vCard (.vcf) إلى الجهاز",
        ["BtnBrowseVcf"] = "اختيار .vcf...",
        ["BtnImportVcf"] = "استيراد .vcf للجهاز",
        ["ContactsImportHint"] = "يتم رفع الملف إلى /sdcard/Download/hadb_import.vcf وفتح نافذة الاستيراد في الهاتف.",
        ["ColDisplayName"] = "الاسم",
        ["ColPhones"] = "أرقام الهاتف",
        ["ColEmails"] = "البريد الإلكتروني",
        ["ColOrg"] = "المؤسسة",

        // Phone Transfer
        ["TransferTitle"] = "نقل البيانات بين هاتفين",
        ["TransferSubtitle"] = "نقل التطبيقات وجهات الاتصال والصور والمستندات ووسائط واتساب عبر مرحلتين أو عبر كابلين USB مباشرة",
        ["TransferSecurityNotice"] = "تنبيه أمني: حسابات Google ورموز البريد وتطبيقات البنوك محمية عتادياً عبر Android Keystore ولا يمكن نسخها عبر ADB — يلزم تسجيل الدخول يدوياً على الهاتف الجديد.",
        ["TransferModeTitle"] = "وضع النقل",
        ["TransferModeAutoClone"] = "النسخ التلقائي الكامل (نقل الهاتف بالكامل لهاتف آخر تلقائياً مع تقرير)",
        ["TransferModeStaging"] = "وضع المرحلتين (كابل واحد: الهاتف القديم -> تخزين مؤقت بالكمبيوتر -> الهاتف الجديد)",
        ["TransferModeDualUsb"] = "وضع النقل المباشر بكابلين USB (توصيل الجهازين معاً)",
        ["BtnAutoCloneStart"] = "بدء النسخ الكامل التلقائي",
        ["BtnAutoCloneOneCable"] = "نسخ تلقائي بكابل واحد (سحب -> انتظار الهاتف الجديد -> إرسال)",
        ["ItemSmsCallLogs"] = "الرسائل النصية وسجل المكالمات (حسب صلاحيات النظام)",
        ["ItemSafeSettings"] = "إعدادات الشاشة والواجهة (الوضع الليلي، حجم الخط، مهلة الشاشة)",
        ["BtnRotate"] = "تدوير 90°",
        ["BtnFitWindow"] = "ضبط النسبة",
        ["ToolboxTitle"] = "لوحة الجهاز والعتاد وتعديل الدقة وسجل Logcat المباشر",
        ["ToolboxSubtitle"] = "فحص الذاكرة والبطارية والرام وتصحيح الأمان وتعديل DPI وبث Logcat المباشر",
        ["BtnStartLogcat"] = "تشغيل Logcat",
        ["BtnStopLogcat"] = "إيقاف Logcat",
        ["BtnApplyDpi"] = "تطبيق DPI",
        ["BtnResetDpi"] = "استعادة الافتراضي",
        ["BtnCleanStaging"] = "تنظيف المؤقت",
        ["BtnStep1Pull"] = "الخطوة 1: سحب من الهاتف القديم إلى الكمبيوتر",
        ["BtnStep2Push"] = "الخطوة 2: إرسال البيانات المخزنة إلى الهاتف الجديد",
        ["SourceDeviceLabel"] = "الجهاز المصدر (القديم):",
        ["TargetDeviceLabel"] = "الجهاز الهدف (الجديد):",
        ["BtnSwap"] = "تبديل",
        ["BtnStartDirectTransfer"] = "بدء النقل المباشر",
        ["TransferItemsTitle"] = "اختر العناصر المراد نقلها",
        ["ItemUserApks"] = "تطبيقات المستخدم (APK)",
        ["ItemContacts"] = "جهات الاتصال (.vcf)",
        ["ItemPhotos"] = "الكاميرا والصور (/sdcard/DCIM)",
        ["ItemDocsDownloads"] = "التنزيلات والمستندات (/sdcard/Download, /sdcard/Documents)",
        ["ItemWhatsApp"] = "وسائط واتساب (/sdcard/Android/media/com.whatsapp)",
        ["TransferReady"] = "جاهز لبدء النقل.",

        // Adware Scanner
        ["AdwareTitle"] = "فاحص الإعلانات الضارة والتطبيقات المشبوهة",
        ["AdwareSubtitle"] = "يكشف التطبيقات المخفية من اللانشر، وإساءة صلاحية الظهور فوق التطبيقات، والتثبيت الصامت، وصلاحيات مشرف الجهاز",
        ["BtnScanDevice"] = "فحص الجهاز",
        ["BtnRemoveSelectedThreats"] = "إزالة المشرف وحذف المحدد",
        ["BtnCleanHighRisk"] = "تنظيف جميع التهديدات الخطرة",
        ["AdwareIdleHint"] = "اضغط 'فحص الجهاز' لتحليل الحزم عبر pm وdumpsys package وdumpsys device_policy.",
        ["ColRisk"] = "مستوى الخطورة",
        ["ColIndicators"] = "مؤشرات التهديد المكتشفة",
        ["ColAdmin"] = "مشرف الجهاز",

        // ADB Sideload
        ["SideloadTitle"] = "تفليش ADB Sideload — وضع الريكفري وTWRP",
        ["SideloadSubtitle"] = "تفليش الرومات وMagisk وGApps والكرنل وتحديثات OTA بصيغة ZIP عبر TWRP أو Recovery Sideload",
        ["BtnAddZip"] = "إضافة ZIP",
        ["BtnRemove"] = "إزالة",
        ["BtnClear"] = "مسح القائمة",
        ["BtnStartSideload"] = "بدء التفليش (Sideload)",
        ["BtnRebootRecovery"] = "إعادة التشغيل للريكفري",
        ["BtnTwrpSideload"] = "تشغيل TWRP Sideload",
        ["BtnWipeCache"] = "مسح Cache وDalvik",
        ["ChkAutoTwrp"] = "تشغيل 'adb shell twrp sideload' تلقائياً عند اكتشاف الجهاز في وضع TWRP",
        ["SideloadTip"] = "تلميح: اضغط 'إضافة ZIP' أو اسحب ملفات .zip القابلة للتفليش وأفلتها في القائمة أعلاه.",
        ["ColFileName"] = "ملف الحزمة",
        ["ColKind"] = "نوع الحزمة المكتشف",
        ["ColFilePath"] = "المسار المحلي",

        // Screen Mirror
        ["MirrorTitle"] = "عرض الشاشة — بث حي وتحكم كامل",
        ["MirrorSubtitle"] = "بث شاشة أندرويد بسرعة 60 إطار/ث مع نافذة منبثقة (PiP) فورية بدون انقطاع، وتمرير الصوت وتسجيل MP4",
        ["BtnStartMirror"] = "بدء العرض",
        ["BtnStopMirror"] = "إيقاف",
        ["BtnPopOut"] = "نافذة منبثقة",
        ["BtnDockBack"] = "إرجاع للداخل",
        ["BtnRecordMp4"] = "تسجيل MP4",
        ["BtnStopRecord"] = "إيقاف التسجيل",
        ["BtnScreenshot"] = "لقطة شاشة",
        ["MirrorSettingsTitle"] = "إعدادات العرض والبث",
        ["ChkStartEmbedded"] = "دمج داخل H-ADB",
        ["LblResolution"] = "أقصى دقة:",
        ["LblBitrate"] = "معدل البت:",
        ["LblFps"] = "أقصى إطارات:",
        ["ChkAudio"] = "تمرير صوت الجهاز (أندرويد 11+)",
        ["ChkStayAwake"] = "إبقاء الشاشة مستيقظة",
        ["ChkScreenOff"] = "إطفاء شاشة الهاتف (توفير البطارية)",
        ["ChkAlwaysOnTop"] = "فوق النوافذ دائماً (PiP)",
        ["ChkReadOnly"] = "للعرض فقط (تعطيل اللمس)",
        ["MirrorPlaceholder"] = "بث شاشة H-ADB المباشر\n\nوصّل جهاز أندرويد مصرح به واضغط 'بدء العرض' لبث الشاشة.\nيمكنك فصل العرض في نافذة منبثقة أو إعادته للداخل فوراً بدون توقف البث.",
        ["MirrorInPopup"] = "يتم العرض الآن في النافذة المنبثقة.\nاضغط 'إرجاع للداخل' لإعادته بسلاسة بدون قطع البث.",
        ["BtnPin"] = "تثبيت",
        ["BtnPinned"] = "مثبّت",
        ["BtnClose"] = "إغلاق",
        ["HwBack"] = "رجوع",
        ["HwHome"] = "الرئيسية",
        ["HwRecents"] = "التطبيقات",
        ["HwPower"] = "طاقة",
        ["HwVolUp"] = "صوت+",
        ["HwVolDown"] = "صوت-",
        ["HwWake"] = "إيقاظ",

        // Wireless Dialog
        ["WirelessTitle"] = "ADB اللاسلكي (اقتران واتصال أندرويد 11–17)",
        ["WirelessDesc"] = "استخدم 'اقتران الجهاز' أولاً عند استخدام ميزة تصحيح الأخطاء اللاسلكي في أندرويد (خيارات المطور -> تصحيح الأخطاء اللاسلكي -> إقران الجهاز باستخدام رمز الإقران)، ثم اضغط اتصال.",
        ["WirelessPairHeader"] = "1. اقتران جهاز جديد (أندرويد 11–17)",
        ["WirelessPairAddr"] = "عنوان ومنفذ الاقتران (مثال: 192.168.1.45:37123):",
        ["WirelessPairCode"] = "رمز الاقتران (6 أرقام):",
        ["BtnPair"] = "اقتران",
        ["WirelessConnectHeader"] = "2. الاتصال بالجهاز (TCP/IP)",
        ["WirelessConnectAddr"] = "عنوان ومنفذ الجهاز (مثال: 192.168.1.45:5555):",
        ["BtnConnect"] = "اتصال",

        // Dialogs
        ["AboutBody"] = "H-ADB v1.0.0 — أداة صيانة وعرض أجهزة أندرويد\nمبني بلغة C# (.NET 10 WPF + SkiaSharp) • يعمل محلياً 100%\n\nالمطور ومعلومات التواصل:\n• GitHub: https://github.com/asydalwr\n• الهاتف / واتساب: +967776797221\n• إنستجرام وفيسبوك: riv.m4\n• تيليجرام: @riv_m4\n\nالتحسينات والمزايا:\n• دعم كامل وفوري للغة العربية (RTL) والإنجليزية (LTR) بدون إعادة تشغيل\n• استخراج فائق السرعة لأيقونات التطبيقات وأسمائها الحقيقية\n• توافق كامل من أندرويد 5.0 حتى أندرويد 17 (API 37)\n• نسخ الهاتف بالكامل تلقائياً وعرض الشاشة بنافذة منبثقة بدون انقطاع\n• خالٍ تماماً من التتبع والاتصالات الخارجية مع تنظيف كامل للعمليات عند الإغلاق",
        ["TroubleshootBody"] = "1. أدوات Platform-Tools المدمجة:\n   يحتوي H-ADB على Android Platform-Tools 37.0.3 داخل مجلد ./platform-tools.\n\n2. تفعيل تصحيح أخطاء USB (حتى أندرويد 15–17):\n   الإعدادات -> حول الهاتف -> اضغط 'رقم الإصدار' 7 مرات -> خيارات المطور -> فعّل 'تصحيح أخطاء USB'.\n\n3. الموافقة على بصمة RSA:\n   افتح قفل الهاتف واضغط 'سماح' عند ظهور نافذة 'السماح بتصحيح أخطاء USB؟'.\n\n4. التصحيح اللاسلكي (أندرويد 11–17):\n   خيارات المطور -> تصحيح الأخطاء اللاسلكي -> إقران الجهاز برمز الإقران -> أدخل العنوان والرمز في H-ADB ثم اتصل بالمنفذ الرئيسي.\n\n5. قيود الشركات المصنّعة (MIUI/HyperOS/ColorOS):\n   فعّل أيضاً خيار 'التثبيت عبر USB' و'تصحيح USB (إعدادات الأمان)' لتثبيت التطبيقات وجلب جهات الاتصال."
    };
}
