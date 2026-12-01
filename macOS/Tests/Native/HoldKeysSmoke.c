#include "../../Native/HoldKeys.h"

enum { Q = 12, C = 8, J = 38, L = 37, Shift = 4, Option = 1 };

static int firstFailure;
static void check(FLHoldResult result, bool consumed, int action, int line)
{
    if (!firstFailure && (result.consume != consumed || result.action != action)) firstFailure = line;
}
#define expect(result, consumed, action) check(result, consumed, action, __LINE__)
int main(void)
{
    static FLHoldKeys keys = { .hold = { Q, Option }, .previous = { J, 0 }, .next = { L, 0 } };
    expect(fl_hold_key(&keys, Q, 0, true, false), false, FLNoAction); // Q alone
    expect(fl_hold_key(&keys, Q, 0, false, false), false, FLNoAction); // Q alone up
    expect(fl_hold_key(&keys, L, 0, true, false), false, FLNoAction); // page key while hidden
    expect(fl_hold_key(&keys, L, 0, false, false), false, FLNoAction); // page key up while hidden
    expect(fl_hold_key(&keys, FLEscapeKeyCode, 0, true, false), false, FLNoAction);

    expect(fl_hold_key(&keys, Q, Option, true, false), true, FLShow); // Option+Q
    // An Escape press that began in the foreground app keeps its repeat and key-up.
    expect(fl_hold_key(&keys, FLEscapeKeyCode, Option, true, true), false, FLNoAction);
    expect(fl_hold_key(&keys, FLEscapeKeyCode, Option, false, false), false, FLNoAction);
    expect(fl_hold_key(&keys, Q, Option, true, true), true, FLNoAction); // repeating hold key
    expect(fl_hold_key(&keys, J, Option, true, false), true, FLPrevious); // previous
    expect(fl_hold_key(&keys, J, Option, true, true), true, FLNoAction); // repeating previous
    expect(fl_hold_key(&keys, J, Option, false, false), true, FLNoAction); // previous up
    expect(fl_hold_key(&keys, L, Option, true, false), true, FLNext); // next
    expect(fl_hold_flags(&keys, 0), false, FLHide); // release Option first
    expect(fl_hold_key(&keys, L, 0, false, false), true, FLNoAction); // release page key after hiding
    expect(fl_hold_key(&keys, Q, 0, false, false), true, FLNoAction); // finish hold press
    expect(fl_hold_key(&keys, J, 0, true, false), false, FLNoAction); // J returns to foreground
    expect(fl_hold_key(&keys, J, 0, false, false), false, FLNoAction); // foreground receives J up

    expect(fl_hold_key(&keys, Q, Option, true, false), true, FLShow);
    expect(fl_hold_key(&keys, L, Option, true, false), true, FLNext);
    expect(fl_hold_key(&keys, FLEscapeKeyCode, Option, true, false), true, FLExit);
    expect(fl_hold_flags(&keys, 0), false, FLNoAction); // exits to the book instead of hiding it
    expect(fl_hold_key(&keys, Q, 0, true, true), true, FLNoAction);
    expect(fl_hold_key(&keys, FLEscapeKeyCode, 0, true, true), true, FLNoAction);
    expect(fl_hold_key(&keys, J, 0, true, false), false, FLNoAction);
    expect(fl_hold_key(&keys, J, 0, false, false), false, FLNoAction);
    expect(fl_hold_key(&keys, Q, 0, false, false), true, FLNoAction);
    expect(fl_hold_key(&keys, L, 0, false, false), true, FLNoAction);
    if (!fl_hold_owns_keys(&keys)) return __LINE__;
    expect(fl_hold_key(&keys, FLEscapeKeyCode, 0, false, false), true, FLNoAction);
    if (fl_hold_owns_keys(&keys)) return __LINE__;
    expect(fl_hold_key(&keys, Q, Option, true, false), false, FLNoAction);
    expect(fl_hold_key(&keys, Q, Option, false, false), false, FLNoAction);

    keys.stopped = false;
    keys.hold = (FLBinding){ C, 0 };
    keys.next = (FLBinding){ L, Shift };
    expect(fl_hold_key(&keys, C, 0, true, false), true, FLShow); // single C
    expect(fl_hold_key(&keys, L, 0, true, false), false, FLNoAction); // incomplete page shortcut
    expect(fl_hold_key(&keys, L, 0, false, false), false, FLNoAction); // incomplete page shortcut up
    expect(fl_hold_flags(&keys, Shift), false, FLNoAction); // hold stays visible with added Shift
    expect(fl_hold_key(&keys, L, Shift, true, false), true, FLNext); // custom Shift+L
    expect(fl_hold_key(&keys, C, Shift, false, false), true, FLHide); // release C first
    expect(fl_hold_key(&keys, L, Shift, false, false), true, FLNoAction); // custom page key after hiding
    expect(fl_hold_key(&keys, C, 0, true, false), true, FLShow);
    expect(fl_hold_key(&keys, FLEscapeKeyCode, 0, true, false), true, FLExit);
    expect(fl_hold_key(&keys, FLEscapeKeyCode, 0, false, false), true, FLNoAction);
    expect(fl_hold_key(&keys, C, 0, false, false), true, FLNoAction);
    return firstFailure;
}
