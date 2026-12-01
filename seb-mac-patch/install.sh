#!/bin/bash
# SEBUnlock installer — patches an installed Safe Exam Browser.app on macOS so it
# behaves like a normal desktop browser. Self-contained: the tweak source ships
# inside this script, so it works from any mirror.
#
#   curl -fsSL <host>/seb-mac/install.sh | sudo bash
#   curl -fsSL <host>/seb-mac/install.sh | sudo bash -s -- --uninstall
#
# Two modes:
#   in place   — modifies the real bundle (needs App Management permission for Terminal)
#   side copy  — builds "<name> (Unlocked).app" next to it, original untouched (default fallback)
#
# What it changes:
#   Contents/Frameworks/SEBUnlock.dylib      (new)
#   Contents/Info.plist                      (LSEnvironment.DYLD_INSERT_LIBRARIES)
#   code signature                           (re-signed ad-hoc, entitlements below)

set -euo pipefail

DYLIB_NAME="SEBUnlock.dylib"
MODE="auto"          # auto | inplace | sidecar

say()  { printf '\033[1;32m==>\033[0m %s\n' "$*"; }
warn() { printf '\033[1;33m[!]\033[0m %s\n' "$*"; }
die()  { printf '\033[1;31m[x]\033[0m %s\n' "$*" >&2; exit 1; }

[ "$(uname -s)" = "Darwin" ] || die "this patcher is for macOS only"

APP=""
ACTION="install"

while [ $# -gt 0 ]; do
	case "$1" in
		--uninstall) ACTION="uninstall" ;;
		--inplace) MODE="inplace" ;;
		--sidecar) MODE="sidecar" ;;
		--app) shift; APP="${1:-}" ;;
		-h|--help)
			sed -n '2,18p' "$0" 2>/dev/null || true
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

APP_DIR="$(dirname "$APP")"
APP_NAME="$(basename "$APP" .app)"
SIDE_APP="$APP_DIR/$APP_NAME (Unlocked).app"
BACKUP="$APP.sebunlock-orig"

PLIST="$APP/Contents/Info.plist"
[ -f "$PLIST" ] || die "bundle looks wrong: missing $PLIST"

EXE_NAME="$(/usr/libexec/PlistBuddy -c "Print :CFBundleExecutable" "$PLIST" 2>/dev/null || true)"
[ -n "$EXE_NAME" ] || EXE_NAME="$(ls -1 "$APP/Contents/MacOS" 2>/dev/null | head -n 1)"
BUNDLE_ID="$(/usr/libexec/PlistBuddy -c "Print :CFBundleIdentifier" "$PLIST" 2>/dev/null || echo unknown)"
SEB_VERSION="$(/usr/libexec/PlistBuddy -c "Print :CFBundleShortVersionString" "$PLIST" 2>/dev/null || echo unknown)"

# ---------------------------------------------------------------- uninstall

if [ "$ACTION" = "uninstall" ]; then
	say "uninstalling"

	if [ -d "$SIDE_APP" ]; then
		rm -rf "$SIDE_APP"
		say "removed $SIDE_APP"
	fi

	if [ -d "$BACKUP" ]; then
		if [ -f "$APP/Contents/Frameworks/$DYLIB_NAME" ]; then
			rm -rf "$APP"
			mv "$BACKUP" "$APP"
			say "restored original bundle from backup"
		else
			rm -rf "$BACKUP"
			say "original was untouched — dropped the stale backup"
		fi
	fi

	if [ -f "$APP/Contents/Frameworks/$DYLIB_NAME" ]; then
		rm -f "$APP/Contents/Frameworks/$DYLIB_NAME"
		/usr/libexec/PlistBuddy -c "Delete :LSEnvironment" "$PLIST" 2>/dev/null || true
		codesign --force --deep --sign - "$APP" >/dev/null 2>&1 || warn "re-sign failed (App Management permission?)"
		say "removed injection from the original bundle"
	fi

	xattr -dr com.apple.quarantine "$APP" 2>/dev/null || true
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
say "bundle: $BUNDLE_ID  version: $SEB_VERSION"

[ -f "$APP/Contents/MacOS/$EXE_NAME" ] || die "bundle looks wrong: missing Contents/MacOS/$EXE_NAME"

command -v clang >/dev/null 2>&1 || die "clang missing — run 'xcode-select --install' once, then re-run this"
command -v codesign >/dev/null 2>&1 || die "codesign missing"

# macOS 13+ App Management: root cannot modify another app's bundle without an explicit
# TCC grant. Probe for it instead of failing halfway through.
PROBE="$APP/Contents/.sebunlock-probe"
CAN_WRITE=1
if ! ( : > "$PROBE" ) 2>/dev/null; then
	CAN_WRITE=0
else
	rm -f "$PROBE"
fi

