#include "overlay.hpp"

#include "app.hpp"
#include "host.hpp"
#include "prompts.hpp"
#include "ui.hpp"
#include "ui_i18n.hpp"

#include <SDL3/SDL_gamepad.h>
#include <SDL3/SDL_clipboard.h>

#include <algorithm>
#include <cstddef>
#include <cstdio>
#include <format>
#include <string>
#include <string_view>

namespace ui {
namespace {

const Rml::String kDocumentSource = R"RML(
<rml>
<head>
    <link type="text/rcss" href="res/rml/theme.rcss" />
    <link type="text/rcss" href="res/rml/global.rcss" />
    <link type="text/rcss" href="res/rml/overlay.rcss" />
</head>
<body>
    <perf-hud id="perf-hud"></perf-hud>
    <menu-notif-wrap id="menu-notif-wrap"></menu-notif-wrap>
    <toast-stack id="toast-stack"></toast-stack>
</body>
</rml>
)RML";

constexpr auto kMenuNotificationDuration = std::chrono::milliseconds(4500);

Rml::Element* create_toast(Rml::Element* parent, const Toast& toast) {
    auto* elem = append(parent, "toast");
    if (!toast.type.empty()) {
        elem->SetClass(toast.type, true);
    }
    {
        auto* heading = append(elem, "heading");
        append_text(append(heading, "toast-title"), toast.title);
        if (toast.type == "warning") {
            auto* icon = append(heading, "icon");
            icon->SetClass("warning", true);
        }
    }
    {
        auto* message = append(elem, "message");
        append_text(append(message, "toast-message-text"), toast.content);
    }
    {
        auto* progress = append(elem, "progress");
        progress->SetAttribute("value", 1.f);
    }
    return elem;
}

Rml::Element* create_menu_notification(Rml::Element* parent) {
    auto* elem = append(parent, "toast");
    elem->SetClass("menu-notification", true);

    std::string keyName = "F1";
    std::string keyIcon;
    if (app().bindings != nullptr) {
        const auto sc = app().bindings->key[int(::input::Action::OpenMenu)];
        std::string lbl = ::input::key_label(sc);
        if (!lbl.empty()) keyName = lbl;
        keyIcon = prompts::key_icon_path(sc);
    }
    if (keyIcon.empty()) {
        keyIcon = "res/prompts/kb_f1.png";
    }

    const prompts::DeviceKind padKind = prompts::connected_gamepad_kind();
    const bool hasPad = padKind != prompts::DeviceKind::Keyboard;

    auto* message = append(elem, "message");
    auto* row = append(message, "row");
    auto* prefix = append(row, "notification-prefix");
    append_text(prefix, i18n::pick("按 ", "按 ", "Press ", "押す: "));

    if (hasPad) {
        bool showedCustomPad = false;
        if (app().bindings != nullptr) {
            const auto& bound = app().bindings->pad[int(::input::Action::OpenMenu)];
            if (bound.kind != ::input::PadInput::Kind::None) {
                const auto icon = prompts::pad_input_icon_path(bound, padKind);
                const std::string fallback = ::input::pad_label(bound, SDL_GAMEPAD_TYPE_STANDARD);
                prompts::append_icon(prefix, icon, fallback.c_str());
                showedCustomPad = true;
            }
        }
        if (!showedCustomPad) {
            const char* zlFallback = padKind == prompts::DeviceKind::Switch ? "ZL" :
                                     padKind == prompts::DeviceKind::PlayStation ? "L2" : "LT";
            const char* zrFallback = padKind == prompts::DeviceKind::Switch ? "ZR" :
                                     padKind == prompts::DeviceKind::PlayStation ? "R2" : "RT";
            prompts::append_icon(prefix, prompts::pad_axis_icon_path(SDL_GAMEPAD_AXIS_LEFT_TRIGGER, true, padKind), zlFallback);
            append_text(prefix, "+");
            prompts::append_icon(prefix, prompts::pad_axis_icon_path(SDL_GAMEPAD_AXIS_RIGHT_TRIGGER, true, padKind), zrFallback);
        }
        append_text(prefix, " / ");
    }

    prompts::append_icon(prefix, keyIcon, keyName.c_str());
    append_text(prefix, i18n::pick(" 或鼠标移至顶部", " 或滑鼠移至頂部", " or move mouse to top", " / 上端カーソルで"));
    append_text(append(row, "notification-action"),
                i18n::pick(" 打开菜单", " 開啟選單", " to open menu", " メニューを開く"));

    return elem;
}

void remove_element(Rml::Element*& elem) noexcept {
    if (!elem) return;
    if (auto* parent = elem->GetParentNode()) parent->RemoveChild(elem);
    elem = nullptr;
}

}  // namespace

