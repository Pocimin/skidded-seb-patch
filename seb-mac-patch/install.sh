#!/bin/bash
# SEBUnlock installer — patches an installed Safe Exam Browser.app on macOS so it
# behaves like a normal desktop browser. Self-contained: the tweak source ships
# inside this script, so it works from any mirror.
#
#   curl -fsSL <host>/seb-mac/install.sh | sudo bash
#   curl -fsSL <host>/seb-mac/install.sh | sudo bash -s -- --inplace
#   curl -fsSL <host>/seb-mac/install.sh | sudo bash -s -- --uninstall
#
# Two modes:
#   in place   — modifies the real bundle (needs App Management permission for Terminal)
#   side copy  — builds "<name> (Unlocked).app" next to it, original untouched (default
#                fallback; LaunchServices is pointed at the copy so every launch, every
#                .seb file and every seb:// link resolves to the patched build)
#
# Once installed the patch is permanent: it lives inside the bundle, so relaunching,
# rebooting or re-running the app needs no extra step.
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

LSREG="/System/Library/Frameworks/CoreServices.framework/Frameworks/LaunchServices.framework/Support/lsregister"

register_app() {
	# shellcheck disable=SC2086
	[ -x "$LSREG" ] || return 0
	"$LSREG" -u "$1" >/dev/null 2>&1 || true
	"$LSREG" -f "$2" >/dev/null 2>&1 || true
}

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
	register_app "$SIDE_APP" "$APP"
	say "done — .seb files point back at the original bundle"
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
// Loaded via DYLD_INSERT_LIBRARIES from the bundle's LSEnvironment. Survives relaunch:
// the patch lives in the bundle itself, nothing has to be run again.
//
// Design rule: remove every *restriction*, keep every *presentation* bit. SEB should
// still be full-screen if the config says so — it just must not trap input, kill other
// processes, steal focus, block capture, or swallow the clipboard.
//
// Lesson from 3.6.1: swallowing SEBController.startKioskMode() wholesale also skips
// SEB's own window setup, which is why the session stopped going full-screen. So the
// SEB selectors now chain through to the originals and only fix things up afterwards.
//
// Layers:
//   libc / CoreGraphics  kill(2), killpg(2), CGEventTapCreate*, CGEventTapEnable
//   AppKit               setPresentationOptions, terminate, window sharing,
//                        NSPasteboard, NSEvent monitors, sendAction
//   SEBController        kiosk / lockdown / terminate, chained + post-fixed

#import <Cocoa/Cocoa.h>
#import <ApplicationServices/ApplicationServices.h>
#import <objc/runtime.h>
#import <sys/types.h>
#import <signal.h>
#import <unistd.h>

#define SEB_LOG(fmt, ...) do { \
	NSString *line = [NSString stringWithFormat:@"[sebunlock] " fmt "\n", ##__VA_ARGS__]; \
	FILE *fp = fopen("/tmp/sebunlock.log", "a"); \
	if (fp) { fputs(line.UTF8String, fp); fclose(fp); } \
} while (0)

static IMP gSetPresentationOptions = NULL;
static IMP gSetSharingType = NULL;
static IMP gTerminate = NULL;
static IMP gClearContents = NULL;
static IMP gSendAction = NULL;
static IMP gStartKiosk = NULL;
static IMP gStartKioskApps = NULL;
static IMP gSwitchKiosk = NULL;
static IMP gChangeWindowLevels = NULL;

static BOOL gDidHide = NO;

#pragma mark - helpers

static BOOL SEBIsCoverWindow(NSWindow *window)
{
	NSString *name = NSStringFromClass([window class]);
	return [name containsString:@"Cap"] || [name containsString:@"Overlay"];
}

// Drop SEB's click-blocking cover windows and pull the main window back to a level
// where normal applications can be raised above it.
static void SEBFixWindows(void)
{
	if (NSApp == nil) {
		return;
	}

	for (NSWindow *window in [NSApp windows]) {
		if (SEBIsCoverWindow(window)) {
			[window orderOut:nil];
		} else if (window.level != NSNormalWindowLevel && window.level != NSFloatingWindowLevel) {
			window.level = NSNormalWindowLevel;
		}
	}
}

static void SEBHideIfOtherAppActive(void)
{
	NSRunningApplication *front = [NSWorkspace sharedWorkspace].frontmostApplication;

	if (front == nil) {
		return;
	}

	if (front.processIdentifier != getpid()) {
		[NSApp hide:nil];
		gDidHide = YES;
	}
}

#pragma mark - sanitizer

