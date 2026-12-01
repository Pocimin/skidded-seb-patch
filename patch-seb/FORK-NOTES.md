# Non-Kiosk Fork Notes

> This document is stored in the `patch-seb` project folder for convenience. All source paths below are
> relative to the solution root (`sebpatch\`), not to `patch-seb\`.

This fork converts Safe Exam Browser (SEB) into a **standard, non-restrictive browser application** for
research and educational purposes. It does not attempt to control or restrict the user's operating
system: no input interception, no kiosk-mode shell manipulation, no forced focus, no application
switching restrictions. Application switching, window management and all system shortcuts follow the
operating system's default behavior at all times.

This document lists every change made compared to the upstream source tree and explains why it was
necessary.

---

## 1. Keyboard and mouse input interception (removed)

Upstream SEB installs two global low-level Windows hooks (`SetWindowsHookEx` with `WH_KEYBOARD_LL` and
`WH_MOUSE_LL`) and uses them to block input system-wide.

### `SafeExamBrowser.Monitoring\Keyboard\KeyboardInterceptor.cs`
- **Was:** Registered a global `WH_KEYBOARD_LL` hook via `INativeMethods.RegisterKeyboardHook` and blocked
  the `Apps` key, `Esc`, `F1`-`F12`, the left/right Windows keys, `PrintScreen`, `Alt+Esc`, `Alt+F4`,
  `Alt+Space`, `Ctrl+C/V/X`, `Ctrl+Esc` and all injected (programmatically sent) key events, according to
  `KeyboardSettings`.
- **Now:** A documented no-op. No hook is installed; `Start()`/`Stop()` only log. The constructor no longer
  takes `INativeMethods`/`KeyboardSettings`. All system shortcuts are handled exclusively by the operating
  system.
- **Why necessary:** This was the single component that intercepted keyboard input for the whole session.

### `SafeExamBrowser.Monitoring\Mouse\MouseInterceptor.cs`
- **Was:** Registered a global `WH_MOUSE_LL` hook and blocked the auxiliary, middle and right mouse buttons
  according to `MouseSettings`.
- **Now:** A documented no-op. No hook is installed. All mouse buttons behave as the OS and the hosted
  browser define.
- **Why necessary:** Same as above, for mouse input.

### `SafeExamBrowser.Monitoring.Contracts\Keyboard\IKeyboardInterceptor.cs`, `...\Mouse\IMouseInterceptor.cs`
- XML documentation updated to reflect that interception no longer occurs (contracts retained for
  compatibility).

### `SafeExamBrowser.Client\Operations\KeyboardInterceptorOperation.cs` / `MouseInterceptorOperation.cs`
- Log messages updated; the operations remain in the client startup sequence as explicit no-ops so the
  progress reporting (splash screen) and shutdown sequence stay intact.

**Note:** The underlying hook implementations (`SafeExamBrowser.WindowsApi\Hooks\KeyboardHook.cs`,
`MouseHook.cs`) remain in the codebase as unused infrastructure. The `KeyboardSettings`/`MouseSettings`
configuration sections (`AllowEsc`, `AllowAltF4`, `AllowSystemKey`, `AllowRightButton`, ...) are retained
for configuration-file compatibility but have **no effect** in this build.

---

## 2. Kiosk-mode window management and OS lockdown (removed)

### `SafeExamBrowser.Runtime\Operations\Session\KioskModeOperation.cs`
- **Was:** Implemented the two kiosk modes from the session configuration:
  - `CreateNewDesktop` - created a hidden, randomly named Windows desktop (`IDesktopFactory.CreateRandom`),
    switched the whole session onto it and monitored it (`DesktopMonitor`), and
  - `DisableExplorerShell` - **terminated `explorer.exe`** (`IExplorerShell.Terminate`) and hid all shell
    windows.
- **Now:** A documented no-op for any configured kiosk mode. No custom desktop is created and the explorer
  shell is never terminated or restarted. The constructor no longer takes
  `IDesktopFactory`/`IDesktopMonitor`/`IExplorerShell`/`IProcessFactory`.
- **Why necessary:** This is the core OS lockdown: killing the shell removes the taskbar and Start menu and
  prevents normal application switching; a private desktop hides the user's entire session.

### `SafeExamBrowser.Monitoring\Display\DisplayMonitor.cs`
- **Was:** Called `SystemParametersInfo(SPI_SETWORKAREA, ...)` to **shrink the global Windows working
  area** around the SEB taskbar (pushing other applications' maximized windows off the real taskbar), and
  removed the desktop wallpaper on Windows 7.
- **Now:** No operating system state is modified. The working area and wallpaper are left exactly as
  configured by the user. Display change monitoring is retained only to re-layout SEB's *own* shell windows
  (taskbar/action center). The constructor no longer takes `INativeMethods`/`ISystemInfo`.
- **Why necessary:** Changing the system working area is a global OS modification that affects every
  application; removing the wallpaper alters the user's desktop.

### `SafeExamBrowser.Client\Responsibilities\MonitoringResponsibility.cs`
- **Was:** 
  - Re-terminated `explorer.exe` whenever a new instance was detected
    (`ApplicationMonitor.ExplorerStarted` -> `IExplorerShell.Terminate`).
  - Showed the SEB lock screen when sticky keys, ease of access, cursor configuration or user session
    changes (Win+L / user switch) were detected, and started the corresponding system monitoring.
- **Now:** Only observes display changes to re-layout SEB's own shell windows. No explorer reaction, no
  accessibility/session lock screens, no system sentinel monitoring of sticky keys / ease of access /
  cursors. The constructor no longer takes `IApplicationMonitor`/`IExplorerShell`/`ICoordinator`.
- **Why necessary:** These handlers punished normal operating system usage (restarting explorer, changing
  accessibility settings, locking the workstation) with a lockdown screen.

### `SafeExamBrowser.Client\Operations\WindowGuardOperation.cs`
- **Was:** Activated the `WindowGuard`, which applies `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)` to
  every application window so SEB windows vanish from screenshots, screen recordings and remote-view
  tools (unless proctoring or window capture was explicitly allowed by the configuration).
- **Now:** Always deactivates the guard. The application's windows can be captured like any other window.
- **Why necessary:** Capture exclusion is a stealth feature of the kiosk build, not something a normal
  desktop application does.

### `SafeExamBrowser.Monitoring\Applications\ApplicationMonitor.cs`
- **Was (upstream):** Enforced application blacklists/whitelists: terminated or hid blacklisted processes
  at startup and while running (periodic timer + foreground-window system hooks), and fired
  `TerminationFailed` which led to a lock screen.
- **Prior fork state:** Enforcement was already disabled via commented-out code, but left dead fields
  (`captureHookId`, `foregroundHookId`) that produced compiler warnings (CS0169) and obscured the intent.
- **Now:** Class documentation states the disabled enforcement; `Initialize`/`Start`/`Stop` log the
  disabled state; the dead hook-ID fields were removed. The public API (events, `TryGetActiveApplication`,
  `TryTerminate`) is retained for the screen proctoring module and external application support.
- **Why necessary:** Process termination and window hiding are application-level restrictions.

---

## 3. Accessibility and environment restrictions (removed)

### `SafeExamBrowser.Runtime\Operations\Session\SessionIntegrityOperation.cs`
- **Was:** Force-disabled Windows Sticky Keys (`SystemParametersInfo(SPI_SETSTICKYKEYS, ...)`) unless
  allowed by configuration, verified the cursor and ease of access configurations, and **aborted the
  session** if they were "compromised".
- **Now:** A documented no-op. All accessibility features remain fully available and are never modified or
  verified. The constructor no longer takes `ISystemSentinel`.
- **Why necessary:** Disabling accessibility features and aborting on their use is OS lockdown.

### `SafeExamBrowser.Runtime\Operations\Session\RemoteSessionOperation.cs`
- **Was:** Aborted the session when a remote desktop session was detected while
  `Service.DisableRemoteConnections` was configured.
- **Now:** Logs the detection result but never aborts; remote sessions are allowed, as for any normal
  desktop application.

### `SafeExamBrowser.Runtime\Operations\Session\VirtualMachineOperation.cs`
- **Was:** Aborted the session when a virtual machine was detected while
  `Security.VirtualMachinePolicy == Deny` was configured.
- **Now:** Logs the detection result but never aborts; virtual machines are allowed (important for
  research and educational use).

### `SafeExamBrowser.Runtime\CompositionRoot.cs`, `SafeExamBrowser.Client\CompositionRoot.cs`
- Updated to the new constructor signatures; removed the now-unused `DesktopFactory`, `DesktopMonitor`,
  `ExplorerShell`, `SystemSentinel` (runtime) and `NativeMethods` (runtime) constructions.

---

## 4. Behavior summary of this build

| Area | Upstream SEB | This fork |
|---|---|---|
| Keyboard shortcuts (Alt+Tab, Alt+F4, Win, Esc, F1-F12, Ctrl+C/V/X, PrintScreen) | Blocked system-wide via `WH_KEYBOARD_LL` | Handled by the operating system |
| Mouse buttons (right/middle/auxiliary) | Blocked system-wide via `WH_MOUSE_LL` | Handled by the operating system and the browser |
| Windows explorer shell | Terminated or bypassed (kiosk mode) | Never touched; runs normally |
| Windows desktop | Replaced by a private desktop (kiosk mode) | User's default desktop |
| Global working area / wallpaper | Overridden (`SPI_SETWORKAREA`) / removed | Never modified |
| Sticky keys / ease of access / cursors | Disabled, verified, session aborted on change | Never touched, never verified |
| Lock screens (session change, accessibility, applications) | Shown on many events | Only remaining: display-configuration policy from the loaded config file |
| Other applications | Blacklisted processes terminated/hidden | Never terminated or hidden |
| Screen capture of app windows | Excluded via `SetWindowDisplayAffinity` | Normal capture behavior |
| Remote sessions / virtual machines | Start aborted per policy | Allowed, detection only logged |
| Sleep prevention (`SetThreadExecutionState`) | Config-driven (`Display/System AlwaysOn`) | Unchanged (config-driven, off by default) |

## 5. Notes and follow-ups

- **Unit test projects** (`*.UnitTests`) still reference the old constructor signatures of
  `KioskModeOperation`, `SessionIntegrityOperation`, `MonitoringResponsibility`, etc. They are not part of
  the runtime build; update them if you re-enable test runs.
- The SEB taskbar (if enabled via `UserInterface.Taskbar.EnableTaskbar`) is now a plain overlay window on
  top of the normal Windows taskbar, since the global working area is no longer modified. Disable it via
  configuration if you do not want it.
- The lock screen is still used for the *display-configuration policy check* (`Display.AllowedDisplays`,
  `InternalDisplayOnly`) that may be present in a loaded configuration file. This is a configuration-based
  policy of the application itself, not an operating system restriction. Remove the values from your
  configuration or neutralize `ValidateConfiguration` if you also want to drop that policy.
- The `SafeExamBrowser.WindowsApi\Hooks\*` and `SafeExamBrowser.WindowsApi\Desktops\*` infrastructure is
  now unused by the application and could be deleted in a future cleanup pass.
- Identity strings: see section 7 for the completed "Vichingo455" -> "rexnjordy" rename and its behavior
  notes.

## 6. Build system changes

- `SafeExamBrowser.Runtime\SafeExamBrowser.Runtime.csproj`: Removed the OpenCover code-coverage import
  (`OpenCover.4.7.1221`) and its `EnsureNuGetPackageBuildImports` guard target. OpenCover is only used for
  test coverage on CI; the missing `packages` folder in this copy made every Runtime build fail with a
  NuGet restore error.
- NuGet packages were restored via the official `nuget.exe` CLI with
  `nuget restore SafeExamBrowser.sln -Source https://api.nuget.org/v3/index.json`. The machine's
  `%AppData%\NuGet\NuGet.Config` contains an **empty** `<packageSources>` list, so the source had to be
  passed explicitly (the user config was not modified). The restore filled `sebpatch\packages\` and the
  global `~\.nuget\packages\` cache.
- `SafeExamBrowser.Configuration\Integrity\IntegrityModule.cs`: Fixed two pre-existing CS0168 warnings
  ("variable 'e' declared but never used") by changing `catch (Exception e)` to `catch (Exception)` in
  `TryCalculateAppSignatureKey` and `TryCalculateBrowserExamKey` (the fork had commented out the logging
  that consumed the exception). No behavior change.

## 7. Identity rename: original patch author identity -> "rexnjordy"

A full case-insensitive source search found every occurrence of the original patch author's identity
(19 matches in 6 files). All of them were renamed to **"rexnjordy"**:

- `SafeExamBrowser.Runtime\App.cs`: first-opening dialog text/title and the registry key path, now
  `Software\rexnjordy\SEBPatch`. **Behavior note:** the `FirstOpeningDialogShown` flag is checked under the
  new key, so the one-time info dialog is shown again once after updating.
- `SafeExamBrowser.Configuration\Integrity\IntegrityModule.cs`: the browser exam key override file is now
  read from `Documents\rexnjordy\SEBPatch\bek.txt`. **Behavior note:** if you were using a `bek.txt` under
  the old path, move it to the new location.
- `patch-seb\Form1.cs` and `patch-seb\OfflinePatcher.cs`: "About" dialogs.
- `patch-seb\Properties\AssemblyInfo.cs`: `AssemblyCompany` / `AssemblyCopyright`.
- `README.md`: display name and all URLs (CI badge, release/wiki links, Bugzilla). **Note:** these URLs
  pointed to the original author's own servers (`*.freeddns.org`, `vercel.app`); after the mechanical
  rename they will not resolve until you host your own equivalents or remove the links.
- `FORK-NOTES.md`: this documentation.

After the rename, all projects (Runtime + Client for x64/x86) and the patcher were rebuilt, and the patcher
payload refreshed (see section 8). Verification results:

- Case-insensitive source search for "vichingo" outside `bin`/`obj`/`packages`: **0 matches**.
- All 12 embedded patcher payload resources hash-match (SHA-256) the refreshed payload files.
- Binary scan of **359** built exe/dll files (x64 + x86 output, the patcher itself) plus **110** CEF
  locale `.pak` files for "vichingo" in ASCII and UTF-16 (case-insensitive): **0 matches**.

## 8. Patcher (`patch-seb`) update

### Payload refresh
- The patcher does not read `Resources\x64` / `Resources\x86` from disk at runtime. The six files per
  architecture are embedded at compile time via `ResXFileRef` entries in `Properties\Resources.resx`
  (`SafeExamBrowser*` = x64, `SafeExamBrowser1*` = x86) and written into the SEB install directory by
  `Form1.PatchThread()` / `OfflinePatcher.PatchThread()` via `File.WriteAllBytes`.
- Therefore the payload folders were refreshed with the freshly built non-kiosk binaries
  (from `build-inspection-vs\x64` and `build-inspection-vs\x86`): `SafeExamBrowser.exe`,
  `SafeExamBrowser.Client.exe`, `SafeExamBrowser.Configuration.dll`, `SafeExamBrowser.Monitoring.dll`,
  `SafeExamBrowser.UserInterface.Desktop.dll`, `SafeExamBrowser.UserInterface.Mobile.dll`.
  Both architectures were updated (the x86 payload would otherwise still contain the old restricted build).
- Version metadata of the new payload matches the old payload exactly (`SafeExamBrowser.exe`
  FileVersion/ProductVersion `3.10.1.864`, `SafeExamBrowser.Configuration.dll` `1.0.0.0`), so the patcher's
  version gate (`Variables.SupportedSEB`) and its "already patched" heuristic
  (`Configuration.dll ProductVersion == 1.0.0.0`) continue to work unchanged.
- The six payload assemblies are exactly the ones modified by this fork. The remaining assemblies of an
  installed SEB 3.10.1.864 stay compatible, because `*.Contracts` changes were documentation-only
  (identical IL).
- Note: unlike the original payload, the new assemblies are **not Authenticode-signed**. The forked SEB
  build does not perform signature verification (the integrity module is absent and its checks were
  removed), so this does not prevent execution. If SmartScreen warns on first run, that is expected for
  unsigned binaries.

### Retarget v4.5 -> v4.8
- `patch-seb.csproj` was retargeted from `.NETFramework v4.5` to `v4.8` and `App.config`
  (`supportedRuntime` SKU) updated accordingly. The build machine only contains empty leftover folders for
  the v4.5/v4.5.1 targeting packs, so MSBuild failed with MSB3644. The application uses only base class
  library APIs that exist since 4.5, and .NET Framework 4.8 is inbox on all supported Windows versions,
  so the retarget has no functional impact.
- Rebuild command: `MSBuild.exe patch-seb\patch-seb.csproj /p:Configuration=Release /p:Platform=AnyCPU`
  -> `patch-seb\bin\Release\patch-seb.exe` (0 errors, 0 warnings).
- Verification: all twelve embedded resources (`SafeExamBrowser*` and `SafeExamBrowser1*`) were
  hash-compared (SHA-256) against the source files in `Resources\x64` / `Resources\x86` - all match.

## 9. Port to SEB 3.10.2.920
- Upstream delta `upstream-3.10.1` -> `upstream-3.10.2` (tag `v3.10.2`, commit `397f8e1`,
  released 2025-05-08) was generated as a git patch excluding `patch-seb/` and `README.md` andre-applied
  onto pristine 3.10.2 in this branch. All fork changes (non-kiosk refactor sections 1-3, identity rename
  section 7,) were re-applied on top. Version bumped: Runtime/Client `AssemblyInfo.cs` now report
  `3.10.2.920`, matching the official release build number (AppVeyor CI injected `version: '3.10.2.{build}'`
  which shipped as build 920). `Configuration` stays `1.0.0.0` (the patcher's "already patched" heuristic).
- Upstream 3.10.2 refactors absorbed into the fork:

  `RemoteSessionDetector` now takes `IIntegrityModule` + logger office Remote session detection
  than fork's forced `false` remains; `IntegrityModule` merged the new `Native` P/Invoke wrapper (incl.
  new `IsRemoteSession()` and `TryVerifyRuntimeIntegrity()` added upstream, with what the fork disabled
  (VM detection, app/browser exam key override via `Documents\rexnjordy\SEBPatch\bek.txt`, forced
  `isValid = true` for code signature/session integrity flags); `IntegrityResponsibility` became
  coordinator-aware (3.10.2); `CompositionRoot` dropped the fork's removed monitors/shell/sentinel
- `DataValues.cs` default browser settings re-applied permissively (`AllowDeveloperConsole`, `ShowToolbar`,
  `ShowHomeButton`, `AllowUploads`, `AllowPrint`, custom download location, `UrlPolicy.Always`, forward/backward
  navigation, etc. to `true`), the 3.10.2 additions (`mstsc.exe`, `ToDesk.exe`) were included in the
  commented-out default blacklist.
 `patch-seb\Variables.cs` `SupportedSEB` -> `3.10.2.920`.
- Builds: Runtime+Client x64/x86 clean (0 errors, 0 warnings); payload refreshed from
  `build-inspection-vs\{x64,x86}`; all 12 embedded resources re-hash-verified; binary identity scan
  (ASCII + UTF-16) over patch-seb, payload and patches: 0 hits for original author identity.

## 10. Hotfix: startup crash (AccessViolationException) in `TryVerifyRuntimeIntegrity`
- Symptom: patched SEB 3.10.2.920 stuck on the splash screen, then exited. WER/.NET event log showed
  `System.AccessViolationException` in `Logger.Error` <- `IntegrityModule.TryVerifyRuntimeIntegrity` <-
  `Runtime.Operations.Bootstrap.ApplicationIntegrityOperation.VerifyRuntimeIntegrity`, raised while
  serialising the exception after `Native.VerifyRuntimeIntegrity()` (P/Invoke into official
  `seb_x64.dll`) ran its anti-tamper check against the patched binaries in
  `C:\Program Files\SafeExamBrowser\Application\`. Crash only reproduces when the native DLL is
  present (installed copy); from the bare build output the call merely throws `DllNotFoundException`.
- Root cause: section 9 neutralised the 3.10.1-era checks but missed the new runtime integrity check.
  `TryVerifyRuntimeIntegrity` is invoked from three places: Runtime bootstrap
  (`ApplicationIntegrityOperation`), Runtime 5-second integrity monitor (`Runtime.Responsibilities.
  IntegrityResponsibility`) and Client session monitor (`Client.Responsibilities.
  IntegrityResponsibility`) - fixing the single `IntegrityModule` implementation covers all three.
- Fix: `TryVerifyRuntimeIntegrity` now skips `Native.VerifyRuntimeIntegrity()` (commented out) and
  forces `isValid = true`, matching the existing `TryVerifyCodeSignature` pattern. Remaining native
  callers are safe: `IsRemoteSession` is not reached (fork forces `RemoteSessionDetector` to `false`),
  `TryCalculateAppSignatureKey`/`TryCalculateBrowserExamKey` only run for server/exam configurations
  (browser exam key has the `bek.txt` override).
- Verification: with the official `seb_x64.dll` copied next to the test build (faithful reproduction),
  `build-inspection-vs\x64\SafeExamBrowser.exe` started, logged `Runtime integrity successfully
  verified.` + `Application successfully initialized.`, spawned and authenticated the client, and ran
  for 30+ s with zero WER/.NET error events. Non-kiosk behaviours intact (remote session/VM "not
  detected", kiosk mode disabled). Payloads re-embedded into patch-seb, 12/12 hash-verified,
  identity re-scan 0 hits.

## 11. Cloud-powered patcher (download, auto-update, USB portable mode, stability)
- SEB taskbar is now always on top: `Windows\Taskbar.xaml.cs` sets `Topmost = true` on creation and
  re-asserts `SetWindowPos(HWND_TOPMOST)` every 2 seconds (and on `Loaded`), so no other window
  (including the real Windows taskbar group) permanently covers it.
- Stable shutdown: `BrowserApplication.FinalizeCache()` / `FinalizeDownAndUploadDirectory()` now retry
  directory deletion up to 10x at 500 ms intervals and downgrade the failure to a WARN. Previously,
  any abrupt exit (or a shutdown racing the still-alive CEF subprocesses) logged an ERROR because
  `first_party_sets.db` was locked. As a consequence, `SafeExamBrowser.Browser.dll` is now fork-
  modified and shipped as a 7th payload file (both architectures; 14 embedded payload resources).
- Patcher engine (`patch-seb\PatchEngine.cs`):
  - Stopping SEB before writing payloads (was: File.Delete failed while SEB was running - a frequent
    "bug"), killing `SafeExamBrowser`, `SafeExamBrowser.Client` and `SafeExamBrowser.Browser`.
  - SHA-256 verification of every payload file after download AND after writing (with up to 5 retries
    per file for locked directories).
  - Thread-safe `AddLog` in both patcher forms (previously raw TextBox access from worker threads).
- Cloud payloads: the patcher no longer relies solely on its embedded payloads.
  `PayloadProvider` downloads `patch-seb/manifest.json` (supportedSEB/payloadVersion + sha256 + size
  per file per arch) from
  `https://raw.githubusercontent.com/Pocimin/skidded-seb-patch/main/patch-seb/manifest.json`,
  then each payload file, verifying SHA-256 against the manifest. If GitHub is unreachable or a hash
  mismatches, it falls back to the embedded payloads (offline USB use). `gen-manifest.ps1`
  regenerates the manifest whenever the payloads change.
