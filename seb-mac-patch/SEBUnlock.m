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
