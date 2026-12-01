# seb-mac-patch

Runtime patch for Safe Exam Browser on macOS. Same idea as the Windows fork: SEB keeps working,
it just stops being a kiosk.

macOS SEB is a signed, notarised bundle and the shipped binary contains closed-source security
modules that are not in the open source tree, so it cannot be rebuilt here. Instead the installer
compiles a small Objective-C tweak on the target Mac, injects it through
`LSEnvironment.DYLD_INSERT_LIBRARIES`, and re-signs the bundle ad-hoc with the entitlements that
allow that injection.

## Install

```bash
curl -fsSL https://builder-arbor-estate-couple.trycloudflare.com/seb-mac/install.sh | sudo bash
```

(That URL is the Cloudflare quick tunnel currently pointed at the payload host. Once
`patch.nznt.store` is wired to a named tunnel, `https://nznt.store/seb-mac/install.sh` works the same.)

The script is self-contained: the tweak source is embedded, so any mirror works.

It:

1. finds `SafeExamBrowser.app` (or takes `--app /path/to/SafeExamBrowser.app`),
2. backs the bundle up to `SafeExamBrowser.app.sebunlock-orig` (once),
3. compiles `SEBUnlock.dylib` with the local toolchain (`xcode-select --install` once if clang is missing),
4. drops it in `Contents/Frameworks/` and adds `LSEnvironment.DYLD_INSERT_LIBRARIES`,
5. re-signs ad-hoc with `disable-library-validation` + `allow-dyld-environment-variables`,
6. clears the quarantine attribute.

## Uninstall

```bash
curl -fsSL http://100.82.81.106:8095/seb-mac/install.sh | sudo bash -s -- --uninstall
```

Restores the original bundle from the backup.

## What the tweak does

`SEBUnlock.m` hooks, by selector, at load time:

| Selector | Effect |
|---|---|
| `-[SEBController startKioskMode]` | no kiosk presentation |
| `-[SEBController startKioskModeThirdPartyAppsAllowed:overrideShowMenuBar:]` | same |
| `-[SEBController switchKioskModeAppsAllowed:overrideShowMenuBar:]` | same |
| `-[SEBController changeWindowLevels:]` | all windows to `NSNormalWindowLevel` |
| `-[SEBController regainActiveStatus:]` | SEB stops stealing focus back |
| `-[SEBController openLockdownWindows]` / `...QuitOnly:` | lockdown windows never open |
| `-[SEBController applicationShouldTerminate:]` | `Cmd+Q` works |
| `-[AppDelegate applicationShouldTerminate:]` | same |
| `-[NSApplication setPresentationOptions:]` | forced to `NSApplicationPresentationDefault` |

Selector names come from the open source `Classes/SEBController.m`. Missing selectors are skipped,
the rest still applies.

## Notes

- Re-signing means the bundle no longer matches the vendor signature. Anything that verifies SEB's
  own signature (e.g. SEBVerificator, server-side browser exam keys tied to the build) will notice.
- The tweak logs to `/tmp/sebunlock.log`.
- If macOS reports the app as damaged after install: `sudo xattr -dr com.apple.quarantine "/Applications/SafeExamBrowser.app"`.
