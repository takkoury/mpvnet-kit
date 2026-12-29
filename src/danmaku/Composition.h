#pragma once

#include <windows.h>
#include <wrl/client.h>
#include <d2d1_1.h>
#include <dwrite.h>
#include <dcomp.h>
#include <d3d11.h>
#include <map>
#include "Timeline.h"

namespace danmaku {
using Microsoft::WRL::ComPtr;

inline void check(HRESULT code) {
    if (FAILED(code)) throw std::runtime_error("composition");
}

struct Mask {
    float top = 0, bottom = 0;
    bool blocked = false;
    bool operator==(const Mask&) const = default;
};

class Composition {
    ComPtr<ID3D11Device> gpu;
    ComPtr<ID2D1Device> pens;
    ComPtr<IDWriteFactory> writer;
    ComPtr<IDCompositionDesktopDevice> compositor;
    ComPtr<IDCompositionTarget> target;
    ComPtr<IDCompositionVisual2> root;
    ComPtr<IDCompositionEffectGroup> alpha;
    ComPtr<IDWriteTextFormat> font;
    Bounds area{};
    Style style{};
    Mask mask{};
    float top = 0, pad = 0;
    int rowHeight = 0, available = 0;
    double last = -1;
    size_t next = 0;
    bool dirty = false;
    Lanes lanes;

    struct Label {
        ComPtr<IDWriteTextLayout> layout;
        int w = 0, h = 0;
    };
    struct Active {
        Motion motion;
        ComPtr<IDCompositionVisual2> visual;
        size_t pixels;
    };
    std::map<size_t, Active> visible;
    size_t pixels = 0;

    // A saved family can be missing after a portable installation is moved.
    // Resolve names only in DirectWrite's local collection, never as paths.
    std::wstring familyName() const {
        constexpr wchar_t fallback[] = L"Microsoft YaHei";
        const auto& name = style.family;
        if (name.empty() || name.size() > 512 || name == "Microsoft YaHei") return fallback;
        wchar_t wide[513]{};
        if (!MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, name.data(), int(name.size()), wide, 512))
            return fallback;
        ComPtr<IDWriteFontCollection> system;
        UINT32 index = 0;
        BOOL found = FALSE;
        if (FAILED(writer->GetSystemFontCollection(&system)) ||
            FAILED(system->FindFamilyName(wide, &index, &found)) || !found)
            return fallback;
        return wide;
    }

