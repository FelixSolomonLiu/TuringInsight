// SPDX-License-Identifier: GPL-3.0-or-later
// Lightweight Linux X11 HUD companion reading TuringInsight shared memory ring.
#include "turing_abi.h"

#include <csignal>
#include <cstdio>
#include <unistd.h>
#include <X11/Xlib.h>

namespace ti_internal {
int32_t ShmReadLatest(ti_shm_snapshot_t* out_snapshot);
}

int main() {
    Display* dpy = XOpenDisplay(nullptr);
    if (!dpy) return 1;
    int screen = DefaultScreen(dpy);
    Window win = XCreateSimpleWindow(dpy, RootWindow(dpy, screen), 24, 24, 420, 34, 1,
        WhitePixel(dpy, screen), BlackPixel(dpy, screen));
    XStoreName(dpy, win, "TuringInsight HUD");
    XMapWindow(dpy, win);
    XFlush(dpy);

    for (int tick = 0; tick < 12000; ++tick) {
        ti_shm_snapshot_t snap{};
        if (ti_internal::ShmReadLatest(&snap) == TI_OK && snap.hud_visible == 0) {
            usleep(500000);
            continue;
        }
        usleep(250000);
    }

    XDestroyWindow(dpy, win);
    XCloseDisplay(dpy);
    return 0;
}
