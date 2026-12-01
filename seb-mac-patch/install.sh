#!/bin/bash
# SEBUnlock installer — patches an installed Safe Exam Browser.app on macOS so it
# behaves like a normal desktop browser. Self-contained: the tweak source ships
# inside this script, so it works from any mirror.
#
#   curl -fsSL <host>/seb-mac/install.sh | sudo bash
#   curl -fsSL <host>/seb-mac/install.sh | sudo bash -s -- --uninstall
#
# What it changes inside the bundle:
#   Contents/Frameworks/SEBUnlock.dylib      (new)
#   Contents/Info.plist                      (LSEnvironment.DYLD_INSERT_LIBRARIES)
#   code signature                           (re-signed ad-hoc, entitlements below)
# and nothing else. The original bundle is kept as <app>.sebunlock-orig on first run.

set -euo pipefail

DYLIB_NAME="SEBUnlock.dylib"

say()  { printf '\033[1;32m==>\033[0m %s\n' "$*"; }
warn() { printf '\033[1;33m[!]\033[0m %s\n' "$*"; }
die()  { printf '\033[1;31m[x]\033[0m %s\n' "$*" >&2; exit 1; }

[ "$(uname -s)" = "Darwin" ] || die "this patcher is for macOS only"

APP=""
ACTION="install"

while [ $# -gt 0 ]; do
	case "$1" in
		--uninstall) ACTION="uninstall" ;;
		--app) shift; APP="${1:-}" ;;
		-h|--help)
			sed -n '2,14p' "$0" 2>/dev/null || true
			exit 0
			;;
		*) die "unknown argument: $1" ;;
	esac
	shift
done

if [ -z "$APP" ]; then
	for candidate in \
		"/Applications/Safe Exam Browser.app" \
		"/Applications/SafeExamBrowser.app" \
		"$HOME/Applications/Safe Exam Browser.app" \
		"$HOME/Applications/SafeExamBrowser.app"
	do
		if [ -d "$candidate" ]; then APP="$candidate"; break; fi
	done
fi

[ -n "$APP" ] && [ -d "$APP" ] || die "Safe Exam Browser.app not found (pass --app /path/to/Safe Exam Browser.app)"
APP="${APP%/}"

PLIST="$APP/Contents/Info.plist"
FRAMEWORKS="$APP/Contents/Frameworks"
BACKUP="${APP}.sebunlock-orig"

[ -f "$PLIST" ] || die "bundle looks wrong: missing $PLIST"

# The executable name is whatever the bundle says it is (SEB's macOS target is
# productName = SEB, older builds shipped SafeExamBrowser). Never assume.
EXE_NAME="$(/usr/libexec/PlistBuddy -c "Print :CFBundleExecutable" "$PLIST" 2>/dev/null || true)"
[ -n "$EXE_NAME" ] || EXE_NAME="$(ls -1 "$APP/Contents/MacOS" 2>/dev/null | head -n 1)"
APP_EXE="$APP/Contents/MacOS/$EXE_NAME"
TARGET_DYLIB="$FRAMEWORKS/$DYLIB_NAME"

# ---------------------------------------------------------------- uninstall

if [ "$ACTION" = "uninstall" ]; then
	say "restoring $APP"

	if [ -d "$BACKUP" ]; then
		rm -rf "$APP"
		mv "$BACKUP" "$APP"
		xattr -dr com.apple.quarantine "$APP" 2>/dev/null || true
		say "restored from backup"
	else
		warn "no backup found at $BACKUP — removing injection only"

		rm -f "$TARGET_DYLIB"
		/usr/libexec/PlistBuddy -c "Delete :LSEnvironment" "$PLIST" 2>/dev/null || true
		codesign --force --deep --sign - "$APP" >/dev/null 2>&1 || warn "re-sign failed"
	fi

	pkill -f "Contents/MacOS/$EXE_NAME" 2>/dev/null || true
	say "done"
	exit 0
fi

