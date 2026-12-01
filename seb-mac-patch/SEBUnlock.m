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
