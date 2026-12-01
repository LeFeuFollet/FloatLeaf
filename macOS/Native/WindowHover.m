#import <AppKit/AppKit.h>

// Both values use AppKit screen coordinates, including on mixed-scale monitors.
int fl_pointer_in_window(void *handle) {
    NSWindow *window = (__bridge NSWindow *)handle;
    return NSPointInRect(NSEvent.mouseLocation, window.frame);
}

int fl_mouse_button_down(void) {
    return NSEvent.pressedMouseButtons != 0;
}

void fl_conceal_window(void *handle, int concealed) {
    NSWindow *window = (__bridge NSWindow *)handle;
    window.ignoresMouseEvents = concealed != 0;
    window.alphaValue = concealed ? 0.0 : 1.0;
}