# ------------------------------------------------------------------ install

[ "$(id -u)" = "0" ] || die "run as root (curl -fsSL <host>/seb-mac/install.sh | sudo bash)"
pkill -f "Contents/MacOS/$EXE_NAME" 2>/dev/null || true
sleep 1

say "target: $APP"
say "executable: $EXE_NAME"

[ -f "$APP_EXE" ] || die "bundle looks wrong: missing $APP_EXE"
[ -x "$APP_EXE" ] || die "$APP_EXE is not executable"

BUNDLE_ID="$(/usr/libexec/PlistBuddy -c "Print :CFBundleIdentifier" "$PLIST" 2>/dev/null || echo unknown)"
SEB_VERSION="$(/usr/libexec/PlistBuddy -c "Print :CFBundleShortVersionString" "$PLIST" 2>/dev/null || echo unknown)"
say "bundle: $BUNDLE_ID  version: $SEB_VERSION"

case "$BUNDLE_ID" in
	org.safeexambrowser.*) ;;
	*) warn "bundle id does not look like SEB — continuing anyway" ;;
esac

if [ ! -d "$FRAMEWORKS" ]; then
	mkdir -p "$FRAMEWORKS"
fi

command -v clang >/dev/null 2>&1 || die "clang missing — run 'xcode-select --install' once, then re-run this"
command -v codesign >/dev/null 2>&1 || die "codesign missing"

if [ ! -d "$BACKUP" ]; then
	say "backing up bundle -> $BACKUP"
	cp -a "$APP" "$BACKUP"
else
	say "backup already present ($BACKUP)"
fi

WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT

read -r -d '' SEB_SOURCE <<'SEBSRC' || true
// SEBUnlock — runtime tweak for Safe Exam Browser (macOS).
//
// Loaded via DYLD_INSERT_LIBRARIES from the app's LSEnvironment. It does not modify
// any file inside the bundle except by being present as a dylib; the installer
// re-signs ad-hoc afterwards so the loader accepts it.
//
// Hook surface (all names taken from the open source tree, Classes/SEBController.m):
//   -[SEBController startKioskMode]
//   -[SEBController startKioskModeThirdPartyAppsAllowed:overrideShowMenuBar:]
//   -[SEBController switchKioskModeAppsAllowed:overrideShowMenuBar:]
//   -[SEBController changeWindowLevels:]
//   -[SEBController regainActiveStatus:]
//   -[SEBController openLockdownWindows]
//   -[SEBController openLockdownWindowsQuitOnly:]
//   -[SEBController applicationShouldTerminate:]
//   -[NSApplication setPresentationOptions:]
//
// Everything degrades silently: a selector that is not present in the shipped binary
// is skipped, the rest still applies.

#import <Cocoa/Cocoa.h>
#import <objc/runtime.h>

#define SEB_LOG(fmt, ...) do { \
	NSString *line = [NSString stringWithFormat:@"[sebunlock] " fmt "\n", ##__VA_ARGS__]; \
	FILE *fp = fopen("/tmp/sebunlock.log", "a"); \
	if (fp) { fputs(line.UTF8String, fp); fclose(fp); } \
} while (0)

static IMP gOriginalSetPresentationOptions = NULL;
static __weak NSApplication *gApp = nil;

#pragma mark - helpers

static void SEBSwap(Class cls, SEL sel, IMP imp)
{
	if (cls == Nil) {
		return;
	}

	Method method = class_getInstanceMethod(cls, sel);

	if (method == NULL) {
		SEB_LOG(@"skip %@ (missing)", NSStringFromSelector(sel));
		return;
	}

	class_replaceMethod(cls, sel, imp, method_getTypeEncoding(method));
	SEB_LOG(@"hooked %@.%@", NSStringFromClass(cls), NSStringFromSelector(sel));
}

