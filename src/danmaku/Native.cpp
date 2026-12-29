#include "Composition.h"
#include "MpvClient.h"
#include <chrono>
#include <filesystem>
#include <thread>

namespace danmaku {
namespace {
double now() {
    using namespace std::chrono;
    return duration<double>(steady_clock::now().time_since_epoch()).count();
}

struct Command {
    int serial = 0;
    std::string file;
    Style style;
    static Command read(const Value& node) {
        Command value{};
        if (node.format != Map) return value;
        const double id = node.field("serial").number();
        if (id < 1 || id > INT32_MAX || id != std::floor(id)) return value;
        value.serial = int(id);
        value.file = node.field("file").string();
        auto& s = value.style;
        s.family = node.field("font").string();
        s.scale = std::clamp(node.field("scale").number(1), .5, 2.);
        s.fraction = std::clamp(node.field("area").number(.25), .1, 1.);
        s.opacity = std::clamp(node.field("opacity").number(.95), 0., 1.);
        s.scrolling = std::clamp(node.field("scrolling").number(10), 1., 60.);
        s.fixed = std::clamp(node.field("fixed").number(5), 1., 60.);
        s.scroll = node.field("scroll").enabled();
        s.still = node.field("still").enabled();
        s.color = node.field("color").enabled();
        return value;
    }
};

struct File {
    HANDLE handle;
    ~File() { if (handle != INVALID_HANDLE_VALUE) CloseHandle(handle); }
};

std::vector<Comment> load(const std::string& name) {
    const auto prefix = "bilibili-" + std::to_string(GetCurrentProcessId()) + "-";
    if (!name.starts_with(prefix) || name.size() > 128 ||
        name.find_first_not_of("0123456789-", prefix.size()) != name.npos)
        throw std::runtime_error("name");
    wchar_t temp[32768];
    DWORD count = GetTempPathW(DWORD(std::size(temp)), temp);
    if (!count || count >= std::size(temp)) throw std::runtime_error("temp");
    auto path = std::filesystem::path(temp) / (name + ".events");
    // A switch can retire the request while we read its private cache.
    File input{CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_DELETE, nullptr,
                           OPEN_EXISTING, FILE_FLAG_OPEN_REPARSE_POINT | FILE_FLAG_SEQUENTIAL_SCAN, nullptr)};
    LARGE_INTEGER size{};
    if (input.handle == INVALID_HANDLE_VALUE || GetFileType(input.handle) != FILE_TYPE_DISK ||
        !GetFileSizeEx(input.handle, &size) || size.QuadPart < 1 || size.QuadPart > 8 * 1024 * 1024)
        throw std::runtime_error("size");
    std::string buffer(size_t(size.QuadPart), '\0');
    DWORD read = 0;
    if (!ReadFile(input.handle, buffer.data(), DWORD(buffer.size()), &read, nullptr) || read != buffer.size())
        throw std::runtime_error("read");
    return parseEvents(buffer);
}

Bounds videoArea(Client& client, HWND host, RECT rect) {
    // Pan/scan and zoom can produce negative margins. Keep the visible
    // portion, including correct offsets for ordinary letterboxing.
    return client.read("osd-dimensions", [&](const Value& osd) {
        auto margin = [&](const char* key) {
            return int(std::clamp(osd.field(key).number(), 0., 32768.));
        };
        int x = margin("ml"), y = margin("mt");
        int w = rect.right - x - margin("mr"), h = rect.bottom - y - margin("mb");
        int dpi = int(GetDpiForWindow(host));
        return Bounds{x, y, w, h, dpi ? dpi : 96};
    });
}

Mask occlusion(Client& client, float height) {
    Mask result = client.read("user-data/osc/margins", [&](const Value& osc) {
        return Mask{float(std::clamp(osc.field("t").number(), 0., 1.)) * height,
                    (1.f - float(std::clamp(osc.field("b").number(), 0., 1.))) * height, false};
    });
    for (auto name : {"user-data/mpvnet/track-selector/open", "user-data/mpv/console/open"})
        result.blocked |= client.read(name, [](const Value& v) { return v.enabled(); });
    double lines = client.read("user-data/mpvnet/feedback/message-lines",
                               [](const Value& v) { return v.number(); });
    if (lines <= 0) {
        lines = client.read("osd-msg1", [](const Value& value) {
            auto text = value.string();
            return text.empty() ? 0. : 1. + double(std::count(text.begin(), text.end(), '\n'));
        });
    }
    if (lines > 0) result.top = std::max(result.top, height * float(std::min(1., .03 + .052 * lines)));
    return result;
}

struct Changes {
    bool quit = false, command = false, end = false, state = false;
    bool geometry = false, mask = false, time = false, seek = false;
    void consume(const Event& e) {
        switch (e.kind) {
        case Shutdown: quit = true; break;
        case StartFile: case EndFile: end = true; break;
        case Loaded: case Video: case Restart: state = geometry = true; break;
        case Seek: seek = state = true; break;
        case Overflow: command = geometry = mask = state = seek = true; break;
        case Property:
            command |= e.id == Request;
            geometry |= e.id == Geometry;
            mask |= e.id == Occlusion;
            state |= e.id == State;
            time |= e.id == Time;
            break;
        }
    }
};

class Session {
    Client& client;
    HWND host;
    std::unique_ptr<Composition> graphics;
    std::vector<Comment> data;
    Command current;
    Bounds area{};
    Mask mask{};
    Clock clock{};
    std::string published;
    int retired = 0;
    bool hidden = false;