    Label measure(std::string_view text) {
        wchar_t buffer[768];
        int length = MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, text.data(), int(text.size()),
                                         buffer, int(std::size(buffer)));
        if (length <= 0) return {};
        Label label;
        check(writer->CreateTextLayout(buffer, length, font.Get(), 8192, 1024, &label.layout));
        DWRITE_TEXT_METRICS metrics{};
        check(label.layout->GetMetrics(&metrics));
        label.w = int(std::ceil(metrics.widthIncludingTrailingWhitespace + pad * 2));
        label.h = int(std::ceil(metrics.height + pad * 2));
        return label;
    }

    ComPtr<IDCompositionSurface> paint(const Label& label, uint32_t rgb) {
        ComPtr<IDCompositionSurface> tile;
        check(compositor->CreateSurface(label.w, label.h, DXGI_FORMAT_B8G8R8A8_UNORM,
                                        DXGI_ALPHA_MODE_PREMULTIPLIED, &tile));
        ComPtr<ID2D1DeviceContext> ctx;
        POINT delta{};
        check(tile->BeginDraw(nullptr, IID_PPV_ARGS(ctx.GetAddressOf()), &delta));
        try {
            ctx->SetDpi(96, 96);
            ctx->SetTransform(D2D1::Matrix3x2F::Translation(float(delta.x), float(delta.y)));
            ctx->Clear(D2D1::ColorF(0x000000U, 0.f));
            ctx->SetTextAntialiasMode(D2D1_TEXT_ANTIALIAS_MODE_GRAYSCALE);
            ComPtr<ID2D1SolidColorBrush> fg, border;
            check(ctx->CreateSolidColorBrush(D2D1::ColorF(rgb, 1.f), &fg));
            const int brightness = 3 * ((rgb >> 16) & 255) + 6 * ((rgb >> 8) & 255) + (rgb & 255);
            check(ctx->CreateSolidColorBrush(D2D1::ColorF(brightness < 600 ? 0xffffffU : 0x111020U, .76f), &border));
            float stroke = std::max(1.f, area.pixels() * float(style.scale));
            for (int i = 0; i < 8; i++) {
                float angle = i * .7853981634f;
                ctx->DrawTextLayout({pad + std::round(stroke * std::cos(angle)),
                                     pad + std::round(stroke * std::sin(angle))},
                                    label.layout.Get(), border.Get(), D2D1_DRAW_TEXT_OPTIONS_NO_SNAP);
            }
            ctx->DrawTextLayout({pad, pad}, label.layout.Get(), fg.Get(), D2D1_DRAW_TEXT_OPTIONS_NO_SNAP);
        } catch (...) {
            tile->EndDraw();
            throw;
        }
        check(tile->EndDraw());
        return tile;
    }

    void move(Active& item, double pos, double speed) {
        const Motion& e = item.motion;
        if (speed > 0 && e.x0 != e.x1 && e.end - pos > .001) {
            ComPtr<IDCompositionAnimation> animation;
            check(compositor->CreateAnimation(&animation));
            check(animation->AddCubic(0, e.at(pos), float(speed * e.velocity()), 0, 0));
            check(animation->End((e.end - pos) / speed, e.x1));
            check(item.visual->SetOffsetX(animation.Get()));
        } else {
            check(item.visual->SetOffsetX(e.at(pos)));
        }
        dirty = true;
    }

    void positionY(Active& item) {
        const auto& e = item.motion;
        const float y = top + e.y;
        // Keep whole labels clear of transient OSD, without interrupting
        // their horizontal motion or changing the other labels' positions.
        const bool fits = area.y + y >= mask.top && area.y + y + e.height <= mask.bottom;
        check(item.visual->SetOffsetY(fits ? y : -float(e.height)));
        dirty = true;
    }

    void enter(size_t index, const Comment& c, double pos, double speed) {
        if (!c.enabled(style) || visible.size() >= 128 || available < rowHeight) return;
        double end = c.start + (c.moving() ? style.scrolling : style.fixed);
        if (end <= pos) return;
        auto label = measure(c.text);
        size_t cost = size_t(label.w) * label.h;
        // Bound very long text and the live BGRA allocation even on large,
        // high-DPI displays. A skipped comment must not disable the renderer.
        if (!label.layout || label.w > 8192 || label.h > available || pixels + cost > 16 * 1024 * 1024)
            return;
        float center = (area.w - label.w) * .5f;
        Motion e{c.start, end, center, center, label.w, std::max(rowHeight, label.h)};
        if (c.mode == 0) { e.x0 = float(area.w); e.x1 = -float(label.w); }
        else if (c.mode == 3) { e.x0 = -float(label.w); e.x1 = float(area.w); }
        else if (center < 0) return;
        if (!lanes.place(e, c.mode == 2, 7.f * area.pixels())) return;

        auto tile = paint(label, c.rgb);
        Active item{e, {}, cost};
        check(compositor->CreateVisual(&item.visual));
        check(item.visual->SetContent(tile.Get()));
        positionY(item);
        move(item, pos, speed);
        check(root->AddVisual(item.visual.Get(), TRUE, nullptr));
        visible.emplace(index, std::move(item));
        pixels += cost;
    }

