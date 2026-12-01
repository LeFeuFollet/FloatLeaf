#import <AppKit/AppKit.h>
#import <ApplicationServices/ApplicationServices.h>
#import <Carbon/Carbon.h>
#import "HoldKeys.h"
#include <math.h>
#include <string.h>

static FLHoldKeys keys;
static CFMachPortRef tap;
static CFRunLoopSourceRef source;
static NSWindow *reader;
static NSWindowLevel oldLevel;
static NSWindowCollectionBehavior oldBehavior;
static BOOL oldIgnoreMouse, oldVisible;
static CGFloat oldAlpha;
static NSTimer *releaseCheck, *permissionCheck;
static NSArray *workspaceObservers;
static unsigned int generation;
static double wheelDistance;
static NSTimeInterval lastScroll;
static bool turnedGesture;
static void (*changed)(int);
void fl_stop_hold(int restoreWindow);

static void removeTap(void) {
    if (!tap) return;
    CGEventTapEnable(tap, false);
    CFRunLoopRemoveSource(CFRunLoopGetMain(), source, kCFRunLoopCommonModes);
    CFRelease(source);
    CFMachPortInvalidate(tap);
    CFRelease(tap);
    tap = NULL;
    source = NULL;
    keys = (FLHoldKeys){0};
    [permissionCheck invalidate];
    permissionCheck = nil;
    for (id observer in workspaceObservers) [NSWorkspace.sharedWorkspace.notificationCenter removeObserver:observer];
    workspaceObservers = nil;
}

static void queueUnavailable(void) {
    unsigned int activeGeneration = generation;
    dispatch_async(dispatch_get_main_queue(), ^{
        if (!tap || generation != activeGeneration) return;
        void (*notify)(int) = changed;
        fl_stop_hold(1);
        removeTap();
        if (notify) notify(3);
    });
}

static int modifiers(CGEventFlags flags) {
    return ((flags & kCGEventFlagMaskAlternate) ? 1 : 0) |
           ((flags & kCGEventFlagMaskControl) ? 2 : 0) |
           ((flags & kCGEventFlagMaskShift) ? 4 : 0) |
           ((flags & kCGEventFlagMaskCommand) ? 8 : 0);
}

static bool reserved(int code, int mods) {
    if (code == kVK_ANSI_R && mods == (1 | 8)) return true;
    UInt32 carbon = ((mods & 1) ? optionKey : 0) | ((mods & 2) ? controlKey : 0) |
                    ((mods & 4) ? shiftKey : 0) | ((mods & 8) ? cmdKey : 0);
    CFArrayRef list = NULL;
    if (CopySymbolicHotKeys(&list) == noErr && list) {
        for (NSDictionary *item in CFBridgingRelease(list)) {
            if ([item[(__bridge NSString *)kHISymbolicHotKeyEnabled] boolValue] &&
                [item[(__bridge NSString *)kHISymbolicHotKeyCode] intValue] == code &&
                [item[(__bridge NSString *)kHISymbolicHotKeyModifiers] unsignedIntValue] == carbon)
                return true;
        }
    }
    EventHotKeyRef probe = NULL;
    OSStatus status = RegisterEventHotKey((UInt32)code, carbon, (EventHotKeyID){'FlLf', 2},
        GetApplicationEventTarget(), kEventHotKeyExclusive, &probe);
    if (probe) UnregisterEventHotKey(probe);
    return status == eventHotKeyExistsErr;
}

// 0 = ready, 1 = Accessibility permission needed, 2 = shortcut in use, 3 = unavailable.
int fl_check_hold(int code, int mods, int prompt) {
    if (code < 0 || code >= 128 || (mods & ~15)) return 3;
    if (reserved(code, mods)) return 2;
    NSDictionary *options = prompt ? @{(__bridge NSString *)kAXTrustedCheckOptionPrompt: @YES} : nil;
    return AXIsProcessTrustedWithOptions((__bridge CFDictionaryRef)options) ? 0 : 1;
}

static void conceal(void) {
    [releaseCheck invalidate];
    releaseCheck = nil;
    [reader orderOut:nil];
    if (changed) changed(0);
}

