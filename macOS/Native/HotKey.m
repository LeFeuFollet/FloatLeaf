#import <Carbon/Carbon.h>
#include <stdbool.h>

extern bool fl_reject_reserved_capture(void);

static EventHotKeyRef hotKey;
static EventHandlerRef handler;
static void (*toggleReader)(void);

static OSStatus pressed(EventHandlerCallRef next, EventRef event, void *context) {
    EventHotKeyID key;
    OSStatus result = GetEventParameter(event, kEventParamDirectObject, typeEventHotKeyID,
                                        NULL, sizeof(key), NULL, &key);
    if (result != noErr || key.signature != 'FlLf' || key.id != 1)
        return eventNotHandledErr;
    if (!fl_reject_reserved_capture()) toggleReader();
    return noErr;
}

int FLInstallHotKey(void (*callback)(void)) {
    EventTypeSpec event = { kEventClassKeyboard, kEventHotKeyPressed };
    EventHotKeyID key = { 'FlLf', 1 };
    OSStatus result = InstallApplicationEventHandler(&pressed, 1, &event, NULL, &handler);
    if (result != noErr) return result;
    toggleReader = callback;
    return RegisterEventHotKey(kVK_ANSI_R, cmdKey | optionKey, key,
                               GetApplicationEventTarget(), 0, &hotKey);
}

void FLRemoveHotKey(void) {
    if (hotKey) UnregisterEventHotKey(hotKey);
    if (handler) RemoveEventHandler(handler);
    hotKey = NULL;
    handler = NULL;
    toggleReader = NULL;
}