static void SEBApplyUnrestrictedPresentation(void)
{
	dispatch_async(dispatch_get_main_queue(), ^{
		NSApplication *app = gApp ?: NSApp;

		if (app == nil) {
			return;
		}

		// HideDock is kept: the dock overlay is more annoying than useful while SEB
		// owns the screen, but nothing else is pinned down.
		NSApplicationPresentationOptions options = NSApplicationPresentationDefault;

		if (gOriginalSetPresentationOptions) {
			((void (*)(id, SEL, NSApplicationPresentationOptions))gOriginalSetPresentationOptions)(app, @selector(setPresentationOptions:), options);
		} else {
			[app setPresentationOptions:options];
		}

		for (NSWindow *window in app.windows) {
			if (window.level != NSNormalWindowLevel) {
				window.level = NSNormalWindowLevel;
			}
		}

		[app activateIgnoringOtherApps:YES];
	});
}

#pragma mark - hooks

static void SEBStartKioskMode(id self, SEL _cmd)
{
	SEB_LOG(@"startKioskMode intercepted");
	SEBApplyUnrestrictedPresentation();
}

static void SEBStartKioskModeAllowed(id self, SEL _cmd, BOOL allowApps, BOOL overrideMenuBar)
{
	SEB_LOG(@"startKioskModeThirdPartyAppsAllowed: %d intercepted", allowApps);
	SEBApplyUnrestrictedPresentation();
}

static void SEBSwitchKioskMode(id self, SEL _cmd, BOOL allowApps, BOOL overrideMenuBar)
{
	SEB_LOG(@"switchKioskModeAppsAllowed: intercepted");
	SEBApplyUnrestrictedPresentation();
}

static void SEBChangeWindowLevels(id self, SEL _cmd, BOOL allowApps)
{
	SEB_LOG(@"changeWindowLevels: intercepted");

	for (NSWindow *window in [NSApp windows]) {
		window.level = NSNormalWindowLevel;
	}
}

static void SEBRegainActiveStatus(id self, SEL _cmd, NSNotification *notification)
{
	SEB_LOG(@"regainActiveStatus: swallowed (%@)", notification.name);
}

static void SEBOpenLockdownWindows(id self, SEL _cmd)
{
	SEB_LOG(@"openLockdownWindows swallowed");
}

static void SEBOpenLockdownWindowsQuitOnly(id self, SEL _cmd, BOOL quitOnly)
{
	SEB_LOG(@"openLockdownWindowsQuitOnly: swallowed");
}

static NSApplicationTerminateReply SEBShouldTerminate(id self, SEL _cmd, NSApplication *sender)
{
	SEB_LOG(@"applicationShouldTerminate: -> NSTerminateNow");

	return NSTerminateNow;
}

static void SEBSetPresentationOptions(id self, SEL _cmd, NSApplicationPresentationOptions options)
{
	if (gOriginalSetPresentationOptions) {
		((void (*)(id, SEL, NSApplicationPresentationOptions))gOriginalSetPresentationOptions)(self, _cmd, NSApplicationPresentationDefault);
	}
}

#pragma mark - entry

