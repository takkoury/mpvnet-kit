// Pure trajectory and cache tests. No window, libmpv or graphics device.
#include "../../src/danmaku/Timeline.h"
#include <cassert>
using namespace danmaku;

void invalid(std::string_view input) {
    try { parseEvents(input); }
    catch (const std::runtime_error&) { return; }
    assert(false);
}

// A slow one-pixel search is a test oracle for mixed heights, including
// partially overlapping bands occupied by disjoint horizontal trajectories.
void mixedHeights() {
    Lanes lanes;
    constexpr int limit = 178;
    lanes.reset(limit);
    std::vector<Motion> live;
    for (int i = 0; i < 2000; ++i) {
        double start = i / 8.0;
        std::erase_if(live, [&](const Motion& other) { return other.end <= start; });
        int w = 42 + (i * 23) % 131, h = 27 + (i * 37) % 48;
        float x = float(i * 137 % 890);
        Motion e{start, start + 1. + i % 5, x, i % 3 == 0 ? x : float((i * 41) % 890), w, h};
        bool bottom = i % 4 == 1 || i % 5 == 2;
        int expected = -1;
        for (int offset = 0; offset + h <= limit; ++offset) {
            int y = bottom ? limit - h - offset : offset;
            if (std::none_of(live.begin(), live.end(), [&](const Motion& other) {
                    return y < other.y + other.height && y + h > other.y && e.overlaps(other, 7);
                })) {
                expected = y;
                break;
            }
        }
        assert(lanes.place(e, bottom, 7) == (expected >= 0));
        if (expected >= 0) {
            assert(e.y == expected);
            live.push_back(e);
        }
    }
}

int main() {
    mixedHeights();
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
    assert(lanes.place(first, false, 7) && first.y == 0);
    assert(lanes.place(second, false, 7) && second.y == 0);
    assert(lanes.place(fixed, true, 7) && fixed.y == 1);
    assert(!lanes.place(reverse, false, 7));
    Motion later{12, 17, 450, 450, 100};
    assert(lanes.place(later, true, 7) && later.y == 1);

    // At 150% DPI, e.g. "来了！😀" can be one pixel taller than
    // "弹幕Ag" in Microsoft YaHei, and seven pixels taller in KaiTi.
    Motion plain{0, 5, 0, 0, 125, 60};
    Motion emoji{0, 5, 0, 0, 179, 61};
    Motion small{0, 5, 0, 0, 125, 53};
    for (bool bottom : {false, true}) {
        lanes.reset(121);
        assert(lanes.place(emoji, bottom, 7) && emoji.y == (bottom ? 60 : 0));
        assert(lanes.place(plain, bottom, 7) && plain.y == (bottom ? 0 : 61));
        assert(!lanes.place(small, bottom, 7));
        lanes.reset(113);
        assert(lanes.place(small, bottom, 7) && small.y == (bottom ? 60 : 0));
        assert(lanes.place(plain, !bottom, 7) && plain.y == (bottom ? 0 : 53));
    }
    lanes.reset(60);
    assert(!lanes.place(emoji, true, 7) && lanes.place(plain, false, 7));
    lanes.reset(61);
    assert(lanes.place(emoji, false, 7));
    Motion other{0, 5, 200, 200, 50, 53};
    assert(lanes.place(other, false, 7) && other.y == emoji.y);
    assert(availableHeight(70, .75, 6) == 46);
    lanes.reset(availableHeight(70, .75, 6));
    assert(!lanes.place(plain, false, 7));
    lanes.reset(availableHeight(88, .75, 6));
    assert(lanes.place(plain, false, 7));
    assert(availableHeight(10, .1, 6) == 0);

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