if [ "$CAN_WRITE" = "0" ] && [ "$MODE" = "inplace" ]; then
	die "no write access to $APP — grant App Management to your terminal (System Settings > Privacy & Security > App Management), or drop --inplace"
fi

if [ "$MODE" = "auto" ] && [ "$CAN_WRITE" = "0" ]; then
	warn "cannot modify the installed bundle (App Management blocks it) — building a separate copy instead"
	MODE="sidecar"
elif [ "$MODE" = "auto" ]; then
	MODE="inplace"
fi

# A previous aborted run may have left a full copy behind. If the original carries no
# injection, that copy is pure waste — reclaim the space.
if [ -d "$BACKUP" ] && [ ! -f "$APP/Contents/Frameworks/$DYLIB_NAME" ]; then
	say "removing stale backup from an earlier attempt: $BACKUP"
	rm -rf "$BACKUP"
fi

if [ "$MODE" = "sidecar" ]; then
	TARGET="$SIDE_APP"
	say "side copy: $TARGET"
	rm -rf "$TARGET"
	cp -a "$APP" "$TARGET" || die "copy failed"
	# The original may have been left half-patched by an older run: strip any injection.
	if [ -f "$APP/Contents/Frameworks/$DYLIB_NAME" ]; then
		warn "original bundle already carries an injection — leave it, the side copy is clean"
	fi
else
	TARGET="$APP"
	say "in place: $TARGET"
	if [ ! -d "$BACKUP" ]; then
		say "backing up bundle -> $BACKUP"
		cp -a "$APP" "$BACKUP" || die "backup failed"
	else
		say "backup already present ($BACKUP)"
	fi
fi

TARGET_PLIST="$TARGET/Contents/Info.plist"
TARGET_FRAMEWORKS="$TARGET/Contents/Frameworks"
TARGET_DYLIB="$TARGET_FRAMEWORKS/$DYLIB_NAME"

[ -d "$TARGET_FRAMEWORKS" ] || mkdir -p "$TARGET_FRAMEWORKS"

# Drop an inherited injection from the copy before adding our own.
/usr/libexec/PlistBuddy -c "Delete :LSEnvironment" "$TARGET_PLIST" >/dev/null 2>&1 || true

WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT

read -r -d '' SEB_SOURCE <<'SEBSRC' || true
// SEBUnlock — runtime tweak for Safe Exam Browser (macOS).
//
// Loaded via DYLD_INSERT_LIBRARIES from the app's LSEnvironment. Nothing inside the
// bundle changes except the presence of this dylib; the installer re-signs ad-hoc so
// the loader accepts it.
//
// Two layers:
//   1. Generic AppKit/libc interposition — version independent, works even when SEB's
//      own class names differ from the open source tree:
//        kill(2) / killpg(2)          -> other processes are never terminated
//        -[NSRunningApplication terminate|forceTerminate] -> same
//        -[NSApplication setPresentationOptions:]         -> kiosk presentation removed
//        -[NSWindow setSharingType:]                      -> windows stay capturable
//        -[NSApplication terminate:]                      -> always allowed
//   2. Targeted SEBController / AppDelegate selectors from the open source tree, used
//      when they exist. Missing ones are logged and skipped, never fatal.

#import <Cocoa/Cocoa.h>
#import <objc/runtime.h>
#import <sys/types.h>
#import <signal.h>
#import <mach-o/dyld.h>

#define SEB_LOG(fmt, ...) do { \
	NSString *line = [NSString stringWithFormat:@"[sebunlock] " fmt "\n", ##__VA_ARGS__]; \
	FILE *fp = fopen("/tmp/sebunlock.log", "a"); \
	if (fp) { fputs(line.UTF8String, fp); fclose(fp); } \
} while (0)

static IMP gOriginalSetPresentationOptions = NULL;
static IMP gOriginalSetSharingType = NULL;
static IMP gOriginalTerminate = NULL;

#pragma mark - interpose

static int SEBKill(pid_t pid, int sig)
{
	SEB_LOG(@"kill(%d, %d) blocked", (int)pid, sig);
	return 0;
}

static int SEBKillpg(pid_t pgrp, int sig)
{
	SEB_LOG(@"killpg(%d, %d) blocked", (int)pgrp, sig);
	return 0;
}

#define SEB_INTERPOSE(replacement, replacee) \
	__attribute__((used)) static struct { const void *replacement; const void *replacee; } \
	_interpose_##replacee __attribute__((section("__DATA,__interpose"))) = \
	{ (const void *)(unsigned long)&replacement, (const void *)(unsigned long)&replacee };

SEB_INTERPOSE(SEBKill, kill);
SEB_INTERPOSE(SEBKillpg, killpg);

#pragma mark - helpers

