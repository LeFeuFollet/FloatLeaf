#import <AppKit/AppKit.h>
#import <Carbon/Carbon.h>
#include <stdbool.h>

static id monitor, resignObserver;
static void (*captureResult)(int, int);
static int primary, modifiers;

void fl_end_shortcut_capture(void) {
    if (monitor) [NSEvent removeMonitor:monitor];
    if (resignObserver) [NSNotificationCenter.defaultCenter removeObserver:resignObserver];
    monitor = resignObserver = nil;
    captureResult = NULL;
}

static void finish(int keyCode, int mods) {
    void (*callback)(int, int) = captureResult;
    fl_end_shortcut_capture();
    if (callback) callback(keyCode, mods);
}

bool fl_reject_reserved_capture(void) {
    if (!captureResult) return false;
    finish(-2, 0);
    return true;
}

int fl_begin_shortcut_capture(void *handle, void (*callback)(int, int)) {
    fl_end_shortcut_capture();
    NSWindow *window = (__bridge NSWindow *)handle;
    if (!window || !callback) return 1;
    primary = -1;
    captureResult = callback;
    resignObserver = [NSNotificationCenter.defaultCenter addObserverForName:NSWindowDidResignKeyNotification
        object:window queue:nil usingBlock:^(NSNotification *note) { finish(-1, 0); }];
    monitor = [NSEvent addLocalMonitorForEventsMatchingMask:NSEventMaskKeyDown | NSEventMaskKeyUp
        handler:^NSEvent *(NSEvent *event) {
        if (NSApp.keyWindow != window) return event;
        if (event.type == NSEventTypeKeyDown) {
            if (primary < 0 && !event.isARepeat) {
                primary = event.keyCode;
                NSEventModifierFlags flags = event.modifierFlags;
                modifiers = ((flags & NSEventModifierFlagOption) ? 1 : 0) |
                    ((flags & NSEventModifierFlagControl) ? 2 : 0) |
                    ((flags & NSEventModifierFlagShift) ? 4 : 0) |
                    ((flags & NSEventModifierFlagCommand) ? 8 : 0);
            }
        } else if (event.keyCode == primary) {
            finish(primary == kVK_Escape ? -1 : primary, modifiers);
        }
        return nil;
    }];
    if (monitor) return 0;
    fl_end_shortcut_capture();
    return 1;
}