static void interruptGesture(void) {
    bool wasHeld = keys.held;
    keys.held = false;
    memset(keys.owned, 0, sizeof(keys.owned));
    if (wasHeld) conceal();
    if (!changed) removeTap();
}

static bool hardwareChordDown(void) {
    const CGEventSourceStateID hid = kCGEventSourceStateHIDSystemState;
    return CGEventSourceKeyState(hid, (CGKeyCode)keys.hold.code) &&
           (modifiers(CGEventSourceFlagsState(hid)) & keys.hold.mods) == keys.hold.mods;
}

static void reveal(void) {
    wheelDistance = lastScroll = 0;
    turnedGesture = false;
    [reader orderFrontRegardless]; // Keep the other app and its text field focused.
    // Recover a missed hardware release upstream of our session-level filter.
    // Remote and remapped key-downs can have no matching physical key.
    if (hardwareChordDown()) {
        releaseCheck = [NSTimer timerWithTimeInterval:0.10 repeats:YES block:^(NSTimer *timer) {
            if (hardwareChordDown()) return;
            keys.held = false;
            for (int code = 0; code < 128; ++code)
                if (keys.owned[code] && !CGEventSourceKeyState(kCGEventSourceStateHIDSystemState, (CGKeyCode)code))
                    keys.owned[code] = false;
            conceal();
        }];
        [NSRunLoop.mainRunLoop addTimer:releaseCheck forMode:NSRunLoopCommonModes];
    }
    if (changed) changed(1);
}

static void queueHoldEvent(int action) {
    unsigned int activeGeneration = generation;
    dispatch_async(dispatch_get_main_queue(), ^{
        if (changed && generation == activeGeneration) changed(action);
    });
}

static bool scroll(CGEventRef cg) {
    NSEvent *event = [NSEvent eventWithCGEvent:cg];
    double delta = event.scrollingDeltaY;
    if (event.momentumPhase != NSEventPhaseNone) return true;
    if (delta == 0) return false;
    if (event.hasPreciseScrollingDeltas) {
        if ((event.phase & NSEventPhaseBegan) || event.timestamp - lastScroll > 0.18) {
            turnedGesture = false;
            wheelDistance = 0;
        }
        lastScroll = event.timestamp;
        if (turnedGesture) return true;
        wheelDistance += delta;
        if (fabs(wheelDistance) < 24) return true;
        delta = wheelDistance;
        turnedGesture = true;
    }
    queueHoldEvent(delta > 0 ? -1 : 2);
    return true;
}

static CGEventRef input(CGEventTapProxy proxy, CGEventType type, CGEventRef event, void *context) {
    if (type == kCGEventTapDisabledByTimeout || type == kCGEventTapDisabledByUserInput) {
        interruptGesture();
        if (tap) {
            CGEventTapEnable(tap, true);
            if (!CGEventTapIsEnabled(tap)) queueUnavailable();
        }
        return event;
    }
    if (type == kCGEventScrollWheel) return keys.held && scroll(event) ? NULL : event;
    int mods = modifiers(CGEventGetFlags(event));
    FLHoldResult result;
    if (type == kCGEventFlagsChanged) {
        result = fl_hold_flags(&keys, mods);
    } else if (type == kCGEventKeyDown || type == kCGEventKeyUp) {
        int code = (int)CGEventGetIntegerValueField(event, kCGKeyboardEventKeycode);
        result = fl_hold_key(&keys, code, mods, type == kCGEventKeyDown,
                             CGEventGetIntegerValueField(event, kCGKeyboardEventAutorepeat) != 0);
    } else return event;
    switch (result.action) {
        case FLShow: reveal(); break;
        case FLHide: conceal(); break;
        case FLPrevious: queueHoldEvent(-1); break;
        case FLNext: queueHoldEvent(2); break;
        case FLExit:
            [releaseCheck invalidate];
            releaseCheck = nil;
            queueHoldEvent(4); // Deliver earlier page turns before restoring the reading window.
            break;
    }
    if (!changed && result.consume && !fl_hold_owns_keys(&keys)) {
        // Return the consumed key-up before dismantling its tap.
        dispatch_async(dispatch_get_main_queue(), ^{ if (!changed && !fl_hold_owns_keys(&keys)) removeTap(); });
    }
    return result.consume ? NULL : event;
}

