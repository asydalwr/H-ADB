# Universal Phone-to-Phone Migration Architecture (`MIGRATION_DESIGN.md`)

## 1. Overview
This specification defines the **Universal Phone-to-Phone Migration** upgrade for **`H-ADB`**, providing brand-agnostic Android-to-Android migration across Android 5.0 (API 21) through Android 17 (API 37) over USB or Wireless ADB (`adb connect` / `adb pair`), strictly local and offline-first.

---

## 2. Dual-Device Session Manager (Source → Target)
- **Simultaneous Connections:** Tracks all authorized ADB devices from `DeviceMonitorService` (USB + Wireless TCP/IP), with an inline **Wireless ADB** shortcut button.
- **Role Assignment:** Explicit **Source (Old Phone)** and **Target (New Phone)** selectors with a single-click **Swap (`⇄`)** control.
- **Storage Guard:** Queries Target `/data` available space (`df -k /data`) and Source per-category sizes (`du -sk` / APK sizes), displaying a real-time capacity bar (`Selected Size vs. Target Free Space`) and warning if free space is insufficient.
- **1-Cable Auto-Stage Fallback:** Continues to support single-cable automated extract → wait-for-new-device → push workflow when only one phone is connected.

---

## 3. Selective Migration Picker
### 3.1 Applications (Selective + Split APKs + OBB)
- Reuses `AdbService.GetInstalledPackagesAsync` + `AppIconService` (version-cached icons & real app labels) to render a searchable, filterable list of user apps with Select All / Deselect All.
- **Split-APK Pipeline:**
  1. Resolve all APK paths via `adb -s <source> shell pm path <package>` (`base.apk` + `split_config.*.apk`).
  2. Pull all splits into a temporary per-package staging directory.
  3. Install on Target via `adb -s <target> install -r` (single) or `adb -s <target> install-multiple -r` (splits).
  4. Check `/sdcard/Android/obb/<package>` on Source; if present, pull & push to Target `/sdcard/Android/obb/<package>`.
  5. Immediately delete the temporary per-package directory after installation (`zero disk bloat`).
  6. Detect ABI incompatibility (`INSTALL_FAILED_NO_MATCHING_ABIS`), downgrade (`INSTALL_FAILED_VERSION_DOWNGRADE`), or insufficient storage (`INSTALL_FAILED_INSUFFICIENT_STORAGE`) and classify clearly in the final report.

### 3.2 Contacts, SMS/MMS & Call Logs
- Queries live counts from Source (`Contacts`, `SMS`, `Call Logs`) and lets the user toggle each category or open/filter Contacts & SMS previews.
- Uses the **H-ADB Companion Helper APK (`com.hadb.helper`)** over `adb forward` loopback when migrating SMS/Call Logs/Contacts cleanly across Android 12–17, with automatic fallback to ADB `content query` + vCard 3.0 `.vcf` for Contacts if the user declines installing the Helper.

### 3.3 Files & Media + Custom `/sdcard` Browser
- Categorized checkboxes with live size estimation:
  - **Photos** (`/sdcard/DCIM`, `/sdcard/Pictures`)
  - **Videos** (`/sdcard/Movies`)
  - **Audio / Music** (`/sdcard/Music`, `/sdcard/Recordings`)
  - **Documents** (`/sdcard/Documents`)
  - **Downloads** (`/sdcard/Download`)
  - **WhatsApp Media** (`/sdcard/Android/media/com.whatsapp`)
- Includes a lazy-loaded **Custom `/sdcard` Folder Browser** (`ls -la` / directory tree) so users can pick any custom folders on Source.

### 3.4 Accounts Reference Assistant (Non-Root Safe)
- Reads registered accounts via `adb -s <source> shell dumpsys account` (parsing `Account {name=..., type=...}` only — never accessing Android Keystore or passwords).
- Renders an interactive **Account Migration Checklist** on the Target side with a one-click **"Open Add Account Settings on Target"** button (`am start -a android.settings.ADD_ACCOUNT_SETTINGS`).

---

## 4. Companion Helper APK (`com.hadb.helper`) & Loopback Protocol
- **Location:** `companion/H-ADB-Helper/` compiled via Android SDK (`android-35` / `build-tools 36.0.0`) into `tools/companion/H-ADB-Helper.apk` (`minSdk 21`, `targetSdk 35`).
- **Security:** Local TCP server bound strictly to `127.0.0.1:27183`, accessed from desktop exclusively via `adb -s <serial> forward tcp:<hostPort> tcp:27183`. Zero internet permission abuse, zero remote servers.
- **Permissions & Default SMS Role:**
  - Requests runtime permissions (`READ_CONTACTS`, `WRITE_CONTACTS`, `READ_SMS`, `READ_CALL_LOG`, `WRITE_CALL_LOG`).
  - Declares standard SMS/MMS receiver/service intents so Target can temporarily grant the **Default SMS App** role (`RoleManager` on Android 10+ / `Telephony.Sms.Intents.ACTION_CHANGE_DEFAULT` on Android 5–9) during SMS import, then prompts to restore the original SMS app.
- **JSON-Line Commands over TCP:**
  - `ping` → `{ok, sdk, defaultSms, isDefaultSms, perms}`
  - `export_contacts` / `import_contacts`
  - `export_sms` / `import_sms`
  - `export_calls` / `import_calls`

---

## 5. Pipelined Transfer Engine, Pause/Resume & Verification
- **Pipelined Execution:** Processes each selected item/folder sequentially or in bounded batches, deleting temp staging artifacts immediately upon completion of each item.
- **Controls:** Supports **Pause / Resume** (async wait gate), **Skip Current Item**, and **Cancel** (`CancellationToken`).
- **Telemetry:** Tracks per-category progress, overall progress, live throughput (`MB/s` computed from transferred bytes / elapsed time), and **ETA**.
- **Summary & Retry:** Produces a structured `MigrationReport` listing `Succeeded`, `Skipped`, and `Failed` items with exact failure reasons, and enables **"Retry Failed Items"** in one click.