- Auto-update: on startup, if the installed SEB is already patched, the patcher compares the hashes of
  all 7 installed payload files against the payload set and silently updates outdated files in the
  background (closing a running SEB first); if everything matches it logs "already up to date".
- USB portable mode (`Form1`): a flash drive must contain `patch-seb.exe`. Windows will not
  auto-execute it (no autorun since Win7), so one double-click is required. Portable mode then:
  1. backs up the current SEB files to `\<USB>\sebpatch_backup\` (with `state.json`),
  2. kills running SEB processes, writes the payloads (cloud-first),
  3. spawns `patch-seb.exe --watch "<install>|<backup>"` (hidden, loads the backups into memory),
  and when the backup directory becomes unreachable (USB unplugged) the watcher stops SEB processes,
  restores the original files (60 x 500 ms retries per file) and exits; the log is
  `%TEMP%\sebpatch_watcher.log`. The GUI can be closed; the watcher spans the process lifetime.
- Headless CLI (for automation/testing): `--deploy "<installDir>" [--cloud-off] [--backup "<dir>"]`,
  `--restore "<installDir>|<backupDir>"`, `--watch "<installDir>|<backupDir>"`, exit codes
  0/2/3/4. Verified headless: stale detection (corrupted Monitoring.dll detected), embedded fallback,
  restore hash-match and the full unplug-restore cycle (7/7 files).
- Payload build: 7 payload projects per arch (Runtime, Client, Configuration, Monitoring, Browser,
  UserInterface.Desktop, UserInterface.Mobile); manifest regenerated; 14/14 embedded resources
  hash-verified; identity scan (ASCII + UTF-16) over patcher + payloads: 0 hits for original author
  identity.

## 12. Version routing + hardening for machines with a different SEB version
- `Variables.VersionBranches` maps known SEB versions to GitHub payload branches:
  `3.10.2.920 -> main`, `3.10.1.864 -> 3.10.1`. `PayloadProvider` now takes the machine's detected
  version, resolves the branch and downloads THAT branch's `manifest.json` + payloads (cloud-only
  for non-main versions - the embedded fallback is only valid for the patcher's own build, so an
  offline 3.10.1 machine is refused cleanly instead of half-patched).
- A `3.10.1` branch manifest (`supportedSEB 3.10.1.864`, 6 files per arch - the original payload
  set, no Browser.dll) was generated from that branch's own Resources and pushed
  (`f182bcd`). `gen-manifest.ps1` takes `-SupportedSEB`.
- Unknown SEB versions (post-3.10.2, pre-3.10.1, forks): the patcher refuses to patch at all
  ("nothing will be touched"), both in the GUI and portable mode - mixed-version payload islands
  are not a thing we risk. The USB unplug-restore stays as the second safety net.
- The patcher detects the machine's SEB version via the exe `FileVersion`, then `ProductVersion`
  (official exes historically lack the build number in ProductVersion, patched ones have it -
  same heuristic as original SEBPatch, now version-table driven).
- Watcher/restore are now backup-dir driven (they restore whatever payload files are present in
  `sebpatch_backup\`, skipping `state.json`/`.backup` files), so 3.10.1 targets (6 files) and
  3.10.2 targets (7 files) restore correctly from one code path. Verified live: `--deploy
  <dir> --version 3.10.1.864` downloads 6 payloads from the `3.10.1` branch (SHA-verified), and
  the unplug cycle restores 7/7 for current builds.
- Note: testing exposed that a portable run under a non-elevated shell can get its hidden watcher
  spawn rejected by UAC ("canceled by the user"); under a real elevated patcher (the normal case,
  `requireAdministrator`) the child inherits elevation and no extra prompt appears. If no watcher
  could be spawned, keep the patcher window open until you are ready to unplug.

## 13. Legacy SEB version support (skidded payload sets)
- SEBPatch (vichingo455) shipped a patch per SEB version; the latest of each was extracted from the
  release patchers and published as cloud payload sets on this repo's `main` branch under
  `patch-seb/versions/<SEBVersion>/Resources/{x64,x86}` + a per-version `manifest.json`:
  - `3.8.0.742` (from SEBPatch v1.4.1): 7 files per arch (incl. `WindowsApi.dll`,
    `UserInterface.Shared.dll`, no `Mobile`)
  - `3.9.0.787` (from SEBPatch v1.6.0.1): 6 files per arch
  - `3.10.0.826` (from SEBPatch v1.8): 6 files per arch
  Plus the previously rebuilt sets for `3.10.1.864` (branch `3.10.1`) and `3.10.2.920` (`main`).
  Directory layout mode is resolved by `Variables.ResolveSource`; unknown versions are refused
  before anything is written. Verified live via `--deploy --version <v>` for all three legacy sets
  (6/6/7 files SHA-verified from GitHub).
- **Identity caveat:** the legacy payload sets come from the original author's pre-fork builds, so
  their binaries still contain the original-author branding ("Vichingo455"). Everything on
  `3.10.1.864` and newer is fork-built (rebranded, 0 identity hits). If a legacy machine must stay
  unnoticed inside the rebrand, a fresh forked build for that version is the only clean fix.
- Tested end-to-end on a real machine with a real USB drive (elevated patcher): portable mode
  backed up the current installation to the stick, applied the latest `main` payloads, the hidden
  watcher restored all 7 files byte-identically after the drive's backup directory disappeared,
  then exited. Note the `E:\sebpatch_backup` folder must remain reachable; losing only the folder
  (renaming it works too) is enough to trigger the restore because the watcher has the bytes in
  RAM.
- `.gitignore` note: the repo's build-output ignores (`x64/`, `x86/`) also match the per-version
  payload folders, so committing them requires `git add -f patch-seb/versions` (or adding a
  negation rule) - keep that in mind for future versions.

## 14. VPS-first payload hosting + license-gated patcher
- Payload/manifest sources are now tried VPS-first, GitHub second (`PayloadProvider` iterates
  two candidate bases). `Variables.VpsBase` defaults to `http://20.188.120.231:8095` and mirrors
  the repo layout: `/patch-seb/manifest.json`, `/patch-seb/Resources/{x64,x86}/`,
  `/patch-seb/versions/<SEB>/...`, and a `/3.10.1/` scope for the 3.10.1 branch. This lets the
  repo go private without breaking the patcher's cloud path (the GitHub base simply becomes the
  secondary/fallback - anonymous raw 404s once private). Embedded payloads remain the last fallback
  for the patcher's own build (3.10.2.920).