    void report(std::string status) {
        if (status == published) return;
        client.report(status.c_str());
        published = std::move(status);
    }
    void stop() {
        retired = std::max(retired, current.serial);
        if (current.serial) client.activate(false);
        graphics.reset();
        std::vector<Comment>().swap(data);
        area = {};
        current = {};
        clock = {};
        hidden = false;
    }
    void update(Changes change) {
        if (change.end) {
            stop();
            report("idle");
        }
        if (change.command) {
            Command next = client.read(requestKey, Command::read);
            if (!next.serial) {
                stop();
                report("idle");
                return;
            }
            if (next.serial <= retired) return;
            if (next.file != current.file) {
                stop();
                current = std::move(next);
                data = load(current.file);
                if (data.empty()) throw std::runtime_error("empty");
                client.activate(true);
                change.seek = true;
            } else {
                current = std::move(next);
            }
            change.geometry = change.state = true;
        }
        if (!current.serial) return;
        RECT rect{};
        bool minimized = IsIconic(host) || !IsWindowVisible(host) || !GetClientRect(host, &rect) ||
                         rect.right < 32 || rect.bottom < 32;
        if (minimized != hidden) change.geometry = true;
        hidden = minimized;
        if (!change.command && !change.geometry && !change.mask && !change.state && !change.time) return;
        if (!graphics) {
            graphics = std::make_unique<Composition>(host);
            change.geometry = change.seek = change.state = true;
        }
        if (!hidden && (change.geometry || !area.w)) {
            area = videoArea(client, host, rect);
            if (area.w > 16384 || area.h > 16384 || area.dpi < 48 || area.dpi > 768)
                throw std::runtime_error("dimensions");
            if (area.w < 16 || area.h < 16) {
                area = {};
                graphics.reset();
            } else {
                graphics->layout(area, current.style);
            }
            change.mask = true;
        }
        if (change.mask) mask = occlusion(client, float(rect.bottom));
        double nextSpeed = clock.speed;
        if (change.state || change.seek) {
            bool stopped = client.flag("pause") || client.flag("core-idle") || client.flag("seeking") ||
                           client.flag("paused-for-cache") || client.flag("eof-reached") || client.flag("idle-active");
            nextSpeed = stopped ? 0 : client.number("speed", 1);
            if (client.read("play-direction", [](const Value& v) { return v.string() == "backward"; }))
                nextSpeed = 0;
        }
        double pts = client.number("time-pos", -1), wall = now();
        bool reset = clock.sync(std::max(0., pts), wall, nextSpeed, change.seek);
        Mask visible = mask;
        visible.blocked |= hidden || pts < 0;
        if (graphics && area.w) graphics->refresh(data, clock.time(wall), clock.speed, reset, visible);
        if (change.command || change.mask || reset || change.geometry) {
            report("active:" + std::to_string(current.serial) + ":" + std::to_string(area.w) + "x" +
                   std::to_string(area.h) + ":" + std::to_string(area.dpi) + ":" +
                   std::to_string(graphics ? graphics->height() : 0) + (clock.speed ? ":run" : ":paused") +
                   (visible.blocked ? ":hidden" : ":visible"));
        }
    }
public:
    Session(Client& c, HWND window) : client(c), host(window) {}
    void run() {
        client.start();
        report("idle");
        for (;;) {
            Changes change;
            // No timer, time subscription or graphics device when inactive.
            for (int i = 0; i < 128; ++i) {
                auto event = client.wait(i ? 0 : (current.serial ? .25 : -1.));
                if (!event.kind) break;
                change.consume(event);
                if (change.quit) return;
            }
            if (!IsWindow(host)) return;
            try {
                update(change);
            } catch (...) {
                auto id = current.serial;
                stop();
                report("failed:" + std::to_string(id));
            }
        }
    }
};

void worker(HWND host, std::shared_ptr<Client> client) noexcept {
    HRESULT init = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
    try {
        check(init);
        Session(*client, host).run();
    } catch (...) {
        client->report("unavailable");
    }
    if (SUCCEEDED(init)) CoUninitialize();
}
}  // namespace
}  // namespace danmaku

extern "C" __declspec(dllexport) int AttachDanmaku(HWND host, void* player) noexcept {
    try {
        DWORD pid = 0;
        if (!GetWindowThreadProcessId(host, &pid) || pid != GetCurrentProcessId() || !player) return -1;
        auto client = std::make_shared<danmaku::Client>(player);
        std::thread(danmaku::worker, host, client).detach();
        return 0;
    } catch (...) {
        return -1;
    }
}
