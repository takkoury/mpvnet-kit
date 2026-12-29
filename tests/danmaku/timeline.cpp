// Pure trajectory and cache tests. No window, libmpv or graphics device.
#include "../../src/danmaku/Timeline.h"
#include <cassert>
using namespace danmaku;

void invalid(std::string_view input) {
    try { parseEvents(input); }
    catch (const std::runtime_error&) { return; }
    assert(false);
}

int main() {
    auto events = parseEvents("KitDanmaku/1\n0.1\t0\t16777215\t25\t滚动\n"
                              "1\t7\t0\t25\t[]\n2\t3\t45\t18\t逆向\n");
    assert(events.size() == 2 && events[0].text == "滚动" && events[1].mode == 3);
    Style style;
    Style another = style;
    another.family = "楷体";
    assert(style != another);  // A new family invalidates the layout at the same size.
    style.color = false;
    assert(events[0].enabled(style) && !events[1].enabled(style));
    style.scroll = false;
    assert(!events[0].enabled(style));
    invalid("KitDanmaku/2\n");
    invalid("KitDanmaku/1\nnan\t0\t0\t25\tbad\n");
    invalid("KitDanmaku/1\n2\t0\t0\t25\tone\n1\t0\t0\t25\ttwo\n");
    invalid("KitDanmaku/1\n0\t8\t0\t25\tscript\n");
    invalid("KitDanmaku/1\n0\t1\t16777216\t25\tbad color\n");
    invalid("KitDanmaku/1\n0\t1\t0\t25\tbad\tcolumn\n");
    invalid("KitDanmaku/1\n0\t0\t0\t25\ttruncated");

    Motion first{0, 10, 1000, -100, 100};
    Motion second{2, 12, 1000, -100, 100};
    Motion fast{2, 12, 1000, -900, 900};
    Motion reverse{2, 12, -100, 1000, 100};
    Motion fixed{3, 8, 450, 450, 100};
    assert(first.at(5) == 450 && first.velocity() == -110);
    assert(!first.overlaps(second, 7) && first.overlaps(second, 150));
    assert(first.overlaps(fast, 7) && first.overlaps(reverse, 7) && first.overlaps(fixed, 7));
    Lanes lanes;
    lanes.reset(2);
    assert(lanes.place(first, false, 7) && first.row == 0);
    assert(lanes.place(second, false, 7) && second.row == 0);
    assert(lanes.place(fixed, true, 7) && fixed.row == 1);
    assert(!lanes.place(reverse, false, 7));
    Motion later{12, 17, 450, 450, 100};
    assert(lanes.place(later, false, 7) && later.row == 0);

    Clock clock;
    assert(clock.sync(3, 5, 1, true));
    assert(!clock.sync(3, 5.030, 1, false)); // within the same 24 fps frame
    assert(std::abs(clock.time(5.03) - 3.03) < .00001);
    assert(clock.sync(4, 6, 0, false));
    assert(clock.time(9) == 4);
    assert(clock.sync(4.04, 9, 0, false));
    assert(clock.sync(4.04, 10, 2, false));
    assert(std::abs(clock.time(11) - 6.04) < .00001);
    assert(clock.sync(99, 11, 2, true) && clock.time(12) == 101);
    assert(clock.sync(51, 12, 2, false) && clock.time(12) == 51);
}
