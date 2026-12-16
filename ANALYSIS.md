# Adb Pro Reverse-Engineering Analysis & H-ADB Architecture Plan

## 1. Executive Summary
Static inspection of **`AdbPro`** (`C:\Users\HAYDER\AppData\Local\Programs\AdbPro\AdbPro.dll`, SHA-256 `3047dc5aa1a653ce563c36f2bfc4c5b1a806e668494765615925f1ba5cd91b74`) using **REA MCP** (`inspect_managed_artifact`, `inspect_managed_members`, `inspect_managed_native_boundaries`, and `inspect_analysis_view`) reveals a **.NET 8.0 Windows Desktop (WinForms)** application utilizing **SkiaSharp 4.159.0** for image decoding/rendering and bundling **Android Platform-Tools v37.0.3** (`adb.exe` 1.0.41) and **scrcpy v5.1** (SDL 3.4.22, FFmpeg libav 63/61, libusb 1.0.30).

This document summarizes the observed architecture of `AdbPro` and defines the clean-room, enhanced architecture for **`H-ADB`**.

---

## 2. Phase 1 Findings (Observed via REA MCP)

### 2.1 Tech Stack & Packaging
- **Runtime & UI Framework:** `.NET 8.0` (`net8.0-windows`), `System.Windows.Forms` (`Microsoft.WindowsDesktop.App 8.0.0`), `System.Drawing.Common`, `System.Text.Json`, `System.IO.Compression.ZipFile`, `System.Net.Http`.
- **Image Processing:** `SkiaSharp` (`4.159.0` + native `libSkiaSharp.dll`) used in `AdbPro.Services.AppIconService` to decode PNG/WebP icon streams extracted from Android APKs.
- **Bundled Binaries:**
  - `platform-tools\adb.exe` (`Pkg.Revision=37.0.3`, `Version 37.0.3-16887417`), `fastboot.exe`, `AdbWinApi.dll`, `AdbWinUsbApi.dll`, `sqlite3.exe`, etc.
  - `scrcpy\scrcpy.exe` (`v5.1`), `scrcpy-server`, `SDL3.dll`, `avcodec-63.dll`, `avformat-63.dll`, `avutil-61.dll`, `swresample-7.dll`, `libusb-1.0.dll`.
- **Embedded Resources (`ManifestResource`):** `AdbPro.Assets.app.ico` and `AdbPro.Assets.logo.png`.
- **Native Win32 P/Invoke Boundaries (`user32.dll`, `dwmapi.dll`):**
  - `DwmSetWindowAttribute` (`DWMWA_WINDOW_CORNER_PREFERENCE` / `DWMWCP_DONOTROUND`) for sharp custom-chrome borders.
  - `ReleaseCapture` + `SendMessage` (`WM_NCLBUTTONDOWN`, `HT_CAPTION`) for borderless window dragging.
  - `EnumWindows`, `GetWindowThreadProcessId`, `IsWindowVisible`, `SetParent`, `GetWindowLong`, `SetWindowLong`, `MoveWindow` in `ScreenMirrorService` to embed and reparent `scrcpy.exe`'s SDL3 window.

### 2.2 UI Layout & Modules
`AdbPro.MainForm` hosts a custom dark-themed shell (`DarkTheme`: `#0D0F12`–`#22252A` surfaces, `#3B82F6` primary accent, `#F59E0B` amber highlight, `#2ECC71` success, `#C0392B` danger):
1. **Splash Screen (`SplashApplicationContext` + `SplashForm`):** Displays logo, fade-in/fade-out animation, progress bar, and startup status text.
2. **Custom Title Bar & Menu Strip:** `File`, `Device`, `Tools`, `ADB Commands`, `Help` menus, active device selector, and custom min/max/close buttons.
3. **Top Telemetry Bar:** Connection status dot (`DISCONNECTED` / `CONNECTED` / `RECOVERY` / `SIDELOAD`), device model, OS/API, CPU ABI, ADB status, serial, battery level, root state, Refresh button, and Reboot Device dropdown (`Normal`, `Recovery`, `Bootloader`, `Download`, `EDL`).
4. **Left Sidebar Navigation (7 Tabs) + ADB Footer Status (`Port 5037`):**
   - `App Manager` (`AppManagerView`)
   - `Data Backup` (`DataBackupView`)
   - `Contacts Backup` (`ContactsBackupView`)
   - `Phone Transfer` (`PhoneTransferView`)
   - `Adware Scanner` (`AdwareScannerView`)
   - `ADB Sideload` (`SideloadView`)
   - `Screen Mirror` (`ScreenMirrorView`)
