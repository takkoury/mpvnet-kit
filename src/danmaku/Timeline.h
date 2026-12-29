#pragma once

#include <algorithm>
#include <charconv>
#include <cmath>
#include <cstdint>
#include <stdexcept>
#include <string>
#include <string_view>
#include <vector>

namespace danmaku {

struct Style {
    std::string family;
    double scale = 1, opacity = .95, fraction = .25;
    double scrolling = 10, fixed = 5;
    bool scroll = true, still = true, color = true;
    bool operator==(const Style&) const = default;
};

struct Bounds {
    int x, y, w, h, dpi;
    bool operator==(const Bounds&) const = default;
    float pixels() const { return dpi / 96.f; }
};

struct Comment {
    double start;
    int mode;
    uint32_t rgb;
    std::string text;
    bool moving() const { return mode == 0 || mode == 3; }
    bool enabled(const Style& style) const {
        return (moving() ? style.scroll : style.still) && (style.color || rgb == 0xffffff);
    }
};

template <class T> T numeric(std::string_view token) {
    T value{};
    auto end = token.data() + token.size();
    auto parsed = std::from_chars(token.data(), end, value);
    if (parsed.ec != std::errc() || parsed.ptr != end || !std::isfinite(double(value)))
        throw std::runtime_error("number");
    return value;
}

// The converter also caches positioned rows for ASS. They never become
// ordinary text and never execute as script. Times are in media seconds.
inline std::vector<Comment> parseEvents(std::string_view bytes) {
    if (bytes.size() > 8 * 1024 * 1024 || !bytes.starts_with("KitDanmaku/1\n"))
        throw std::runtime_error("format");
    bytes.remove_prefix(sizeof("KitDanmaku/1\n") - 1);
    auto take = [](std::string_view& record, char separator) {
        auto end = record.find(separator);
        if (end == record.npos) throw std::runtime_error("separator");
        auto token = record.substr(0, end);
        record.remove_prefix(end + 1);
        return token;
    };
    std::vector<Comment> data;
    size_t count = 0;
    double last = 0;
    while (!bytes.empty()) {
        auto row = take(bytes, '\n');
        double start = numeric<double>(take(row, '\t'));
        int mode = numeric<int>(take(row, '\t'));
        auto rgb = numeric<uint32_t>(take(row, '\t'));
        auto size = numeric<int>(take(row, '\t'));
        if (++count > 24000 || start < last || start > 86400 || rgb > 0xffffff || size < 1 || size > 200 ||
            row.empty() || row.size() > 4096 || row.find_first_of("\r\t\0", 0, 3) != row.npos)
            throw std::runtime_error("record");
        last = start;
        if (mode == 7) continue;
        if (mode < 0 || mode > 3 || row.size() > 768) throw std::runtime_error("mode");
        data.push_back({start, mode, rgb, std::string(row)});
    }
    return data;
}

struct Motion {
    double start, end;
    float x0, x1;
    int width, row = 0;

    float at(double t) const { return x0 + float((t - start) / (end - start)) * (x1 - x0); }
    float velocity() const { return (x1 - x0) / float(end - start); }

    // Horizontal distance is affine. Checking both ends of the common
    // interval catches overtaking, opposing directions and still comments.
    bool overlaps(const Motion& b, float gap) const {
        const double p = std::max(start, b.start), q = std::min(end, b.end);
        if (q <= p) return false;
        const float first = at(p) - b.at(p), last = at(q) - b.at(q);
        return !(std::min(first, last) >= b.width + gap || std::max(first, last) <= -(width + gap));
    }
};

class Lanes {
    std::vector<std::vector<Motion>> rows;
public:
    void reset(int count) { rows.clear(); rows.resize(count); }
    bool place(Motion& motion, bool bottom, float gap) {
        for (size_t i = 0; i < rows.size(); i++) {
            auto index = bottom ? rows.size() - 1 - i : i;
            auto& lane = rows[index];
            std::erase_if(lane, [&](const Motion& other) { return other.end <= motion.start; });
            if (std::any_of(lane.begin(), lane.end(), [&](const Motion& x) { return motion.overlaps(x, gap); }))
                continue;
            motion.row = int(index);
            lane.push_back(motion);
            return true;
        }
        return false;
    }
};

struct Clock {
    double anchor = 0, stamp = 0, speed = 0;
    double time(double now) const { return anchor + (now - stamp) * speed; }
    bool sync(double pts, double wall, double nextSpeed, bool seek) {
        // Do not quantize the compositor to the last decoded frame on a UI
        // notification. Always honor a paused frame-step or explicit seek.
        double delta = std::abs(pts - time(wall));
        if (!seek && speed == nextSpeed && delta <= (speed == 0 ? .001 : .110 * std::max(1., speed)))
            return false;
        stamp = wall;
        anchor = pts;
        speed = nextSpeed;
        return true;
    }
};
}  // namespace danmaku
