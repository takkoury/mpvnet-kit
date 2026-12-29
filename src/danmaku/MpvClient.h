#pragma once

#include <windows.h>
#include <cstring>
#include <memory>
#include "Timeline.h"

namespace danmaku {
// Minimal x64 libmpv client ABI. Use only exported functions of the player's
// already loaded core. Do not start a second mpv or access host internals.
enum Format { None = 0, String = 1, Flag = 3, Int64 = 4, Double = 5, Node = 6, Map = 8 };
enum Kind { Shutdown = 1, StartFile = 6, EndFile = 7, Loaded = 8, Video = 17,
            Seek = 20, Restart = 21, Property = 22, Overflow = 24 };
enum Subscription : uint64_t { Time = 1, State, Geometry, Request, Occlusion };
struct Event { int kind, error; uint64_t id; void* data; };
struct Value;
struct Fields { int count; Value* values; char** names; };
struct Value {
    union { char* text; double real; int64_t integer; int flag; Fields* fields; };
    int format;
    const Value& field(const char* key) const {
        if (format == Map && fields)
            for (int i = 0; i < fields->count; ++i)
                if (!std::strcmp(fields->names[i], key)) return fields->values[i];
        static const Value empty{};
        return empty;
    }
    std::string string() const { return format == String && text ? text : ""; }
    bool enabled() const { return format == Flag && flag; }
    double number(double fallback = 0) const {
        if (format == Int64) return double(integer);
        return format == Double && std::isfinite(real) ? real : fallback;
    }
};
static_assert(sizeof(void*) == 8 && sizeof(Event) == 24 && sizeof(Value) == 16 && sizeof(Fields) == 24);

constexpr const char* requestKey = "user-data/mpvnet/danmaku/request";
constexpr const char* surfaceKey = "user-data/mpvnet/danmaku/surface";

class Client {
    HMODULE library = GetModuleHandleW(L"libmpv-2.dll");
    template <typename T> T find(const char* name) {
        auto ptr = library ? GetProcAddress(library, name) : nullptr;
        if (!ptr) throw std::runtime_error(name);
        T result{};
        static_assert(sizeof(result) == sizeof(ptr));
        std::memcpy(&result, &ptr, sizeof(result));
        return result;
    }
    void* (*create)(void*, const char*) = find<decltype(create)>("mpv_create_client");
    void (*destroy)(void*) = find<decltype(destroy)>("mpv_destroy");
    Event* (*waitEvent)(void*, double) = find<decltype(waitEvent)>("mpv_wait_event");
    int (*observe)(void*, uint64_t, const char*, int) = find<decltype(observe)>("mpv_observe_property");
    int (*unobserve)(void*, uint64_t) = find<decltype(unobserve)>("mpv_unobserve_property");
    int (*get)(void*, const char*, int, void*) = find<decltype(get)>("mpv_get_property");
    void (*freeNode)(Value*) = find<decltype(freeNode)>("mpv_free_node_contents");
    int (*set)(void*, const char*, const char*) = find<decltype(set)>("mpv_set_property_string");
    void* handle;

    void watch(const char* key, Subscription id, Format format = None) {
        if (observe(handle, id, key, format) < 0) throw std::runtime_error(key);
    }
public:
    explicit Client(void* player) : handle(create(player, "KitDanmaku")) {
        if (!handle) throw std::runtime_error("client");
    }
    Client(const Client&) = delete;
    ~Client() { destroy(handle); }

    Event wait(double timeout) { return *waitEvent(handle, timeout); }
    void start() { watch(requestKey, Request, Node); }
    void activate(bool active) {
        if (!active) {
            for (auto id : {Time, State, Geometry, Occlusion}) unobserve(handle, id);
            return;
        }
        watch("time-pos", Time, Double);
        for (auto key : {"speed", "pause", "core-idle", "seeking", "paused-for-cache",
                         "eof-reached", "idle-active", "play-direction"})
            watch(key, State);
        for (auto key : {"osd-dimensions", "display-hidpi-scale", "fullscreen"}) watch(key, Geometry);
        for (auto key : {"user-data/osc/margins", "user-data/mpvnet/track-selector/open",
                         "user-data/mpv/console/open", "user-data/mpvnet/feedback/message-lines", "osd-msg1"})
            watch(key, Occlusion, Node);
    }
    double number(const char* key, double fallback = 0) {
        double v = 0;
        return get(handle, key, Double, &v) >= 0 && std::isfinite(v) ? v : fallback;
    }
    bool flag(const char* key) {
        int value = 0;
        return get(handle, key, Flag, &value) >= 0 && value != 0;
    }
    template <class Read> auto read(const char* key, Read parse) {
        struct Result {
            Value value;
            void (*release)(Value*);
            ~Result() { release(&value); }
        } result{{}, freeNode};
        if (get(handle, key, Node, &result.value) < 0) result.value = {};
        return parse(result.value);
    }
    void report(const char* state) noexcept { set(handle, surfaceKey, state); }
};
}  // namespace danmaku