5. **Bottom Terminal Console & Logs:** Timestamped color-coded ADB command/output log (`[OK]`, `[WARN]`, `[ERROR]`, `[STDERR]`) with Clear Log and Export Log buttons.

### 2.3 Core Functionality & ADB Command Mapping
| Module | Observed ADB / Shell Commands |
|---|---|
| **Server & Discovery** | `start-server`, `kill-server`, `devices -l`, `version`, `connect <ip:port>`, `disconnect` |
| **Telemetry** | `shell getprop ro.product.model`, `ro.product.manufacturer`, `ro.build.version.release`, `ro.build.version.sdk`, `ro.product.cpu.abi`, `shell dumpsys battery`, `shell which su` |
| **Power / Utility** | `reboot [recovery\|bootloader\|download\|edl]`, `shell screencap -p /sdcard/...` + `pull` + `rm`, interactive `cmd.exe` `adb -s <serial> shell` |
| **App Manager** | `shell pm list packages -f / -3 / -s / -d`, `shell dumpsys package packages`, `shell "stat -c '%s\|...' ..."`, `install -r`, `install-multiple -r` (for `.apks`/`.xapk` + `.obb`), `uninstall [--user 0]`, `shell pm uninstall`, `shell pm disable-user --user 0`, `shell pm enable`, `shell am force-stop`, `shell pm clear`, `shell pm path` + `pull` |
| **Data Backup** | `shell "[ -e '<path>' ] && echo EXISTS"`, `pull "<remote>" "<local>"`, `push "<local>" "<remote>"` for `DCIM`, `Pictures`, `Download`, `Documents`, `Android/media/com.whatsapp`, and custom paths |
| **Contacts Backup** | `shell content query --uri content://com.android.contacts/data --projection display_name:data1:mimetype`, vCard 3.0 export, `push` + `shell am start -t text/x-vcard -d file:///... -a android.intent.action.VIEW` |
| **Phone Transfer** | 2-Step PC Staging (`Pull` -> `Push`/`Install`) & Direct Dual-USB transfer (User APKs, Contacts `.vcf`, DCIM, Downloads/Docs, WhatsApp Media) |
| **Adware Scanner** | `shell dumpsys device_policy` (`mAdminList` / `Active admins`), `shell cmd package query-activities --brief -a android.intent.action.MAIN -c android.intent.category.LAUNCHER`, `shell dumpsys package <pkg>` (`SYSTEM_ALERT_WINDOW`, `REQUEST_INSTALL_PACKAGES`), `shell dpm remove-active-admin <comp>` |
| **ADB Sideload** | `sideload "<zip>"` (parses `~(\d{1,3})%` & `Total xfer:`), `shell twrp sideload`, `shell twrp wipe cache`, `shell twrp wipe dalvik`, ZIP validation (`update-binary`, `payload.bin`, `anykernel.sh`, `module.prop`) |
| **Screen Mirror** | `scrcpy.exe` with `--serial`, `--window-title`, `--max-size`, `--video-bit-rate`, `--max-fps`, `--no-audio`, `--stay-awake`, `--turn-screen-off`, `--no-control`, `--window-borderless`, `--window-x=-32000 --window-y=-32000`, `--always-on-top`, `--record`; `shell input keyevent <code>` |

### 2.4 Bottlenecks & Privacy Findings
1. **Icon & Real App Name Extraction Bottlenecks (`AppIconService` / `ApkMetadataParser`):**
   - **Cache Key Flaw:** Disk cache (`IconCache_v2/<pkg>.png` & `<pkg>.label`) is keyed only by package name, ignoring `versionCode`, causing stale icons/labels after app updates.
   - **Multiple ADB Process Spawns:** `GetInstalledPackagesAsync` runs 4 separate `pm list packages` calls (`-f`, `-3`, `-s`, `-d`), followed by `dumpsys package packages`, and `AppIconService` performs per-package `unzip -p` or full APK `adb pull` calls when resolving `AndroidManifest.xml`, `resources.arsc`, adaptive icon XMLs, and icon bitmaps.
   - **Fixed Hardcoded Layout:** WinForms views use absolute pixel coordinates (`new Point(x, y)`), preventing clean runtime RTL mirroring.
2. **Screen Mirroring Pipeline:**
   - `ScreenMirrorService` spawns `scrcpy.exe` offscreen (`--window-x=-32000 --window-y=-32000 --window-borderless`), waits for its HWND via `EnumWindows`, strips caption/border styles (`WS_CHILD | WS_VISIBLE`), and calls `SetParent` onto `_viewportHost.Handle`. Switching to `ScreenMirrorPopupForm` calls `ReparentTo` with the popup's `ViewportHost.Handle`.