static void SEBSwap(Class cls, SEL sel, IMP imp, const char *label)
{
	if (cls == Nil) {
		SEB_LOG(@"skip %s (class missing)", label);
		return;
	}

	Method method = class_getInstanceMethod(cls, sel);

	if (method == NULL) {
		SEB_LOG(@"skip %s (selector missing)", label);
		return;
	}

	class_replaceMethod(cls, sel, imp, method_getTypeEncoding(method));
	SEB_LOG(@"hooked %s", label);
}

static void SEBSwapClass(Class cls, SEL sel, IMP imp, const char *label)
{
	if (cls == Nil) {
		return;
	}

	Method method = class_getClassMethod(cls, sel);

	if (method == NULL) {
		SEB_LOG(@"skip %s (class selector missing)", label);
		return;
	}

	class_replaceMethod(object_getClass((id)cls), sel, imp, method_getTypeEncoding(method));
	SEB_LOG(@"hooked %s", label);
}

static void SEBApplyUnrestrictedPresentation(void)
{
	dispatch_async(dispatch_get_main_queue(), ^{
		NSApplication *app = NSApp;

		if (app == nil) {
			return;
		}

		if (gOriginalSetPresentationOptions) {
			((void (*)(id, SEL, NSApplicationPresentationOptions))gOriginalSetPresentationOptions)(app, @selector(setPresentationOptions:), NSApplicationPresentationDefault);
		} else {
			[app setPresentationOptions:NSApplicationPresentationDefault];
		}
	});
}

#pragma mark - AppKit hooks

static void SEBSetPresentationOptions(id self, SEL _cmd, NSApplicationPresentationOptions options)
{
	if (gOriginalSetPresentationOptions) {
		((void (*)(id, SEL, NSApplicationPresentationOptions))gOriginalSetPresentationOptions)(self, _cmd, NSApplicationPresentationDefault);
	}
}

static void SEBSetSharingType(id self, SEL _cmd, NSWindowSharingType type)
{
	// Always capturable: screenshots, screen sharing, proctoring-independent recording.
	((void (*)(id, SEL, NSWindowSharingType))gOriginalSetSharingType)(self, _cmd, NSWindowSharingReadOnly);
}

static void SEBTerminate(id self, SEL _cmd, id sender)
{
	SEB_LOG(@"terminate: allowed");

	if (gOriginalTerminate) {
		((void (*)(id, SEL, id))gOriginalTerminate)(self, _cmd, sender);
	}
}

static BOOL SEBTerminateRunningApp(id self, SEL _cmd)
{
	SEB_LOG(@"-[NSRunningApplication terminate] blocked (%@)", [self bundleIdentifier]);
	return YES;
}

static BOOL SEBForceTerminateRunningApp(id self, SEL _cmd)
{
	SEB_LOG(@"-[NSRunningApplication forceTerminate] blocked (%@)", [self bundleIdentifier]);
	return YES;
}

#pragma mark - SEB hooks

static void SEBStartKioskMode(id self, SEL _cmd)
{
	SEB_LOG(@"startKioskMode intercepted");
	SEBApplyUnrestrictedPresentation();
}