Overlay::Overlay() : Document(kDocumentSource, true, DocumentScope::Overlay) {
    mPerfHudElement = mDocument ? mDocument->GetElementById("perf-hud") : nullptr;
    listen(mDocument, Rml::EventId::Click, [](Rml::Event& event) {
        for (auto* element = event.GetTargetElement(); element; element = element->GetParentNode()) {
            if (!element->HasAttribute("debug-copy")) continue;
            const auto text = element->GetAttribute<Rml::String>("debug-copy", "");
            if (SDL_SetClipboardText(text.c_str())) set_text_content(element->QuerySelector("copy-label"), "已复制");
            event.StopPropagation();
            break;
        }
    });
    listen(mDocument, Rml::EventId::Transitionend, [this](Rml::Event& event) {
        auto* target = event.GetTargetElement();
        if (!target || target->HasAttribute("open")) return;
        if (target == mMenuNotificationElement) {
            mMenuNotificationPendingRemoval = true;
            return;
        }
        const auto it = std::find_if(mDisplayedToasts.begin(), mDisplayedToasts.end(),
                                     [target](const auto& d) { return d.element == target; });
        if (it != mDisplayedToasts.end()) {
            it->pendingRemoval = true;
            return;
        }
    });
}

void Overlay::update() {
    check_toasts();
    check_menu_notification();
    update_menu_notification();
    update_toasts();
    update_perf_hud();
    Document::update();
}

void Overlay::update_perf_hud() {
    if (!mPerfHudElement) return;

    const int32_t flags = app().settings.overlay_flags & 0x07;
    // 叠加层总开关关掉、游戏没在跑、或 3 个显示项全部取消勾选时,连空框都不留。
    const bool show =
        app().settings.show_perf_overlay && app().telemetry.game_running && flags != 0;
    mPerfHudElement->SetClass("visible", show);
    if (!show) return;

    const auto& t = app().telemetry;
    std::string hud;

    if ((flags & 0x01) != 0) {
        hud += std::format("Win: {}x{} | 3D: {}x ({}x{})",
                           t.win_width, t.win_height,
                           t.scale_3d, t.render_width_3d, t.render_height_3d);
    }
    if ((flags & 0x02) != 0) {
        if (!hud.empty()) hud += "<br/>";
        hud += std::format("FPS: {:.1f} | Frame: {:.1f}ms (Max {:.1f}ms)",
                           t.fps, t.frame_ms, t.max_frame_ms);
    }
    if ((flags & 0x04) != 0) {
        if (!hud.empty()) hud += "<br/>";
        hud += std::format("GPU: {:.1f}ms | Mem: {}MB", t.submit_ms, t.mem_mb);
    }
    if (hud.empty()) {
        // 没有任何可显示的叠加层内容:宁可不显示,也不留一个空框遮挡画面。
        mPerfHudElement->SetClass("visible", false);
        return;
    }
    mPerfHudElement->SetInnerRML(hud);
}