public:
    explicit Composition(HWND window) {
        check(D3D11CreateDevice(nullptr, D3D_DRIVER_TYPE_HARDWARE, nullptr, D3D11_CREATE_DEVICE_BGRA_SUPPORT,
                                nullptr, 0, D3D11_SDK_VERSION, &gpu, nullptr, nullptr));
        ComPtr<IDXGIDevice> dx;
        check(gpu.As(&dx));
        check(D2D1CreateDevice(dx.Get(), nullptr, &pens));
        check(DWriteCreateFactory(DWRITE_FACTORY_TYPE_SHARED, __uuidof(IDWriteFactory),
                                  reinterpret_cast<IUnknown**>(writer.GetAddressOf())));
        check(DCompositionCreateDevice2(pens.Get(), IID_PPV_ARGS(compositor.GetAddressOf())));
        check(compositor->CreateTargetForHwnd(window, TRUE, &target));
        check(compositor->CreateVisual(&root));
        check(compositor->CreateEffectGroup(&alpha));
        check(root->SetEffect(alpha.Get()));
        check(target->SetRoot(root.Get()));
    }
    ~Composition() {
        target->SetRoot(nullptr);
        compositor->Commit();
    }

    int height() const { return rowHeight; }
    void layout(Bounds b, const Style& options) {
        if (b == area && style == options) return;
        bool fontChanged = b.dpi != area.dpi || style.scale != options.scale || style.family != options.family;
        area = b;
        style = options;
        if (fontChanged) {
            font.Reset();
            float factor = area.pixels() * float(style.scale);
            check(writer->CreateTextFormat(familyName().c_str(), nullptr, DWRITE_FONT_WEIGHT_MEDIUM,
                  DWRITE_FONT_STYLE_NORMAL, DWRITE_FONT_STRETCH_NORMAL, 26.f * factor, L"zh-CN", &font));
            check(font->SetWordWrapping(DWRITE_WORD_WRAPPING_NO_WRAP));
            pad = std::ceil(2.3f * factor);
            // Minimum spacing for ordinary text. Mixed-script labels can
            // reserve extra height without changing the font or other rows.
            rowHeight = measure("弹幕Ag").h;
            if (rowHeight <= 0) throw std::runtime_error("metrics");
        }
        top = std::ceil(4.f * area.pixels());
        available = availableHeight(area.h, style.fraction, int(top));
        check(root->SetClip(D2D1::RectF(0, top, float(area.w), top + available)));
        check(root->SetOffsetX(float(area.x)));
        check(root->SetOffsetY(float(area.y)));
        check(alpha->SetOpacity(float(style.opacity)));
        last = -1;
    }

    void refresh(const std::vector<Comment>& data, double pos, double speed, bool restart, const Mask& bounds) {
        bool reset = last < 0 || pos < last - .001 || pos - last > 1 || mask.blocked != bounds.blocked;
        const bool maskChanged = mask != bounds;
        mask = bounds;
        if (reset) {
            check(root->RemoveAllVisuals());
            visible.clear();
            pixels = 0;
            lanes.reset(available);
            double since = pos - std::max(style.scrolling, style.fixed);
            auto first = std::lower_bound(data.begin(), data.end(), since,
                                          [](const Comment& e, double time) { return e.start < time; });
            next = size_t(first - data.begin());
            dirty = true;
        }
        if (!mask.blocked) {
            for (auto it = visible.begin(); it != visible.end();) {
                auto& item = it->second;
                if (pos >= item.motion.end) {
                    check(root->RemoveVisual(item.visual.Get()));
                    pixels -= item.pixels;
                    it = visible.erase(it);
                    dirty = true;
                } else {
                    if (maskChanged) positionY(item);
                    if (restart) move(item, pos, speed);
                    ++it;
                }
            }
            // Only shape and upload entries reaching the playhead. Scrolling
            // between arrivals is handled entirely by the Windows compositor.
            while (next < data.size() && data[next].start <= pos) {
                enter(next, data[next], pos, speed);
                ++next;
            }
        }
        last = pos;
        if (dirty) {
            check(compositor->Commit());
            dirty = false;
        }
    }
};
}  // namespace danmaku
