#!/bin/bash
# SEBUnlock diagnostics — dumps everything needed to retarget the tweak.
#   bash diag.sh            (no root needed)
#   bash diag.sh > /tmp/sebdiag.txt 2>&1 && cat /tmp/sebdiag.txt

APP="${1:-/Applications/Safe Exam Browser (Unlocked).app}"
[ -d "$APP" ] || APP="/Applications/Safe Exam Browser.app"
[ -d "$APP" ] || { echo "no SEB bundle found"; exit 1; }

PLIST="$APP/Contents/Info.plist"
EXE_NAME="$(/usr/libexec/PlistBuddy -c 'Print :CFBundleExecutable' "$PLIST" 2>/dev/null)"
EXE="$APP/Contents/MacOS/$EXE_NAME"
FW="$APP/Contents/Frameworks/SEBUnlock.dylib"

echo "=========== 1. bundle"
echo "app:      $APP"
echo "exe:      $EXE_NAME"
echo "version:  $(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' "$PLIST" 2>/dev/null)"
echo "bundleid: $(/usr/libexec/PlistBuddy -c 'Print :CFBundleIdentifier' "$PLIST" 2>/dev/null)"
echo "dylib:    $([ -f "$FW" ] && echo present || echo MISSING)"

echo
echo "=========== 2. LSEnvironment"
/usr/libexec/PlistBuddy -c 'Print :LSEnvironment' "$PLIST" 2>&1

echo
echo "=========== 3. code signature"
codesign -dvv "$APP" 2>&1 | sed -n '1,12p'
echo "--- main binary entitlements:"
codesign -d --entitlements :- "$EXE" 2>/dev/null | head -30

echo
echo "=========== 4. did the tweak load?"
if [ -f /tmp/sebunlock.log ]; then
	echo "log present, $(wc -l < /tmp/sebunlock.log) lines:"
	cat /tmp/sebunlock.log
else
	echo "NO /tmp/sebunlock.log — the dylib never ran"
fi

echo
echo "=========== 5. linked libs of the app (injection evidence)"
otool -L "$EXE" 2>/dev/null | head -20

echo
echo "=========== 6. Objective-C classes in the main binary"
nm -gU "$EXE" 2>/dev/null | awk '{print $NF}' | sed -n 's/^_OBJC_CLASS_\$_//p' | sort -u | head -80

echo
echo "=========== 7. SEB-ish symbols in the main binary"
strings -a "$EXE" 2>/dev/null | grep -E '^[A-Za-z_][A-Za-z0-9_]{2,60}$' | grep -E '^(SEB|MyGlobals|Cap|ProcessManager)' | sort -u | head -60

echo
echo "=========== 8. selectors of interest"
strings -a "$EXE" 2>/dev/null | grep -iE 'kiosk|lockdown|lockScreen|regainActive|presentationOptions|allowSwitch|prohibitedProcess|terminate' | sort -u | head -60

echo
echo "=========== 9. frameworks shipped in the bundle"
ls -1 "$APP/Contents/Frameworks" 2>/dev/null | head -20
for lib in "$APP"/Contents/Frameworks/*.framework; do
	[ -d "$lib" ] || continue
	bin="$(basename "$lib" .framework)"
	echo "--- $(basename "$lib")"
	nm -gU "$lib/Versions/A/$bin" 2>/dev/null | awk '{print $NF}' | sed -n 's/^_OBJC_CLASS_\$_//p' | sort -u | head -10
done

echo
echo "=========== 10. presentation options right now (SEB closed)"
echo "n/a"

echo
echo "=========== done"