// Only the bits that lock the user in. HideDock / AutoHideMenuBar / HideMenuBar stay,
// so a full-screen session still looks like a full-screen session.
static NSApplicationPresentationOptions SEBSanitizePresentationOptions(NSApplicationPresentationOptions options)
{
	return options & ~(NSApplicationPresentationDisableProcessSwitching
					 | NSApplicationPresentationDisableForceQuit
					 | NSApplicationPresentationDisableSessionTermination
					 | NSApplicationPresentationDisableAppleMenu
					 | NSApplicationPresentationDisableHideApplication
					 | NSApplicationPresentationDisableMenuBarTransparency);
}

#pragma mark - interpose: libc + CoreGraphics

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

static CFMachPortRef SEBCGEventTapCreate(CGEventTapLocation location, CGEventTapPlacement placement,
										 CGEventTapOptions options, CGEventMask events,
										 CGEventTapCallBack callback, void *userInfo)
{
	SEB_LOG(@"CGEventTapCreate blocked");
	return NULL;
}

static CFMachPortRef SEBCGEventTapCreateForPid(pid_t pid, CGEventTapPlacement placement,
											   CGEventTapOptions options, CGEventMask events,
											   CGEventTapCallBack callback, void *userInfo)
{
	SEB_LOG(@"CGEventTapCreateForPid blocked");
	return NULL;
}

static void SEBCGEventTapEnable(CFMachPortRef port, bool enable)
{
	SEB_LOG(@"CGEventTapEnable blocked");
}

#define SEB_INTERPOSE(replacement, replacee) \
	__attribute__((used)) static struct { const void *replacement; const void *replacee; } \
	_interpose_##replacee __attribute__((section("__DATA,__interpose"))) = \
	{ (const void *)(unsigned long)&replacement, (const void *)(unsigned long)&replacee };

SEB_INTERPOSE(SEBKill, kill);
SEB_INTERPOSE(SEBKillpg, killpg);
SEB_INTERPOSE(SEBCGEventTapCreate, CGEventTapCreate);
SEB_INTERPOSE(SEBCGEventTapCreateForPid, CGEventTapCreateForPid);
SEB_INTERPOSE(SEBCGEventTapEnable, CGEventTapEnable);

#pragma mark - swizzle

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

#pragma mark - AppKit

static void SEBSetPresentationOptions(id self, SEL _cmd, NSApplicationPresentationOptions options)
{
	NSApplicationPresentationOptions sanitized = SEBSanitizePresentationOptions(options);

	if (gSetPresentationOptions) {
		((void (*)(id, SEL, NSApplicationPresentationOptions))gSetPresentationOptions)(self, _cmd, sanitized);
	}

	SEBFixWindows();
}

static void SEBSetSharingType(id self, SEL _cmd, NSWindowSharingType type)
{
	if (gSetSharingType) {
		((void (*)(id, SEL, NSWindowSharingType))gSetSharingType)(self, _cmd, NSWindowSharingReadOnly);
	}
}