void Overlay::check_toasts() {
    auto& queue = get_toasts();
    Rml::Element* stack = mDocument ? mDocument->GetElementById("toast-stack") : nullptr;
    if (!stack) stack = mDocument;
    while (!queue.empty()) {
        Toast toast = std::move(queue.front());
        queue.pop_front();
        if (mMenuNotificationElement) {
            remove_element(mMenuNotificationElement);
            mMenuNotificationShownAt.reset();
            mMenuNotificationHideAt.reset();
            mMenuNotificationPendingRemoval = false;
        }
        // Replace existing non-menu toasts cleanly so multiple toasts never overlap on top of each other
        for (auto& existing : mDisplayedToasts) {
            remove_element(existing.element);
        }
        mDisplayedToasts.clear();
        Rml::Element* elem = create_toast(stack, toast);
        if (toast.type == "rmi-debug") {
            auto* label = append(elem, "copy-label");
            append_text(label, "复制调试信息");
            elem->SetAttribute("debug-copy", toast.content);
        }
        Rml::Element* prog = elem->QuerySelector("progress");
        elem->SetAttribute("open", true);
        mDisplayedToasts.push_back({elem, prog, clock::now(), toast.duration, false, {}});
    }
}

void Overlay::check_menu_notification() {
    if (!consume_menu_notification_request()) return;
    if (mMenuNotificationElement) {
        remove_element(mMenuNotificationElement);
    }
    Rml::Element* wrap = mDocument ? mDocument->GetElementById("menu-notif-wrap") : nullptr;
    if (!wrap) wrap = mDocument;
    mMenuNotificationElement = create_menu_notification(wrap);
    mMenuNotificationElement->SetAttribute("open", true);
    mMenuNotificationShownAt = clock::now();
    mMenuNotificationHideAt.reset();
    mMenuNotificationPendingRemoval = false;
}

void Overlay::update_menu_notification() {
    if (!mMenuNotificationElement || !mMenuNotificationShownAt) return;
    if (mMenuNotificationPendingRemoval) {
        remove_element(mMenuNotificationElement);
        mMenuNotificationShownAt.reset();
        mMenuNotificationHideAt.reset();
        mMenuNotificationPendingRemoval = false;
        return;
    }
    const auto now = clock::now();
    if (!mMenuNotificationHideAt && now - *mMenuNotificationShownAt >= kMenuNotificationDuration) {
        mMenuNotificationElement->RemoveAttribute("open");
        mMenuNotificationHideAt = now;
        if (!host::animations_enabled()) {
            remove_element(mMenuNotificationElement);
            mMenuNotificationShownAt.reset();
            mMenuNotificationHideAt.reset();
            mMenuNotificationPendingRemoval = false;
        }
    } else if (mMenuNotificationHideAt && now - *mMenuNotificationHideAt >= std::chrono::milliseconds(260)) {
        remove_element(mMenuNotificationElement);
        mMenuNotificationShownAt.reset();
        mMenuNotificationHideAt.reset();
        mMenuNotificationPendingRemoval = false;
    }
}

void Overlay::update_toasts() {
    const auto now = clock::now();
    for (auto it = mDisplayedToasts.begin(); it != mDisplayedToasts.end();) {
        auto& t = *it;
        const auto elapsed = now - t.shownAt;
        if (!t.hiding && t.progress && t.duration.count() > 0) {
            float rem = 1.0f - float(elapsed.count()) / float(t.duration.count());
            t.progress->SetAttribute("value", std::clamp(rem, 0.0f, 1.0f));
        }
        if (!t.hiding && t.duration.count() > 0 && elapsed >= t.duration && t.element && t.element->HasAttribute("open")) {
            t.element->RemoveAttribute("open");
            t.hiding = true;
            t.hideStartedAt = now;
            if (!host::animations_enabled()) {
                remove_element(t.element);
                it = mDisplayedToasts.erase(it);
                continue;
            }
        } else if (t.pendingRemoval || (t.hiding && now - t.hideStartedAt >= std::chrono::milliseconds(260))) {
            remove_element(t.element);
            it = mDisplayedToasts.erase(it);
            continue;
        }
        ++it;
    }
}

}  // namespace ui