3. **External Network Calls / Privacy (`UpdateService`):**
   - `AdbPro.Services.UpdateService` contains an obfuscated `EncodedEndpoint` byte array targeting a GitHub update endpoint (`[a-zA-Z0-9.-]*github[a-zA-Z0-9.-]*`) and runs `RunSilentStartupUpdateCheckAsync()` automatically on every launch via `HttpClient`, plus downloads/executes `update.zip` via `apply_update.cmd`.

---

## 3. Target Architecture for `H-ADB`

### 3.1 Selected Tech Stack
- **Framework:** **C# / .NET 8.0 (`net8.0-windows`) WPF (`UseWPF=true` + `UseWindowsForms=true` for Win32 `HWND` hosting)**
  - **Why WPF:**
    1. **Instant Runtime RTL ↔ LTR:** WPF's root `FlowDirection` (`LeftToRight` ↔ `RightToLeft`) automatically mirrors all grids, stacks, menus, data grids, scrollbars, text alignment, and directional vector icons instantaneously without restarting the app or recreating controls.
    2. **Sleek Splash Screen & Vector UI:** Native `DoubleAnimation` fade-in/fade-out, crisp XAML `Path` iconography, and full Arabic/English typography.
    3. **Zero-Drop Screen Mirroring Reparenting:** A lightweight `HwndHost` wrapper (`MirrorHwndHost`) exposes a dedicated Win32 `HWND` inside both the embedded `ScreenMirrorView` and the detachable `ScreenMirrorPopupWindow`. Calling `SetParent(scrcpyHwnd, targetHwnd)` + `MoveWindow` reparents the live `scrcpy` SDL3 surface instantaneously between embedded and floating PiP windows without restarting or dropping frames.
- **Image Decoding:** `SkiaSharp` (`3.119.0`) for fast PNG/WebP decoding and adaptive icon (foreground + background) compositing.
- **Bundled Tools:** Standalone `platform-tools` (`adb.exe` 37.0.3) and `scrcpy` (`5.1`) located relative to the application directory (with `PATH` fallback).

### 3.2 Key Enhancements Implemented in `H-ADB`
1. **Centralized i18n & Instant RTL/LTR (`LocalizationService`):** Complete English (`en`) and Arabic (`ar`) string tables with dynamic `INotifyPropertyChanged` / `DynamicResource` bindings and instant `FlowDirection` toggling in the top bar.
2. **Custom Splash Screen (`SplashWindow`):** Branded **`H-ADB`** (with `Adb Pro` heritage badge) startup splash initializing the ADB server asynchronously before smoothly transitioning to `MainWindow`.
3. **High-Speed Async Icon & Label Pipeline (`FastAppMetadataService`):**
   - Single-pass `pm list packages -f -u` + `dumpsys package packages` parsing (`versionCode`, `versionName`, `installer`, flags).
   - Bounded async worker pool (`SemaphoreSlim(6)`) with progressive UI batch updates (zero UI freeze).
   - Disk + memory cache keyed by **`{packageName}_v{versionCode}`** so updated apps refresh cleanly.
   - Single-shell-call `unzip -p` extraction (`AndroidManifest.xml` + `resources.arsc` + heuristic/resolved icon) with binary AXML/ARSC parser (`ApkMetadataParser`) and adaptive icon compositing.
4. **Full Android 17 (API 37) Compatibility:**
   - Bundled `adb.exe` `37.0.3` (`Pkg.Revision=37.0.3`).
   - Complete API-to-Android version mapping table from Android 5.0 (API 21) through **Android 17 (API 37, Cinnamon Bun)**, including Android 11–17 Wireless Debugging (`adb pair <ip:port> <code>` + `adb connect <ip:port>`), scoped storage awareness, and modern `dumpsys package` / `pm` parsing.
5. **Seamless Detachable Screen Mirror Popup (`ScreenMirrorPopupWindow`):**
   - Live Win32 `SetParent` reparenting between embedded `MirrorHwndHost` and floating PiP `ScreenMirrorPopupWindow` with **Always on Top** toggle, hardware key bar, and resize synchronization — zero stream restart.
6. **Strict Privacy & Process Hygiene:**
   - Zero `HttpClient`, zero telemetry, zero update checks, 100% offline-first.
   - Graceful child process tracking & cleanup (`adb.exe` / `scrcpy.exe`) on exit (`App.OnExit` / `MainWindow.Closing`).