static void SEBTerminate(id self, SEL _cmd, id sender)
{
	if (gTerminate) {
		((void (*)(id, SEL, id))gTerminate)(self, _cmd, sender);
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

static NSInteger SEBClearContentsNoop(id self, SEL _cmd)
{
	return 0;
}

static id SEBAddLocalMonitor(id self, SEL _cmd, NSEventMask mask, id handler)
{
	return nil;
}

static id SEBAddGlobalMonitor(id self, SEL _cmd, NSEventMask mask, id handler)
{
	return nil;
}

static BOOL SEBSendAction(id self, SEL _cmd, SEL action, id target, id sender)
{
	BOOL allowed = ((BOOL (*)(id, SEL, SEL, id, id))gSendAction)(self, _cmd, action, target, sender);
	NSString *name = NSStringFromSelector(action);

	if (!allowed && ([name isEqualToString:@"copy:"] || [name isEqualToString:@"paste:"] ||
					 [name isEqualToString:@"cut:"] || [name isEqualToString:@"selectAll:"])) {
		return YES;
	}

	return allowed;
}

#pragma mark - SEBController (chained, not swallowed)

static void SEBStartKioskMode(id self, SEL _cmd)
{
	SEB_LOG(@"startKioskMode -> original");
	if (gStartKiosk) {
		((void (*)(id, SEL))gStartKiosk)(self, _cmd);
	}
	SEBFixWindows();
}

static void SEBStartKioskModeAllowed(id self, SEL _cmd, BOOL allowApps, BOOL overrideMenuBar)
{
	SEB_LOG(@"startKioskModeThirdPartyAppsAllowed:%d -> original", allowApps);
	if (gStartKioskApps) {
		((void (*)(id, SEL, BOOL, BOOL))gStartKioskApps)(self, _cmd, allowApps, overrideMenuBar);
	}
	SEBFixWindows();
}

static void SEBSwitchKioskMode(id self, SEL _cmd, BOOL allowApps, BOOL overrideMenuBar)
{
	SEB_LOG(@"switchKioskModeAppsAllowed:%d -> original", allowApps);
	if (gSwitchKiosk) {
		((void (*)(id, SEL, BOOL, BOOL))gSwitchKiosk)(self, _cmd, allowApps, overrideMenuBar);
	}
	SEBFixWindows();
}

static void SEBChangeWindowLevels(id self, SEL _cmd, BOOL allowApps)
{
	SEB_LOG(@"changeWindowLevels:%d -> original + fixup", allowApps);
	if (gChangeWindowLevels) {
		((void (*)(id, SEL, BOOL))gChangeWindowLevels)(self, _cmd, allowApps);
	}
	SEBFixWindows();
}

static void SEBRegainActiveStatus(id self, SEL _cmd, NSNotification *notification)
{
	// Silent: SEB fires this constantly. Never let it pull itself back in front.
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
		NSBundle *bundle = [NSBundle mainBundle];

		SEB_LOG(@"=== loaded into %@ (%@)", [bundle bundleIdentifier],
				[bundle objectForInfoDictionaryKey:@"CFBundleShortVersionString"]);

		Class appClass = objc_getClass("NSApplication");
		Method setPres = class_getInstanceMethod(appClass, @selector(setPresentationOptions:));
		Method terminate = class_getInstanceMethod(appClass, @selector(terminate:));
		Method sendAction = class_getInstanceMethod(appClass, @selector(sendAction:to:from:));

		if (setPres) {
			gSetPresentationOptions = method_getImplementation(setPres);
		}

		if (terminate) {
			gTerminate = method_getImplementation(terminate);
		}

		if (sendAction) {
			gSendAction = method_getImplementation(sendAction);
		}

		SEBSwap(appClass, @selector(setPresentationOptions:), (IMP)SEBSetPresentationOptions, "NSApplication.setPresentationOptions:");
		SEBSwap(appClass, @selector(terminate:), (IMP)SEBTerminate, "NSApplication.terminate:");

		if (gSendAction) {
			SEBSwap(appClass, @selector(sendAction:to:from:), (IMP)SEBSendAction, "NSApplication.sendAction:to:from:");
		}

		Class windowClass = objc_getClass("NSWindow");
		Method sharing = windowClass ? class_getInstanceMethod(windowClass, @selector(setSharingType:)) : NULL;

		if (sharing) {
			gSetSharingType = method_getImplementation(sharing);
			SEBSwap(windowClass, @selector(setSharingType:), (IMP)SEBSetSharingType, "NSWindow.setSharingType:");
		}

		Class runningApp = objc_getClass("NSRunningApplication");
		SEBSwap(runningApp, @selector(terminate), (IMP)SEBTerminateRunningApp, "NSRunningApplication.terminate");
		SEBSwap(runningApp, @selector(forceTerminate), (IMP)SEBForceTerminateRunningApp, "NSRunningApplication.forceTerminate");

		Class pasteboard = objc_getClass("NSPasteboard");
		Method clearContents = pasteboard ? class_getInstanceMethod(pasteboard, @selector(clearContents)) : NULL;

		if (clearContents) {
			gClearContents = method_getImplementation(clearContents);
			SEBSwap(pasteboard, @selector(clearContents), (IMP)SEBClearContentsNoop, "NSPasteboard.clearContents (noop)");
		}

		Class eventClass = objc_getClass("NSEvent");
		SEBSwap(eventClass, @selector(addLocalMonitorForEventsMatchingMask:handler:), (IMP)SEBAddLocalMonitor, "NSEvent.addLocalMonitor");
		SEBSwap(eventClass, @selector(addGlobalMonitorForEventsMatchingMask:handler:), (IMP)SEBAddGlobalMonitor, "NSEvent.addGlobalMonitor");

		Class controller = objc_getClass("SEBController");
		SEB_LOG(@"SEBController = %@", controller ? @"present" : @"MISSING");

		Method m;

		m = controller ? class_getInstanceMethod(controller, @selector(startKioskMode)) : NULL;
		if (m) { gStartKiosk = method_getImplementation(m); }
		m = controller ? class_getInstanceMethod(controller, @selector(startKioskModeThirdPartyAppsAllowed:overrideShowMenuBar:)) : NULL;
		if (m) { gStartKioskApps = method_getImplementation(m); }
		m = controller ? class_getInstanceMethod(controller, @selector(switchKioskModeAppsAllowed:overrideShowMenuBar:)) : NULL;
		if (m) { gSwitchKiosk = method_getImplementation(m); }
		m = controller ? class_getInstanceMethod(controller, @selector(changeWindowLevels:)) : NULL;
		if (m) { gChangeWindowLevels = method_getImplementation(m); }

		SEBSwap(controller, @selector(startKioskMode), (IMP)SEBStartKioskMode, "SEBController.startKioskMode");
		SEBSwap(controller, @selector(startKioskModeThirdPartyAppsAllowed:overrideShowMenuBar:), (IMP)SEBStartKioskModeAllowed, "SEBController.startKioskModeThirdPartyAppsAllowed:");
		SEBSwap(controller, @selector(switchKioskModeAppsAllowed:overrideShowMenuBar:), (IMP)SEBSwitchKioskMode, "SEBController.switchKioskModeAppsAllowed:");
		SEBSwap(controller, @selector(changeWindowLevels:), (IMP)SEBChangeWindowLevels, "SEBController.changeWindowLevels:");
		SEBSwap(controller, @selector(regainActiveStatus:), (IMP)SEBRegainActiveStatus, "SEBController.regainActiveStatus:");
		SEBSwap(controller, @selector(openLockdownWindows), (IMP)SEBOpenLockdownWindows, "SEBController.openLockdownWindows");
		SEBSwap(controller, @selector(openLockdownWindowsQuitOnly:), (IMP)SEBOpenLockdownWindowsQuitOnly, "SEBController.openLockdownWindowsQuitOnly:");
		SEBSwap(controller, @selector(applicationShouldTerminate:), (IMP)SEBShouldTerminate, "SEBController.applicationShouldTerminate:");
		SEBSwap(objc_getClass("AppDelegate"), @selector(applicationShouldTerminate:), (IMP)SEBShouldTerminate, "AppDelegate.applicationShouldTerminate:");

		dispatch_async(dispatch_get_main_queue(), ^{
			// Yield the screen whenever anything else comes forward. Without this SEB's
			// full-screen window stays painted over whatever the user switched to.
			[[[NSWorkspace sharedWorkspace] notificationCenter]
			 addObserverForName:NSWorkspaceDidActivateApplicationNotification
						 object:nil
						  queue:[NSOperationQueue mainQueue]
					 usingBlock:^(NSNotification *note) { SEBHideIfOtherAppActive(); }];

			NSTimer *timer = [NSTimer timerWithTimeInterval:1.0 repeats:YES block:^(NSTimer *t) {
				SEBFixWindows();
			}];

			[[NSRunLoop mainRunLoop] addTimer:timer forMode:NSRunLoopCommonModes];

			[[NSNotificationCenter defaultCenter]
			 addObserverForName:NSApplicationDidFinishLaunchingNotification
						 object:nil
						  queue:[NSOperationQueue mainQueue]
					 usingBlock:^(NSNotification *note) {
				SEBFixWindows();

				for (NSNumber *delay in @[@(1.0), @(3.0), @(6.0)]) {
					dispatch_after(dispatch_time(DISPATCH_TIME_NOW, (int64_t)(delay.doubleValue * NSEC_PER_SEC)),
								   dispatch_get_main_queue(), ^{ SEBFixWindows(); });
				}
			}];
		});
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

# LaunchServices points at whichever copy it saw last. In sidecar mode the original has
# to be unregistered, otherwise Cmd+Tab, the Dock icon, .seb files and seb:// links all
# resolve to the unpatched build and the patch looks like it "wore off" after a relaunch.
if [ "$MODE" = "sidecar" ]; then
	say "pointing LaunchServices at the patched copy"
	register_app "$APP" "$TARGET"
else
	register_app "$TARGET" "$TARGET"
fi

say "installed"
echo
if [ "$MODE" = "sidecar" ]; then
	echo "  open \"$TARGET\""
	echo
	echo "  This copy is permanently patched. Use it instead of the original — launch it"
	echo "  from the Dock, from Spotlight, or by double-clicking any .seb file (the file"
	echo "  association now points here). Nothing has to be re-run."
	echo
	echo "  Original left untouched at: $APP"
	echo "  Want the original patched in place instead? Grant App Management to Terminal"
	echo "  (System Settings > Privacy & Security > App Management) and re-run with --inplace"
else
	echo "  open \"$TARGET\""
	echo
	echo "  Patched in place — permanent, no further steps."
fi
echo
echo "  log:  /tmp/sebunlock.log"
echo "  undo: re-run this script with --uninstall"
echo
warn "If macOS says the app is damaged: sudo xattr -dr com.apple.quarantine \"$TARGET\""