__attribute__((constructor))
static void SEBUnlockInit(void)
{
	@autoreleasepool {
		SEB_LOG(@"loaded into %@", [[NSBundle mainBundle] bundleIdentifier]);

		Class appClass = objc_getClass("NSApplication");
		Method setPres = class_getInstanceMethod(appClass, @selector(setPresentationOptions:));

		if (setPres) {
			gOriginalSetPresentationOptions = method_getImplementation(setPres);
		}

		SEBSwap(objc_getClass("NSApplication"), @selector(setPresentationOptions:), (IMP)SEBSetPresentationOptions);

		Class controller = objc_getClass("SEBController");

		SEBSwap(controller, @selector(startKioskMode), (IMP)SEBStartKioskMode);
		SEBSwap(controller, @selector(startKioskModeThirdPartyAppsAllowed:overrideShowMenuBar:), (IMP)SEBStartKioskModeAllowed);
		SEBSwap(controller, @selector(switchKioskModeAppsAllowed:overrideShowMenuBar:), (IMP)SEBSwitchKioskMode);
		SEBSwap(controller, @selector(changeWindowLevels:), (IMP)SEBChangeWindowLevels);
		SEBSwap(controller, @selector(regainActiveStatus:), (IMP)SEBRegainActiveStatus);
		SEBSwap(controller, @selector(openLockdownWindows), (IMP)SEBOpenLockdownWindows);
		SEBSwap(controller, @selector(openLockdownWindowsQuitOnly:), (IMP)SEBOpenLockdownWindowsQuitOnly);
		SEBSwap(controller, @selector(applicationShouldTerminate:), (IMP)SEBShouldTerminate);
		SEBSwap(objc_getClass("AppDelegate"), @selector(applicationShouldTerminate:), (IMP)SEBShouldTerminate);

		[[NSNotificationCenter defaultCenter] addObserverForName:NSApplicationDidFinishLaunchingNotification
														  object:nil
														   queue:[NSOperationQueue mainQueue]
													  usingBlock:^(NSNotification *note) {
			gApp = NSApp;
			[NSNotificationCenter.defaultCenter addObserverForName:NSApplicationDidBecomeActiveNotification
															object:nil
															 queue:[NSOperationQueue mainQueue]
														usingBlock:^(NSNotification *note) { SEBApplyUnrestrictedPresentation(); }];
			SEBApplyUnrestrictedPresentation();
		}];
	}
}
SEBSRC

printf '%s\n' "$SEB_SOURCE" > "$WORK/SEBUnlock.m"

ARCH="$(uname -m)"
say "compiling dylib for $ARCH"
clang -dynamiclib \
	-arch "$ARCH" \
	-fobjc-arc \
	-framework Cocoa \
	-framework Foundation \
	-O2 \
	-o "$WORK/$DYLIB_NAME" \
	"$WORK/SEBUnlock.m" \
	|| die "clang failed"

codesign --force --sign - "$WORK/$DYLIB_NAME" >/dev/null 2>&1 || true
cp "$WORK/$DYLIB_NAME" "$TARGET_DYLIB"

# Entitlements: allow the injected dylib and the dyld env var under hardened runtime
cat > "$WORK/entitlements.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
	<key>com.apple.security.cs.disable-library-validation</key>
	<true/>
	<key>com.apple.security.cs.allow-dyld-environment-variables</key>
	<true/>
	<key>com.apple.security.cs.allow-unsigned-executable-memory</key>
	<true/>
	<key>com.apple.security.cs.debugger</key>
	<true/>
</dict>
</plist>
PLIST

say "patching Info.plist"
/usr/libexec/PlistBuddy -c "Delete :LSEnvironment" "$PLIST" >/dev/null 2>&1 || true
/usr/libexec/PlistBuddy -c "Add :LSEnvironment dict" "$PLIST"
/usr/libexec/PlistBuddy -c "Add :LSEnvironment:DYLD_INSERT_LIBRARIES string @executable_path/../Frameworks/$DYLIB_NAME" "$PLIST"
/usr/libexec/PlistBuddy -c "Add :LSEnvironment:SEB_UNLOCKED string 1" "$PLIST"

say "re-signing (ad-hoc)"
codesign --force --deep --options runtime --entitlements "$WORK/entitlements.plist" --sign - "$APP" \
	|| die "codesign failed — original bundle preserved at $BACKUP"

xattr -dr com.apple.quarantine "$APP" 2>/dev/null || true

if codesign --verify --deep --strict "$APP" 2>/dev/null; then
	say "signature OK"
else
	warn "codesign --verify reported problems (the app usually still runs)"
fi

rm -f /tmp/sebunlock.log
say "installed"
echo
echo "  open \"$APP\""
echo "  log:  /tmp/sebunlock.log"
echo "  undo: re-run this script with --uninstall"
echo
warn "If macOS says the app is damaged: sudo xattr -dr com.apple.quarantine \"$APP\""
