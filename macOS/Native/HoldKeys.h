#pragma once

#include <stdbool.h>

typedef struct { int code, mods; } FLBinding;
typedef struct {
    FLBinding hold, previous, next;
    bool held, stopped;
    // Consume the matching repeat and key-up even after the reader hides or exits.
    bool owned[128];
} FLHoldKeys;

enum { FLNoAction, FLShow, FLHide, FLPrevious, FLNext, FLExit };
enum { FLEscapeKeyCode = 53 };
typedef struct { bool consume; int action; } FLHoldResult;

static inline bool fl_hold_owns_keys(const FLHoldKeys *state) {
    for (int code = 0; code < 128; ++code)
        if (state->owned[code]) return true;
    return false;
}

static inline FLHoldResult fl_hold_key(FLHoldKeys *state, int code, int mods, bool down, bool repeat) {
    FLHoldResult result = {false, FLNoAction};
    if (code < 0 || code >= 128) return result;
    if (state->owned[code]) {
        result.consume = true;
        if (!down) {
            state->owned[code] = false;
            if (code == state->hold.code && state->held) {
                state->held = false;
                result.action = FLHide;
            }
        }
        return result;
    }
    if (!down || repeat || state->stopped) return result;

    if (!state->held && code == state->hold.code && mods == state->hold.mods) {
        result.action = FLShow;
        state->held = true;
    } else if (state->held && code == FLEscapeKeyCode && (mods & state->hold.mods) == state->hold.mods) {
        state->held = false;
        state->stopped = true;
        result.action = FLExit;
    } else if (state->held && code == state->previous.code && mods == (state->hold.mods | state->previous.mods)) {
        result.action = FLPrevious;
    } else if (state->held && code == state->next.code && mods == (state->hold.mods | state->next.mods)) {
        result.action = FLNext;
    }
    if (result.action != FLNoAction) state->owned[code] = result.consume = true;
    return result;
}

static inline FLHoldResult fl_hold_flags(FLHoldKeys *state, int mods) {
    FLHoldResult result = {false, FLNoAction};
    if (state->held && (mods & state->hold.mods) != state->hold.mods) {
        state->held = false;
        result.action = FLHide;
    }
    return result;
}
