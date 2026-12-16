# H-ADB

**H-ADB** is a standalone, offline-first Android Servicing & Screen Mirroring desktop utility built with **C# (.NET 10 WPF + SkiaSharp)**, re-engineered from `Adb Pro` with full Arabic (RTL) & English (LTR) support, parallel app icon/label extraction, Android 17 (API 37) compatibility, a seamless detachable PiP screen mirroring window, and zero telemetry.

---

## Key Features & Enhancements

1. **Full Arabic (RTL) & English (LTR) Instant Runtime Switching**
   - Centralized `LocalizationService` (`src/Resources/LocalizationService.cs`) with 100% key parity across English and Arabic.
   - Top-bar `EN | عربي` toggle switches language, alignment, `FlowDirection` (`LTR ↔ RTL`), and directional icons immediately at runtime without restarting.

2. **Custom Animated Splash Screen**
   - Branded `H-ADB` (`Adb Pro Edition`) splash window (`src/Windows/SplashWindow.xaml`) with smooth fade-in/out transitions and live ADB daemon startup progress.

3. **High-Speed Parallel App Icon & Real Name Extraction**
   - Uses parallel `pm list packages` queries, single-pass `dumpsys package packages`, and a bounded 6-worker async pool (`AppIconService` + `ApkMetadataParser`) using on-device `unzip -p` (with local pull fallback) and adaptive icon compositing via `SkiaSharp`.
   - Memory + disk cache (`%LocalAppData%\H-ADB\IconCache_v3`) keyed by `{packageName}_v{versionCode}` so app updates never display stale icons or labels.

4. **Full Compatibility up to Android 17 (API 37)**
   - Bundles **Android Platform-Tools v37.0.3** (`adb.exe` 1.0.41) inside `./platform-tools/`.
   - Complete API version catalog (`AndroidVersionCatalog`) from Android 5.0 (API 21) through **Android 17 (API 37, Cinnamon Bun)**.
   - Supports Android 11–17 Wireless Debugging (`adb pair <ip:port> <code>` + `adb connect <ip:port>`), split APKs (`.apks` / `.xapk` + `.obb`), and modern OEM restrictions.

5. **Seamless Detachable Screen Mirroring Popup (PiP)**
   - Bundles **scrcpy 5.1** (`./scrcpy/scrcpy.exe`) and hosts its live SDL3 window inside `MirrorHwndHost`.
   - Switching between embedded view and floating `ScreenMirrorPopupWindow` uses Win32 `SetParent` + `MoveWindow` reparenting — **zero stream restarts, zero dropped frames**, with an **Always on Top** pin toggle and hardware navigation buttons.

6. **Privacy & Process Hygiene**
   - **100% Local & Offline-First:** All update checkers, `HttpClient` calls, and external endpoints have been removed.
   - **Clean Lifecycle:** `ProcessTracker` tracks all spawned `adb`/`scrcpy` child processes and terminates them cleanly on exit.

---

## Prerequisites

- **OS:** Windows 10 / 11 (x64)
- **.NET SDK:** `.NET 10.0 SDK` (`dotnet --version` >= `10.0`)
- **Bundled Binaries:** Included in `tools/platform-tools/` and `tools/scrcpy/` and automatically copied to the build output directory.

---

## Build & Run

```powershell
# Build (Debug or Release)
dotnet build H-ADB.csproj -c Release

# Run the application
dotnet run --project H-ADB.csproj -c Release
```

Or run the compiled binary directly from `bin\Release\net10.0-windows\H-ADB.exe`.

### Headless Self-Test & Live Device Verification

```powershell
.\bin\Release\net10.0-windows\H-ADB.exe --self-test
.\bin\Release\net10.0-windows\H-ADB.exe --live-device-test
```

Verifies i18n EN/AR parity (`224` keys) & RTL/LTR runtime switching, Android 17 (API 37) mapping, version-keyed `SkiaSharp` icon caching, ADB output parsers, bundled binary availability, and live device telemetry/icons/contacts/screenshot/scrcpy embedding.

### Building & Signing `H-ADB-Setup.exe`

```powershell
powershell -ExecutionPolicy Bypass -File .\build_installer.ps1
```

Produces a standalone signed installer at `dist\H-ADB-Setup.exe` and exports the Authenticode publisher certificate at `dist\H-ADB-Publisher.cer`.

---

## Modules Included

- **App Manager:** Select All, Launch app, Install (`.apk`, `.apks`, `.xapk` + `.obb`), extract base/split APKs, uninstall (`--user 0`), disable/enable, force-stop, clear data, live search & filters.
- **Data Backup & Restore:** Pull/push `/sdcard/DCIM`, `Pictures`, `Download`, `Documents`, `Android/media/com.whatsapp`, and custom paths.
- **Contacts Backup & Restore:** Query Android Contacts provider, filter, export vCard 3.0 (`.vcf`), and push/import `.vcf`.
- **Phone Transfer & Full Auto Clone:** One-Click Full Auto Clone (Dual-USB or Auto 1-Cable Staging), migrating user APKs/split APKs, contacts, SMS/call logs (where permitted), media folders, and safe system UI settings with a generated `clone_report`.
- **Adware Scanner:** Detects hidden launcher icons, `SYSTEM_ALERT_WINDOW` overlay abuse, `REQUEST_INSTALL_PACKAGES` droppers, and active Device Admin locks (`dpm remove-active-admin`).
- **ADB Sideload:** TWRP & Recovery ZIP queue with ZIP structure validation (`update-binary`, `payload.bin`, `anykernel.sh`, `module.prop`), auto-TWRP sideload trigger, cache/dalvik wipe, and live transfer progress.
- **Screen Mirror:** Live 60/90 FPS mirroring, MP4 recording, instant `exec-out` screenshots, hardware keys, and zero-drop PiP detach/dock with automatic phone aspect-ratio sizing & 90° rotation.
- **Device & Logcat Toolbox + Interactive Console:** Hardware/RAM/Storage/Battery/Security Patch dashboard, Display DPI/Reset tweaks, live filtered `logcat` viewer, and interactive `adb >` command bar.

---

## Developer & Contact / المطور والتواصل

- **GitHub:** [https://github.com/asydalwr](https://github.com/asydalwr)
- **Phone / WhatsApp:** `+967776797221`
- **Telegram:** [@riv_m4](https://t.me/riv_m4)
- **Instagram:** [riv.m4](https://instagram.com/riv.m4)
- **Facebook:** [riv.m4](https://facebook.com/riv.m4)