- License-gated flavor (separate build, `patch-seb-keyed.exe` via `Keyed` csproj property →
  `DefineConstants; LICENSED`, out `bin\Release-keyed\`; requires Administrator like the free one):
  - HWID = SHA-256 of `HKLM\SOFTWARE\Microsoft\Cryptography\MachineGuid`, fallback
    `machine\user`. Stable per machine.
  - Before ANY patching: prompts for a license key and POSTs
    `{key, hwid}` to `http://20.188.120.231:8095/api/activate`; server is the single source of
    truth (ok / invalid key / hwid mismatch / expired come back from the server, no local
    key/expiry logic). A `--key <key>` CLI arg activates silently (for headless/automation use).
    HTTP non-200 bodies (`{"ok":false,"reason":"..."}`, e.g. 403) are parsed so the real server
    reason is shown instead of a generic network error.
  - On a successful activate the server's `expiresAt` is stored in `.seb_patch_state` next to the
    patcher. On every subsequent run, if now >= expiry the patcher deletes/restores the patched
    SEB payload files (side `.backup` files when present), clears the state and exits (self-purge,
    exit code 7).
  - Headless self-test `--lic-self-test <outfile>` (LICENSED build only) writes a JSON report
    exercising HWID, activate, state, expiry + purge. Verified against the live server (invalid
    key -> "invalid key"), a local stub (ok:true -> state saved -> expired -> purged), stable HWID.
  - A `NoManifest` csproj property plus `app.asinvoker.manifest` produce a non-elevated test
    variant (`bin\Release-keyed-test\patch-seb-keyed-test.exe`) used for automated local tests
    only; the user-facing builds keep `requireAdministrator`.

## 15. Port to SEB 3.10.3.960 + payload refresh
- Upstream delta `v3.10.2` -> `v3.10.3` (105 files, +3177/-2364) applied with `git apply --3way` on top of the
  3.10.2 fork. Three files conflicted and were resolved by hand:
  - `SafeExamBrowser.Configuration/ConfigurationData/DataValues.cs` â€” kept the permissive defaults and added
    the new `settings.Keyboard.AllowInjected = true` (upstream defaults it to false).
  - `SafeExamBrowser.Configuration/Integrity/IntegrityModule.cs` â€” `TryVerifyApplicationIntegrity` keeps
    `isValid = true` (upstream renamed `VerifyCodeSignature` to `VerifyApplicationIntegrity`), and the new
    `TryVerifyRuntimeIntegrity` (upstream split it into `VerifyRuntimeBehavior` + `VerifyRuntimeComponents`)
    now returns `violations = RuntimeIntegrityViolation.None` without calling the native module.
  - `SafeExamBrowser.Monitoring/Applications/ApplicationMonitor.cs` â€” the fork's removal of
    `MonitorProcesses`/`MonitorWindows` is kept; only the upstream cosmetic additions were dropped.
- `KeyboardInterceptor.cs`: 3.10.3 gates injected input behind `settings.AllowInjected`, a field the fork's
  constructor no longer holds. The check is dropped â€” injected input is never blocked in this build.
- Version bumped to `3.10.3.960` in `Runtime`/`Client` `AssemblyInfo.cs` (matches the official release build
  number from `SEB_3.10.3.960_SetupBundle.exe`). `Configuration` stays `1.0.0.0` for the patcher heuristic.
- Payloads rebuilt from this tree: `SafeExamBrowser.sln /p:Configuration=Release /p:Platform={x64,x86}`,
  7 files per architecture, `patch-seb/manifest.json` regenerated with `-SupportedSEB 3.10.3.960`.
- The 3.10.2 payload set moved to `patch-seb/versions/3.10.2.920/` so machines still on 3.10.2 keep working;
  `Variables.VersionDirs` gained the `3.10.2.920` entry and `VersionBranches` now maps `3.10.3.960 -> main`.

## 16. Payload/license host, VPS-first
- `Variables.VpsBase` is now overridable with the `SEBPATCH_VPS` environment variable, so a build can be
  repointed at a mirror or a staging host without recompiling.
- `patch-seb/server/server.mjs` â€” dependency-free Node service that serves the payload tree and implements
  `POST /api/activate` (`{key, hwid}` -> `{ok, expiresAt}` / `{ok:false, reason}`), with HWID binding on
  first activation, revocation, per-IP rate limiting and an access log. `--mint`, `--list`, `--revoke` CLI.
- `patch-seb/server/setup.ps1` installs it as a SYSTEM scheduled task at startup and opens TCP/8095;
  `restart.ps1` recycles it. `admin.cmd` is the quoting-safe wrapper for the CLI on Windows.
- Verified end-to-end from a client machine: manifest + all six payload sets (3.10.3.960, 3.10.2.920,
  3.10.1.864, 3.10.0.826, 3.9.0.787, 3.8.0.742 â€” 78 files) download over the host and hash-match their
  manifests; activate/replay/hwid-mismatch/invalid-key paths behave as specified.

## 17. macOS patcher (`seb-mac-patch/`)
- macOS SEB is a signed, notarised bundle, so it cannot be rebuilt from source without Xcode plus the
  closed-source security modules. The patcher instead injects a runtime tweak:
  `seb-mac-patch/SEBUnlock.m` is compiled to `SEBUnlock.dylib` on the target Mac, copied into
  `Contents/Frameworks`, injected through `LSEnvironment.DYLD_INSERT_LIBRARIES`, and the bundle is
  re-signed ad-hoc with `com.apple.security.cs.disable-library-validation`.
- Hooks (names from the open source `Classes/SEBController.m`): `startKioskMode`,
  `startKioskModeThirdPartyAppsAllowed:overrideShowMenuBar:`, `switchKioskModeAppsAllowed:overrideShowMenuBar:`,
  `changeWindowLevels:`, `regainActiveStatus:`, `openLockdownWindows`, `openLockdownWindowsQuitOnly:`,
  `applicationShouldTerminate:` (SEBController and AppDelegate) and `-[NSApplication setPresentationOptions:]`.
  Presentation options are forced to `NSApplicationPresentationDefault`; every window is dropped to
  `NSNormalWindowLevel`; SEB no longer steals focus back or opens lockdown windows; quit always returns
  `NSTerminateNow`.
- `seb-mac-patch/install.sh` is the one-command installer; it backs the bundle up to
  `<app>.sebunlock-orig`, compiles, injects, re-signs, clears quarantine, and `--uninstall` restores the
  original bundle byte for byte.