void fl_stop_hold(int restoreWindow) {
    if (!tap) return;
    if (changed) {
        [releaseCheck invalidate];
        releaseCheck = nil;
        keys.held = false;
        keys.stopped = true;
        changed = NULL;
        generation++;
        reader.level = oldLevel;
        reader.collectionBehavior = oldBehavior;
        reader.ignoresMouseEvents = oldIgnoreMouse;
        reader.alphaValue = oldAlpha;
        if (restoreWindow && oldVisible) [reader orderFrontRegardless];
        else [reader orderOut:nil];
        reader = nil;
    }
    if (!restoreWindow || !fl_hold_owns_keys(&keys)) removeTap();
}

int fl_start_hold(void *handle, int code, int mods, int prevCode, int prevMods,
                  int nextCode, int nextMods, void (*callback)(int)) {
    if (!handle || !callback || prevCode < 0 || prevCode >= 128 || nextCode < 0 || nextCode >= 128)
        return 3;
    int status = fl_check_hold(code, mods, 0);
    if (status) return status;
    fl_stop_hold(1);
    if (!tap) {
        CGEventMask mask = CGEventMaskBit(kCGEventKeyDown) | CGEventMaskBit(kCGEventKeyUp) |
                           CGEventMaskBit(kCGEventFlagsChanged) | CGEventMaskBit(kCGEventScrollWheel);
        tap = CGEventTapCreate(kCGSessionEventTap, kCGHeadInsertEventTap, kCGEventTapOptionDefault,
                               mask, input, NULL);
        if (!tap) return 3;
        source = CFMachPortCreateRunLoopSource(NULL, tap, 0);
        if (!source) { CFMachPortInvalidate(tap); CFRelease(tap); tap = NULL; return 3; }
        CFRunLoopAddSource(CFRunLoopGetMain(), source, kCFRunLoopCommonModes);
    }
    keys.hold = (FLBinding){code, mods};
    keys.previous = (FLBinding){prevCode, prevMods};
    keys.next = (FLBinding){nextCode, nextMods};
    keys.stopped = false;
    generation++;
    changed = callback;
    reader = (__bridge NSWindow *)handle;
    oldLevel = reader.level;
    oldBehavior = reader.collectionBehavior;
    oldIgnoreMouse = reader.ignoresMouseEvents;
    oldAlpha = reader.alphaValue;
    oldVisible = reader.isVisible;
    [reader orderOut:nil];
    reader.level = NSFloatingWindowLevel;
    reader.collectionBehavior = (oldBehavior & ~(NSWindowCollectionBehaviorMoveToActiveSpace |
        NSWindowCollectionBehaviorFullScreenPrimary | NSWindowCollectionBehaviorFullScreenNone)) |
        NSWindowCollectionBehaviorCanJoinAllSpaces | NSWindowCollectionBehaviorFullScreenAuxiliary;
    reader.ignoresMouseEvents = YES;
    reader.alphaValue = 1;
    CGEventTapEnable(tap, true);
    if (permissionCheck) return 0; // The existing tap was finishing a previous key press.
    permissionCheck = [NSTimer timerWithTimeInterval:2.0 repeats:YES block:^(NSTimer *timer) {
        if (!AXIsProcessTrusted() || !CFMachPortIsValid(tap) || !CGEventTapIsEnabled(tap))
            queueUnavailable();
    }];
    [NSRunLoop.mainRunLoop addTimer:permissionCheck forMode:NSRunLoopCommonModes];
    NSMutableArray *observers = [NSMutableArray array];
    for (NSString *name in @[NSWorkspaceWillSleepNotification, NSWorkspaceSessionDidResignActiveNotification,
                             NSWorkspaceScreensDidSleepNotification]) {
        id observer = [NSWorkspace.sharedWorkspace.notificationCenter addObserverForName:name object:nil
            queue:NSOperationQueue.mainQueue usingBlock:^(NSNotification *note) { interruptGesture(); }];
        [observers addObject:observer];
    }
    workspaceObservers = observers;
    return 0;
}
