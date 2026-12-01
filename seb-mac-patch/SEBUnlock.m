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