static void SEBStartKioskModeAllowed(id self, SEL _cmd, BOOL allowApps, BOOL overrideMenuBar)
{
	SEB_LOG(@"startKioskModeThirdPartyAppsAllowed: intercepted");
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

#pragma mark - entry

__attribute__((constructor))
static void SEBUnlockInit(void)
{
	@autoreleasepool {
		SEB_LOG(@"=== loaded into %@ (%@)", [[NSBundle mainBundle] bundleIdentifier], [[NSBundle mainBundle] objectForInfoDictionaryKey:@"CFBundleShortVersionString"]);

		Class appClass = objc_getClass("NSApplication");
		Method setPres = class_getInstanceMethod(appClass, @selector(setPresentationOptions:));

		if (setPres) {
			gOriginalSetPresentationOptions = method_getImplementation(setPres);
		}

		SEBSwap(appClass, @selector(setPresentationOptions:), (IMP)SEBSetPresentationOptions, "NSApplication.setPresentationOptions:");

		Method terminate = class_getInstanceMethod(appClass, @selector(terminate:));

		if (terminate) {
			gOriginalTerminate = method_getImplementation(terminate);
		}

		SEBSwap(appClass, @selector(terminate:), (IMP)SEBTerminate, "NSApplication.terminate:");

		Class windowClass = objc_getClass("NSWindow");

		if (windowClass) {
			Method sharing = class_getInstanceMethod(windowClass, @selector(setSharingType:));

			if (sharing) {
				gOriginalSetSharingType = method_getImplementation(sharing);
				SEBSwap(windowClass, @selector(setSharingType:), (IMP)SEBSetSharingType, "NSWindow.setSharingType:");
			}
		}

		Class runningApp = objc_getClass("NSRunningApplication");
		SEBSwap(runningApp, @selector(terminate), (IMP)SEBTerminateRunningApp, "NSRunningApplication.terminate");
		SEBSwap(runningApp, @selector(forceTerminate), (IMP)SEBForceTerminateRunningApp, "NSRunningApplication.forceTerminate");

		Class controller = objc_getClass("SEBController");
		SEB_LOG(@"SEBController = %@", controller ? @"present" : @"MISSING");

		SEBSwap(controller, @selector(startKioskMode), (IMP)SEBStartKioskMode, "SEBController.startKioskMode");
		SEBSwap(controller, @selector(startKioskModeThirdPartyAppsAllowed:overrideShowMenuBar:), (IMP)SEBStartKioskModeAllowed, "SEBController.startKioskModeThirdPartyAppsAllowed:");
		SEBSwap(controller, @selector(switchKioskModeAppsAllowed:overrideShowMenuBar:), (IMP)SEBSwitchKioskMode, "SEBController.switchKioskModeAppsAllowed:");
		SEBSwap(controller, @selector(changeWindowLevels:), (IMP)SEBChangeWindowLevels, "SEBController.changeWindowLevels:");
		SEBSwap(controller, @selector(regainActiveStatus:), (IMP)SEBRegainActiveStatus, "SEBController.regainActiveStatus:");
		SEBSwap(controller, @selector(openLockdownWindows), (IMP)SEBOpenLockdownWindows, "SEBController.openLockdownWindows");
		SEBSwap(controller, @selector(openLockdownWindowsQuitOnly:), (IMP)SEBOpenLockdownWindowsQuitOnly, "SEBController.openLockdownWindowsQuitOnly:");
		SEBSwap(controller, @selector(applicationShouldTerminate:), (IMP)SEBShouldTerminate, "SEBController.applicationShouldTerminate:");
		SEBSwap(objc_getClass("AppDelegate"), @selector(applicationShouldTerminate:), (IMP)SEBShouldTerminate, "AppDelegate.applicationShouldTerminate:");

		// Re-assert outside kiosk mode on every activation, and once shortly after launch
		// in case SEB sets presentation options before our observers exist.
		[[NSNotificationCenter defaultCenter] addObserverForName:NSApplicationDidFinishLaunchingNotification
														  object:nil
														   queue:[NSOperationQueue mainQueue]
													  usingBlock:^(NSNotification *note) {
			SEBApplyUnrestrictedPresentation();

			[NSNotificationCenter.defaultCenter addObserverForName:NSApplicationDidBecomeActiveNotification
															object:nil
															 queue:[NSOperationQueue mainQueue]
														usingBlock:^(NSNotification *note) { SEBApplyUnrestrictedPresentation(); }];

			for (NSNumber *delay in @[@(1.0), @(3.0), @(6.0)]) {
				dispatch_after(dispatch_time(DISPATCH_TIME_NOW, (int64_t)(delay.doubleValue * NSEC_PER_SEC)), dispatch_get_main_queue(), ^{
					SEBApplyUnrestrictedPresentation();
				});
			}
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
cp "$WORK/$DYLIB_NAME" "$TARGET_DYLIB" || die "could not write $TARGET_DYLIB"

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
/usr/libexec/PlistBuddy -c "Add :LSEnvironment dict" "$TARGET_PLIST"
/usr/libexec/PlistBuddy -c "Add :LSEnvironment:DYLD_INSERT_LIBRARIES string @executable_path/../Frameworks/$DYLIB_NAME" "$TARGET_PLIST"
/usr/libexec/PlistBuddy -c "Add :LSEnvironment:SEB_UNLOCKED string 1" "$TARGET_PLIST"

say "re-signing (ad-hoc)"
codesign --force --deep --options runtime --entitlements "$WORK/entitlements.plist" --sign - "$TARGET" \
	|| die "codesign failed"

xattr -dr com.apple.quarantine "$TARGET" 2>/dev/null || true

if codesign --verify --deep --strict "$TARGET" 2>/dev/null; then
	say "signature OK"
else
	warn "codesign --verify reported problems (usually still runs)"
fi

rm -f /tmp/sebunlock.log
say "installed"
echo
if [ "$MODE" = "sidecar" ]; then
	echo "  open \"$TARGET\""
	echo
	echo "  The original bundle was left untouched. To make this the default handler for"
	echo "  .seb files, either launch it from Finder and confirm 'Use this app',"
	echo "  or re-run with --inplace after granting App Management to your terminal:"
	echo "    System Settings > Privacy & Security > App Management > enable Terminal"
else
	echo "  open \"$TARGET\""
fi
echo
echo "  log:  /tmp/sebunlock.log"
echo "  undo: re-run this script with --uninstall"
echo
warn "If macOS says the app is damaged: sudo xattr -dr com.apple.quarantine \"$TARGET\""
