#include "settings_window.hpp"

#include "app.hpp"
#include "bool_button.hpp"
#include "button.hpp"
#include "modal.hpp"
#include "number_button.hpp"
#include "pane.hpp"
#include "slider.hpp"
#include "string_button.hpp"
#include "ui.hpp"
#include "ui_i18n.hpp"

#include <SDL3/SDL.h>
#include <SDL3/SDL_gamepad.h>
#include <SDL3/SDL_keyboard.h>
#include <SDL3/SDL_timer.h>
#include <algorithm>
#include <cctype>
#include <cmath>
#include <cstddef>
#include <cstdio>
#include <cstdlib>
#include <format>
#include <functional>
#include <iterator>
#include <string>
#include <vector>

namespace ui {
namespace {

// 设置窗口内的页签序号(0 起)。
constexpr int kControlsTabIndex = 3;
constexpr int kDebugTabIndex = 4;
constexpr int kGeneralTabIndex = 5;

// 抓键超时与手柄轴触发阈值(与独立 ControlsWindow 完全一致)。
constexpr Uint64 kCaptureTimeoutMs = 8000;
constexpr int kAxisCaptureThreshold = 22000;
// 调试遥测文本的刷新间隔(毫秒)。
constexpr Uint64 kTelemetryRefreshMs = 200;


Mm2rUiSettings& cfg() { return app().settings; }

bool sRestartPromptOpen = false;

void apply_live() {
    apply_scale();
    app().emit(MM2R_ACT_SETTINGS_CHANGED);
}

void commit() {
    apply_live();
}

// 按键绑定提交:先把绑定回写到 settings,再通知宿主。
void commit_bindings() {
    app().sync_settings_from_bindings();
    app().emit(MM2R_ACT_SETTINGS_CHANGED);
}

SDL_Gamepad* first_gamepad() {
    int count = 0;
    SDL_JoystickID* ids = SDL_GetGamepads(&count);
    SDL_Gamepad* res = nullptr;
    if (ids && count > 0) {
        res = SDL_GetGamepadFromID(ids[0]);
        if (!res) res = SDL_OpenGamepad(ids[0]);
    }
    SDL_free(ids);
    return res;
}

SDL_GamepadType gamepad_type() {
    SDL_Gamepad* pad = first_gamepad();
    return pad ? SDL_GetGamepadType(pad) : SDL_GAMEPAD_TYPE_STANDARD;
}

Rml::String gamepad_name() {
    SDL_Gamepad* pad = first_gamepad();
    const char* n = pad ? SDL_GetGamepadName(pad) : nullptr;
    return n ? Rml::String(n) : Rml::String(i18n::pick("未检测到手柄", "未偵測到手把", "No gamepad detected", "コントローラー未接続"));
}

Rml::String key_text(SDL_Scancode sc) {
    std::string t = ::input::key_label(sc);
    if (t == "Return") t = "Enter";
    return t.empty() ? Rml::String(i18n::pick("未绑定", "未綁定", "Unbound", "未設定")) : Rml::String(t);
}

Rml::String pad_text(const ::input::PadInput& p) {
    std::string t = ::input::pad_label(p, gamepad_type());
    return t.empty() ? Rml::String(i18n::pick("未绑定", "未綁定", "Unbound", "未設定")) : Rml::String(t);
}

const char* control_action_name(::input::Action a) {
    using A = ::input::Action;
    switch (a) {
    case A::Up: return i18n::pick("方向 上", "方向 上", "D-Pad Up", "十字キー 上");
    case A::Down: return i18n::pick("方向 下", "方向 下", "D-Pad Down", "十字キー 下");
    case A::Left: return i18n::pick("方向 左", "方向 左", "D-Pad Left", "十字キー 左");
    case A::Right: return i18n::pick("方向 右", "方向 右", "D-Pad Right", "十字キー 右");
    case A::A: return "A";
    case A::B: return "B";
    case A::X: return "X";
    case A::Y: return "Y";
    case A::L: return "L";
    case A::R: return "R";
    case A::Select: return "SELECT";
    case A::Start: return "START";
    case A::OpenMenu: return i18n::pick("打开菜单", "開啟選單", "Open Menu", "メニューを開く");
    case A::Fullscreen: return i18n::pick("切换全屏", "切換全螢幕", "Fullscreen", "フルスクリーン");
    case A::FastForward: return i18n::pick("快进 / 加速", "快進 / 加速", "Fast Forward", "早送り");
    case A::SlotSave: return i18n::pick("即时存档：保存", "即時存檔：保存", "Save State: Save", "ステート保存");
    case A::SlotLoad: return i18n::pick("即时存档：读取", "即時存檔：讀取", "Save State: Load", "ステート読込");
    case A::SlotPrev: return i18n::pick("即时存档：上一槽位", "即時存檔：上一槽位", "Save State: Prev Slot", "ステート：前のスロット");
    case A::SlotNext: return i18n::pick("即时存档：下一槽位", "即時存檔：下一槽位", "Save State: Next Slot", "ステート：次のスロット");
    default: return "";
    }
}

const char* layout_label(int layout) {
    switch (layout) {
    case 4: return i18n::pick("左右并排（横屏）", "左右並排（橫屏）", "Side-by-Side (Landscape)", "左右並び（横画面）");
    case 5: return i18n::pick("画中画叠加 (角落叠加)", "畫中畫疊加 (角落疊加)", "Corner Overlay (PiP)", "ピクチャーインピクチャー");
    case 0: return i18n::pick("上下并排", "上下並排", "Stacked (Even)", "上下表示");
    case 1: return i18n::pick("仅上屏", "僅上螢幕", "Top Screen Only", "上画面のみ");
    case 2: return i18n::pick("仅下屏", "僅下螢幕", "Bottom Screen Only", "下画面のみ");
    case 3: return i18n::pick("自动主屏", "自動主螢幕", "Auto", "自動");
    default: return i18n::pick("左右并排（横屏）", "左右並排（橫屏）", "Side-by-Side (Landscape)", "左右並び（横画面）");
    }
}

const char* small_pos_label(int pos) {
    switch (pos) {
    case 0: return i18n::pick("居上", "居上", "Top", "上側");
    case 1: return i18n::pick("居中", "居中", "Center", "中央");
    case 2: return i18n::pick("居下", "居下", "Bottom", "下側");
    default: return i18n::pick("居中", "居中", "Center", "中央");
    }
}

const char* pip_corner_label(int corner) {
    switch (corner) {
    case 0: return i18n::pick("左上角 (默认)", "左上角 (預設)", "Top-Left", "左上");
    case 1: return i18n::pick("右上角", "右上角", "Top-Right", "右上");
    case 2: return i18n::pick("左下角", "左下角", "Bottom-Left", "左下");
    case 3: return i18n::pick("右下角", "右下角", "Bottom-Right", "右下");
    default: return i18n::pick("左上角 (默认)", "左上角 (預設)", "Top-Left", "左上");
    }
}

const char* pip_size_label(int size) {
    switch (size) {
    case 6: return i18n::pick("极小 (12%)", "極小 (12%)", "Tiny (12%)", "極小 (12%)");
    case 7: return i18n::pick("超小 (16%)", "超小 (16%)", "X-Small (16%)", "超小 (16%)");
    case 8: return i18n::pick("较小 (20%)", "較小 (20%)", "Mini (20%)", "小さめ (20%)");
    case 0: return i18n::pick("小 (25%)", "小 (25%)", "Small (25%)", "小 (25%)");
    case 1: return i18n::pick("中 (33%)", "中 (33%)", "Medium (33%)", "中 (33%)");
    case 2: return i18n::pick("大 (42%)", "大 (42%)", "Large (42%)", "大 (42%)");
    case 3: return i18n::pick("特大 (52%)", "特大 (52%)", "X-Large (52%)", "特大 (52%)");
    case 4: return i18n::pick("超大 (62%)", "超大 (62%)", "2X-Large (62%)", "超大 (62%)");
    case 5: return i18n::pick("极大 (72%)", "極大 (72%)", "Max (72%)", "最大 (72%)");
    default: return i18n::pick("中 (33%)", "中 (33%)", "Medium (33%)", "中 (33%)");
    }
}

const char* aspect_label(int margin_width) {
    switch (margin_width) {
    case 0: return i18n::pick("原版 4:3 (0 px)", "原版 4:3 (0 px)", "Original 4:3 (0 px)", "オリジナル 4:3 (0 px)");
    case 26: return i18n::pick("宽屏 16:10 (26 px)", "寬螢幕 16:10 (26 px)", "Widescreen 16:10 (26 px)", "ワイド 16:10 (26 px)");
    case 43: return i18n::pick("宽屏 16:9 (43 px)", "寬螢幕 16:9 (43 px)", "Widescreen 16:9 (43 px)", "ワイド 16:9 (43 px)");
    case 64: return i18n::pick("超宽扩展 (64 px)", "超寬擴展 (64 px)", "Ultrawide (64 px)", "ウルトラワイド (64 px)");
    default: return i18n::pick("自定义边距", "自訂邊距", "Custom Margin", "カスタム余白");
    }
}


const char* filter_label(int filter) {
    switch (filter) {
    case 0: return i18n::pick("自动", "自動", "Auto", "自動");
    case 1: return i18n::pick("像素点对点 (最近邻)", "像素點對點 (最近鄰)", "Pixel (Nearest)", "ドット絵 (ニアレスト)");
    case 2: return i18n::pick("平滑过滤 (线性)", "平滑過濾 (線性)", "Smooth (Linear)", "スムース (リニア)");
    case 3: return i18n::pick("锐化 (Sharp)", "銳化 (Sharp)", "Sharp", "シャープ");
    case 4: return i18n::pick("扫描线 (CRT)", "掃描線 (CRT)", "Scanline (CRT)", "スキャンライン");
    case 5: return i18n::pick("LCD 子像素", "LCD 子畫素", "LCD Subpixel", "LCD サブピクセル");
    case 6: return i18n::pick("NDS 色彩校正", "NDS 色彩校正", "NDS Color", "NDS 色補正");
    case 7: return i18n::pick("亮度/对比度", "亮度/對比", "Brightness/Contrast", "明るさ/コントラスト");
    case 8: return i18n::pick("饱和度", "飽和度", "Saturation", "彩度");
    case 9: return i18n::pick("NTSC 渗色", "NTSC 滲色", "NTSC Bleed", "NTSC にじみ");
    case 10: return i18n::pick("强锐化", "強銳化", "Ultra Sharp", "強シャープ");
    case 11: return i18n::pick("DMG 绿屏", "DMG 綠屏", "DMG Green", "DMG グリーン");
    case 12: return i18n::pick("高清增强", "高清增強", "HD Enhance", "HD エンハンス");
    default: return i18n::pick("自动", "自動", "Auto", "自動");
    }
}

const char* ff_speed_label(int speed) {
    switch (speed) {
    case 0: return "2x";
    case 1: return "4x";
    case 2: return i18n::pick("不限速 (Max)", "不限速 (Max)", "Unlimited", "無制限");
    default: return "2x";
    }
}

const char* render_scale_label(int scale) {
    switch (scale) {
    case 1: return i18n::pick("1× (256×192 原版)", "1× (256×192 原版)", "1× (256×192 Original)", "1× (256×192 オリジナル)");
    case 2: return i18n::pick("2× (512×384)", "2× (512×384)", "2× (512×384)", "2× (512×384)");
    case 3: return i18n::pick("3× (768×576)", "3× (768×576)", "3× (768×576)", "3× (768×576)");
    case 4:
    default: return i18n::pick("4× (1024×768 推荐)", "4× (1024×768 推薦)", "4× (1024×768 Recommended)", "4× (1024×768 推奨)");
    }
}

void show_help(Pane& rightPane, const Rml::String& text) {
    rightPane.clear();
    rightPane.add_text(text);
}

template <typename Ref>
void bool_row(Pane& left, Pane& right, Rml::String key, Ref getRef, Rml::String help,
              std::function<bool()> isDisabled = {}) {
    auto disabled = isDisabled;
    auto& row = left.add_child<BoolButton>(BoolButton::Props{
        .key = std::move(key),
        .getValue = [getRef] { return getRef(cfg()) != 0; },
        .setValue = [getRef](bool v) {
            getRef(cfg()) = v ? 1 : 0;
            commit();
        },
        .isDisabled = std::move(isDisabled),
        .isModified = [] { return false; },
    });
    auto onFocus = [&right, help, disabled = std::move(disabled)](Rml::Event&) {
        if (!disabled || !disabled()) {
            show_help(right, help);
        }
    };
    row.listen(Rml::EventId::Focus, onFocus);
    row.listen(Rml::EventId::Mouseover, onFocus);
}

// 叠加层显示项:直接读写 overlay_flags 的单个 bit,改完立即生效。
void overlay_flag_row(Pane& left, Pane& right, Rml::String key, int32_t bit, Rml::String help) {
    auto& row = left.add_child<BoolButton>(BoolButton::Props{
        .key = std::move(key),
        .getValue = [bit] { return (cfg().overlay_flags & bit) != 0; },
        .setValue = [bit](bool v) {
            if (v) {
                cfg().overlay_flags |= bit;
            } else {
                cfg().overlay_flags &= ~bit;
            }
            cfg().overlay_flags &= 0x07;
            commit();
        },
        .isModified = [] { return false; },
    });
    auto onFocus = [&right, help](Rml::Event&) { show_help(right, help); };
    row.listen(Rml::EventId::Focus, onFocus);
    row.listen(Rml::EventId::Mouseover, onFocus);
}

}  // namespace

SettingsWindow::SettingsWindow() {
    snapshot_restart_settings();
    build_tabs();
}

void SettingsWindow::snapshot_restart_settings() {
    mInitialRenderScale3D = cfg().render_scale_3d;
}

void SettingsWindow::show() {
    Window::show();
    // 每次打开设置窗口都重新记录「需重启」项初值,关闭时据此判断是否需要询问重启。
    snapshot_restart_settings();
}

void SettingsWindow::hide(bool close) {
    // 关闭设置窗口时自动取消抓键,避免事件捕获状态泄漏到游戏输入。
    cancel_capture();
    mControlsPane = nullptr;
    mDebugText = nullptr;

    const bool needsRestart = close && cfg().render_scale_3d != mInitialRenderScale3D;
    if (needsRestart) {
        // 先更新初值,避免同一批改动重复弹窗。
        snapshot_restart_settings();
    }

    Window::hide(close);

    if (needsRestart) {
        show_restart_prompt();
    }
}

void SettingsWindow::update() {
    const int activeTab = mTabBar ? mTabBar->active_tab_index() : -1;

    if (mCapture) {
        const bool onControlsTab = activeTab == kControlsTabIndex;
        // 离开「按键设置」页签、或抓键超时,立即取消抓键并把该行显示恢复原状。
        if (!onControlsTab || SDL_GetTicks() >= mCapture->deadlineMs) {
            cancel_capture();
            if (onControlsTab) {
                refresh_controls_pane();
            }
        }
    }

    // 页签切走后对应的 DOM 已被 clear_content() 释放,指针必须立刻失效,防止悬垂访问。
    if (activeTab != kControlsTabIndex) {
        mControlsPane = nullptr;
    }
    if (activeTab != kDebugTabIndex) {
        mDebugText = nullptr;
    }

    // 「调试」页签:定时刷新实时遥测文本(FPS / 帧耗时 / PC / DISPCNT / 多边形 / VRAM ...)。
    if (mDebugText != nullptr && SDL_GetTicks() - mLastTelemetryRefreshMs >= kTelemetryRefreshMs) {
        mLastTelemetryRefreshMs = SDL_GetTicks();
        refresh_debug_telemetry();
    }

    Window::update();


    if (mLanguageRebuildPending) {
        mLanguageRebuildPending = false;
        rebuild_for_language();
        // 最后一个页签(索引 5)就是「通用 · 语言」。
        set_active_tab(kGeneralTabIndex);
    }
}

void SettingsWindow::show_restart_prompt() {
    if (sRestartPromptOpen) {
        return;
    }
    sRestartPromptOpen = true;

    const auto dismiss = [](Modal& modal) {
        sRestartPromptOpen = false;
        modal.pop();
    };

    push_document(std::make_unique<Modal>(Modal::Props{
        .title = i18n::pick("需要重启生效", "需要重啟生效", "Restart Required", "再起動が必要です"),
        .bodyText = i18n::pick(
            "部分设置需要重启才能生效。现在重启游戏吗？",
            "部分設定需要重新啟動才能生效。現在重新啟動遊戲嗎？",
            "Some changes require a restart. Restart the game now?",
            "設定の反映には再起動が必要です。今すぐ再起動しますか？"),
        .actions = {
            ModalAction{
                .label = i18n::pick("稍后重启", "稍後重啟", "Later", "後で再起動"),
                .onPressed = [dismiss](Modal& modal) {
                    play_sound(kSoundWindowClose);
                    dismiss(modal);
                },
            },
            ModalAction{
                .label = i18n::pick("立即重启", "立即重啟", "Restart Now", "今すぐ再起動"),
                .onPressed = [dismiss](Modal& modal) {
                    play_sound(kSoundClick);
                    dismiss(modal);
                    app().emit(MM2R_ACT_RESTART_APP);
                },
            },
        },
        .onDismiss = dismiss,
        .icon = "question-mark",
    }));
}

void SettingsWindow::rebuild_for_language() {
    const int prevTab = (mTabBar && mTabBar->active_tab_index() >= 0) ? mTabBar->active_tab_index() : 0;
    if (mTabBar) {
        mTabBar->clear_tabs();
    }
    clear_content();
    build_tabs();
    if (mTabBar) {
        mTabBar->set_active_tab(prevTab);
    }
}


int SettingsWindow::active_tab_index() const noexcept {
    return mTabBar ? mTabBar->active_tab_index() : -1;
}

void SettingsWindow::build_tabs() {
    add_tab(i18n::pick("显示布局", "顯示佈局", "Display Layout", "画面レイアウト"),
            [this](Rml::Element* c) { build_display_tab(c); });
    add_tab(i18n::pick("画质性能", "畫質效能", "Quality / Performance", "画質・性能"),
            [this](Rml::Element* c) { build_quality_tab(c); });
    add_tab(i18n::pick("音频", "音訊", "Audio", "オーディオ"),
            [this](Rml::Element* c) { build_audio_tab(c); });
    add_tab(i18n::pick("按键设置", "按鍵設定", "Controls", "操作設定"),
            [this](Rml::Element* c) { build_controls_tab(c); });
    add_tab(i18n::pick("调试", "除錯", "Debug", "デバッグ"),
            [this](Rml::Element* c) { build_debug_tab(c); });
    add_tab(i18n::pick("通用 · 语言", "通用 · 語言", "General · Language", "一般・言語"),
            [this](Rml::Element* c) { build_general_tab(c); });
}

void SettingsWindow::build_display_tab(Rml::Element* content) {
    auto& left = add_child<Pane>(content, Pane::Type::Controlled);
    auto& right = add_child<Pane>(content, Pane::Type::Uncontrolled);

    // Screen Layout
    {
        auto help = Rml::String(i18n::pick(
            "选择双屏排列方式（快捷键 F2）：左右横屏、画中画角落叠加、上下并排、单屏或自动切换。",
            "選擇雙螢幕排列方式（快捷鍵 F2）：左右橫屏、畫中畫角落疊加、上下並排、單螢幕或自動切換。",
            "Choose how the DS top and bottom screens are arranged (F2 cycles modes).",
            "上下2画面のレイアウトを選択します（F2で切替）。"));

        auto& btn = left.add_select_button({
            .key = i18n::pick("屏幕布局", "螢幕佈局", "Screen Layout", "画面レイアウト"),
            .getValue = [] { return Rml::String(layout_label(cfg().screen_layout)); },
        });
        left.register_control(btn, right, [help](Pane& pane) {
            for (int mode : {4, 5, 0, 1, 2, 3}) {
                auto& opt = pane.add_button({
                    .text = layout_label(mode),
                    .isSelected = [mode] { return cfg().screen_layout == mode; },
                });
                opt.on_pressed([mode] {
                    play_sound(kSoundClick);
                    cfg().screen_layout = mode;
                    commit();
                });
            }
            pane.add_text(help);
        });
    }

    // Horizontal Split Ratio + small-screen vertical position (Side-by-Side only).
    // Stored with a +151 / +1 bias so 0 means "field absent" for old hosts.
    {
        auto help = Rml::String(i18n::pick(
            "左右并排（横屏）时按滑条比例缩放上屏和下屏：-150~150，0 为两屏等大，往左滑上屏变大、下屏变小（最大 3:1），往右滑相反。下方选择较小那块屏幕的垂直位置，贴边可减少黑边占用。仅在横屏布局下生效。",
            "左右並排（橫屏）時按滑條比例縮放上螢幕和下螢幕：-150~150，0 為兩屏等大，往左滑上螢幕變大、下螢幕變小（最大 3:1），往右滑相反。下方選擇較小那塊螢幕的垂直位置，貼邊可減少黑邊佔用。僅在橫屏配置下生效。",
            "In Side-by-Side (Landscape) mode, scale the top and bottom screens: -150..150, 0 is equal, slider left makes the top screen larger (up to 3:1), slider right does the opposite. Pick the vertical position of the smaller screen below; edge alignment reduces unused black space. Only applies to the Side-by-Side layout.",
            "左右並び（横画面）では上下画面の表示比率を調整します。-150〜150、0は同等、左へスライドすると上画面が大きく（最大3:1）、右へスライドするとその逆です。下で小さい画面の垂直位置を選べます。横画面レイアウトのみ有効です。"));

        auto& splitRow = left.add_child<NumberButton>(NumberButton::Props{
            .key = i18n::pick("横屏双屏比例", "橫屏雙屏比例", "Side-by-Side Ratio", "横画面の比率"),
            .getValue = [] { return std::clamp(cfg().horizontal_split_bias, 1, 301) - 151; },
            .setValue = [](int v) {
                cfg().horizontal_split_bias = std::clamp(v + 151, 1, 301);
                commit();
            },
            .isDisabled = [] { return cfg().screen_layout != 4; },
            .min = -150,
            .max = 150,
            .step = 5,
        });
        left.register_control(splitRow, right, [help](Pane& pane) {
            pane.add_child<Slider>(Slider::Props{
                .min = -150,
                .max = 150,
                .step = 1,
                .getValue = [] { return std::clamp(cfg().horizontal_split_bias, 1, 301) - 151; },
                .setValue = [](int v) {
                    cfg().horizontal_split_bias = std::clamp(v + 151, 1, 301);
                    apply_live();
                },
                .commit = [] { commit(); },
                .isDisabled = [] { return cfg().screen_layout != 4; },
            });
            pane.add_text(i18n::pick("小屏位置", "小螢幕位置", "Small screen position", "小画面の位置"));
            for (int pos : {0, 1, 2}) {
                auto& opt = pane.add_button({
                    .text = small_pos_label(pos),
                    .isSelected = [pos] { return std::clamp(cfg().horizontal_small_pos_bias, 1, 3) - 1 == pos; },
                });
                opt.on_pressed([pos] {
                    play_sound(kSoundClick);
                    cfg().horizontal_small_pos_bias = pos + 1;
                    apply_live();
                });
            }
            pane.add_text(help);
        });
    }

    // PiP Corner (Corner Overlay)
    {
        auto help = Rml::String(i18n::pick(
            "当屏幕布局为“画中画叠加”时，设置下屏（或主副切换后的另一块屏幕）叠放在主屏幕的哪个角落（参考 Egg of Time 方案）。",
            "當螢幕佈局為「畫中畫疊加」時，設定下屏（或主副切換後的另一塊螢幕）疊放在主螢幕的哪個角落。",
            "Corner where the bottom screen is overlaid in Corner Overlay (PiP) mode.",
            "ピクチャーインピクチャー時の下画面の配置位置を設定します。"));

        auto& btn = left.add_select_button({
            .key = i18n::pick("下屏叠加位置", "下屏疊加位置", "PiP Corner", "下画面位置"),
            .getValue = [] { return Rml::String(pip_corner_label(cfg().pip_corner)); },
        });
        left.register_control(btn, right, [help](Pane& pane) {
            for (int corner : {0, 1, 2, 3}) {
                auto& opt = pane.add_button({
                    .text = pip_corner_label(corner),
                    .isSelected = [corner] { return cfg().pip_corner == corner; },
                });
                opt.on_pressed([corner] {
                    play_sound(kSoundClick);
                    cfg().pip_corner = corner;
                    commit();
                });
            }
            pane.add_text(help);
        });
    }

    // PiP Size (Corner Overlay)
    {
        auto help = Rml::String(i18n::pick(
            "调整画中画叠加下屏的尺寸比例（12% ~ 72%）；开启“叠加视口位置优化”时，超出黑边宽度的较大档位会自然延伸覆盖到主屏边缘。点击下屏区域仍可直接触发下屏触摸。",
            "調整畫中畫疊加下屏的尺寸比例（12% ~ 72%）；開啟「疊加視口位置最佳化」時，超出黑邊寬度的較大檔位會自然延伸覆蓋到主螢幕邊緣。",
            "Size ratio of the overlaid bottom screen in Corner Overlay mode (12%–72%). Larger sizes extend from the sidebar onto the main screen edge. Clicking inside it still maps to DS touch.",
            "下画面のサイズ倍率（12%〜72%）を設定します。大きいサイズは黒帯からメイン画面端へ重なります。"));

        auto& btn = left.add_select_button({
            .key = i18n::pick("下屏叠加大小", "下屏疊加大小", "PiP Size", "下画面サイズ"),
            .getValue = [] { return Rml::String(pip_size_label(cfg().pip_size)); },
        });
        left.register_control(btn, right, [help](Pane& pane) {
            for (int sz : {6, 7, 8, 0, 1, 2, 3, 4, 5}) {
                auto& opt = pane.add_button({
                    .text = pip_size_label(sz),
                    .isSelected = [sz] { return cfg().pip_size == sz; },
                });
                opt.on_pressed([sz] {
                    play_sound(kSoundClick);
                    cfg().pip_size = sz;
                    commit();
                });
            }
            pane.add_text(help);
        });
    }

    // PiP border width (Corner Overlay)
    {
        auto help = Rml::String(i18n::pick(
            "调整画中画叠加时副屏四周黑边的宽度（-32~32 像素，默认 0）：正值向外扩展黑边；0 不画黑边；负值从外向内裁剪副屏画面，裁掉的外围不再显示，剩余画面放大铺满原位置。改的是 PC 实际像素，窗口缩放后数值不变；仅在画中画叠加布局下生效。",
            "調整畫中畫疊加時副螢幕四周黑邊的寬度（-32~32 像素，預設 0）：正值向外擴展黑邊；0 不畫黑邊；負值從外往內裁剪副螢幕畫面，裁掉的外圍不再顯示，剩餘畫面放大填滿原位置。改的是 PC 實際像素，視窗縮放後數值不變；僅在畫中畫疊加配置下生效。",
            "Width of the black border around the overlaid screen in Corner Overlay (-32..32 px, default 0): positive values expand the border outward; 0 draws no border; negative values crop the picture inward from its outer edges and zoom the remaining image to fill the original PiP rectangle. Values are physical window pixels and do not scale with the window. Only applies to Corner Overlay.",
            "ピクチャーインピクチャー時に重ねた画面の周囲の黒縁幅（-32〜32 ピクセル、既定 0）。正値は外側へ黒縁を広げ、0 は黒縁なし、負値は外側から内側へ画面を切り抜き、残った部分を元の領域いっぱいに拡大表示します。ウィンドウの物理ピクセル単位で、レイアウトは Corner Overlay のみ有効です。"));
        auto& row = left.add_child<NumberButton>(NumberButton::Props{
            .key = i18n::pick("下屏叠加黑边", "下屏疊加黑邊", "PiP Border Width", "下画面の縁取り幅"),
            .getValue = [] { return std::clamp(cfg().pip_border_width_bias, 1, 65) - 33; },
            .setValue = [](int v) {
                cfg().pip_border_width_bias = std::clamp(v + 33, 1, 65);
                commit();
            },
            .isDisabled = [] { return cfg().screen_layout != 5; },
            .min = -32,
            .max = 32,
            .step = 1,
            .suffix = " px",
        });
        left.register_control(row, right, [help](Pane& pane) {
            pane.add_child<Slider>(Slider::Props{
                .min = -32,
                .max = 32,
                .step = 1,
                .suffix = " px",
                .getValue = [] { return std::clamp(cfg().pip_border_width_bias, 1, 65) - 33; },
                .setValue = [](int v) {
                    cfg().pip_border_width_bias = std::clamp(v + 33, 1, 65);
                    apply_live();
                },
                .commit = [] { commit(); },
                .isDisabled = [] { return cfg().screen_layout != 5; },
            });
            pane.add_text(help);
        });
    }

    bool_row(left, right,
        i18n::pick("叠加视口位置优化", "疊加視口位置最佳化", "Optimize Overlay Position", "オーバーレイ位置の最適化"),
        [](auto& s) -> int32_t& { return s.pip_prefer_outside; },
        i18n::pick(
            "开启后，画中画叠加会自动把下屏视口优先放到外侧黑边中，避免遮挡上屏；空间不足时回退到所选角落。\n按 F12 可针对当前画面调整并绑定布局：左键拖动移动，右键拖动缩放；Q/E 调下屏不透明度，Z/C 调上屏不透明度，方向键微调；Ctrl+C 复制布局，Ctrl+V 粘贴布局。之后同一画面出现时自动应用，离开后自动还原。\n关闭后停用整套自动定位：不再匹配或动态切换已录制的布局，F12 编辑也暂停，恢复原始画中画及所选角落。已保存的布局不会被删除，重新开启后恢复自动匹配。",
            "開啟後，畫中畫疊加會自動把下屏視口優先放到外側黑邊中，避免遮擋上螢幕；空間不足時會退回所選角落。\n按 F12 可針對目前畫面調整並綁定版面：左鍵拖曳移動，右鍵拖曳縮放；Q/E 調下屏不透明度，Z/C 調上屏不透明度，方向鍵微調；Ctrl+C 複製版面，Ctrl+V 貼上版面。之後同一畫面出現時自動套用，離開後自動還原。\n關閉後停用整套自動定位：不再比對或動態切換已錄製的版面，F12 編輯也暫停，恢復原始畫中畫及所選角落。已儲存的版面不會被刪除，重新開啟後恢復自動比對。",
            "On: Corner Overlay automatically places the bottom-screen viewport in the outer black sidebars when space allows, keeping the main screen clear; if space is insufficient it falls back to the chosen corner.\nPress F12 to fine-tune the layout for the current screen: left-drag to move, right-drag to resize; Q/E adjusts bottom opacity and Z/C adjusts top opacity; arrow keys nudge; Ctrl+C copies the layout and Ctrl+V pastes it. A bound layout is applied automatically when that screen appears and restored when it leaves.\nOff disables the entire automatic positioning feature: recorded layouts are not matched or switched, F12 editing is suspended, and the original PiP in the chosen corner is used. Saved layouts are kept and automatic matching resumes when turned back on.",
            "オンにすると、ピクチャーインピクチャー表示では外側の黒帯に下画面を優先配置し、メイン画面を遮らないようにします。余白が足りない場合は選択した隅へ戻ります。\nF12 で現在の画面に合わせてレイアウトを調整・保存できます。左ドラッグで移動、右ドラッグでサイズ変更、Q/E で下画面の不透明度、Z/C で上画面の不透明度、方向キーで微調整、Ctrl+C でコピー、Ctrl+V で貼り付け。同じ画面が表示されると自動適用され、消えると元に戻ります。\nオフにすると自動配置機能全体が無効になり、記録済みレイアウトの照合・動的切替と F12 編集を停止し、元のピクチャーインピクチャーと選択した隅に戻ります。保存済みレイアウトは削除されず、再びオンにすると自動照合を再開します。"),
        [] { return cfg().screen_layout != 5; });

    bool_row(left, right,
        i18n::pick("交换双屏位置 (F3)", "交換雙螢幕位置 (F3)", "Swap Screens (F3)", "上下画面入替 (F3)"),
        [](auto& s) -> int32_t& { return s.swap_screens; },
        i18n::pick("对调主屏幕与副屏幕的位置（左右并排为左右对调，画中画为两块屏幕互换）。",
                   "對調主螢幕與副螢幕的位置。",
                   "Swap top and bottom screens across Horizontal, Stacked, Single, and PiP modes (shortcut F3).",
                   "上画面と下画面の表示位置を入れ替えます (F3)。"));

    // Filter（上屏）
    {
        auto help = Rml::String(i18n::pick(
            "选择上屏画面滤镜（快捷键 F4）：自动、像素点对点、平滑线性，以及锐化 / 扫描线 / LCD 子像素 / NDS 色彩校正 / 亮度对比度 / 饱和度 / NTSC 渗色 / 强锐化 / DMG 绿屏 / 高清增强。后处理只作用于游戏画面，菜单 UI 不受影响。亮度对比度与饱和度以 50 为中性，其余滤镜 0 为关闭、100 最强。",
            "選擇上螢幕畫面濾鏡（快捷鍵 F4）：自動、像素點對點、平滑線性，以及銳化 / 掃描線 / LCD 子畫素 / NDS 色彩校正 / 亮度對比 / 飽和度 / NTSC 滲色 / 強銳化 / DMG 綠屏 / 高清增強。後處理只作用於遊戲畫面，選單 UI 不受影響。亮度對比與飽和度以 50 為中性，其餘濾鏡 0 為關閉、100 最強。",
            "Top screen filter (shortcut F4): Auto, Pixel, Smooth, plus Sharp / Scanline / LCD / NDS Color / Brightness / Saturation / NTSC / Ultra Sharp / DMG / HD Enhance. Post filters affect the game image only; menus stay untouched. Brightness and Saturation are neutral at 50; others 0=off, 100=strongest.",
            "上画面のフィルタを選択します (F4)：自動、ドット絵、スムース、シャープ / スキャンライン / LCD / NDS 色補正 / 明るさ / 彩度 / NTSC / 強シャープ / DMG / HD。後処理はゲーム画面のみ。明るさと彩度は 50 が中性、他は 0 でオフ・100 で最強です。"));

        auto& btn = left.add_select_button({
            .key = i18n::pick("滤镜 (上屏, F4)", "濾鏡 (上螢幕, F4)", "Filter (Top, F4)", "フィルタ (上画面, F4)"),
            .getValue = [] { return Rml::String(filter_label(cfg().graphics_filter)); },
        });
        left.register_control(btn, right, [help](Pane& pane) {
            for (int flt : {0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12}) {
                auto& opt = pane.add_button({
                    .text = filter_label(flt),
                    .isSelected = [flt] { return cfg().graphics_filter == flt; },
                });
                opt.on_pressed([flt] {
                    play_sound(kSoundClick);
                    cfg().graphics_filter = flt;
                    commit();
                });
            }
            pane.add_text(i18n::pick("滤镜强度", "濾鏡強度", "Filter strength", "フィルタ強度"));
            pane.add_child<Slider>(Slider::Props{
                .min = 0,
                .max = 100,
                .step = 5,
                .suffix = "%",
                .getValue = [] { return cfg().filter_strength; },
                .setValue = [](int v) {
                    cfg().filter_strength = std::clamp(v, 0, 100);
                    apply_live();
                },
                .commit = [] { commit(); },
                .isDisabled = [] { return cfg().graphics_filter < 3; },
            });
            pane.add_text(help);
        });
    }

    // Filter（下屏独立）
    {
        auto help = Rml::String(i18n::pick(
            "下屏独立滤镜：默认自动（不额外处理）。可与上屏设置不同，例如上屏用锐化、下屏用 NDS 色彩校正。自动 / 像素 / 平滑不参与后处理。",
            "下螢幕獨立濾鏡：預設自動（不額外處理）。可與上螢幕設定不同，例如上螢幕用銳化、下螢幕用 NDS 色彩校正。自動 / 像素 / 平滑不參與後處理。",
            "Independent bottom screen filter: Auto by default. Can differ from the top screen, e.g. Sharp on top and NDS Color on bottom. Auto / Pixel / Smooth are not post-processed.",
            "下画面の独立フィルタ：既定は自動。上画面と異なる設定が可能です。自動 / ドット絵 / スムースは後処理対象外です。"));

        auto& btn = left.add_select_button({
            .key = i18n::pick("滤镜 (下屏)", "濾鏡 (下螢幕)", "Filter (Bottom)", "フィルタ (下画面)"),
            .getValue = [] { return Rml::String(filter_label(cfg().bottom_filter)); },
        });
        left.register_control(btn, right, [help](Pane& pane) {
            for (int flt : {0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12}) {
                auto& opt = pane.add_button({
                    .text = filter_label(flt),
                    .isSelected = [flt] { return cfg().bottom_filter == flt; },
                });
                opt.on_pressed([flt] {
                    play_sound(kSoundClick);
                    cfg().bottom_filter = flt;
                    commit();
                });
            }
            pane.add_text(i18n::pick("下屏滤镜强度", "下螢幕濾鏡強度", "Bottom filter strength", "下画面フィルタ強度"));
            pane.add_child<Slider>(Slider::Props{
                .min = 0,
                .max = 100,
                .step = 5,
                .suffix = "%",
                .getValue = [] { return cfg().bottom_filter_strength; },
                .setValue = [](int v) {
                    cfg().bottom_filter_strength = std::clamp(v, 0, 100);
                    apply_live();
                },
                .commit = [] { commit(); },
                .isDisabled = [] { return cfg().bottom_filter < 3; },
            });
            pane.add_text(help);
        });
    }

    bool_row(left, right,
        i18n::pick("全屏显示", "全螢幕顯示", "Fullscreen", "フルスクリーン"),
        [](auto& s) -> int32_t& { return s.fullscreen; },
        i18n::pick("切换全屏 / 窗口模式（快捷键 F11）。",
                   "切換全螢幕 / 視窗模式（快捷鍵 F11）。",
                   "Toggle borderless fullscreen mode (shortcut: F11).",
                   "フルスクリーンとウィンドウ表示を切り替えます (F11)。"));

    // Aspect Ratio Preset (sets margin_width)
    {
        auto help = Rml::String(i18n::pick(
            "一键切换主屏画面比例（通过扩展两侧 3D 视野而非拉伸画面）：原版 4:3 (0px)、16:10 (26px)、16:9 (43px) 或 64px 超宽。",
            "一鍵切換主螢幕畫面比例（透過擴展兩側 3D 視野而非拉伸畫面）：原版 4:3 (0px)、16:10 (26px)、16:9 (43px) 或 64px 超寬。",
            "Quickly switch main screen aspect ratio by expanding 3D side margins without stretching: 4:3 (0px), 16:10 (26px), 16:9 (43px), or 64px.",
            "3D描画の左右視野を拡張してアスペクト比を切り替えます（4:3 / 16:10 / 16:9 / 64px）。"));
        auto& btn = left.add_select_button({
            .key = i18n::pick("画面比例 (16:9扩展)", "畫面比例 (16:9擴展)", "Aspect Ratio", "アスペクト比"),
            .getValue = [] { return Rml::String(aspect_label(cfg().margin_width)); },
        });
        left.register_control(btn, right, [help](Pane& pane) {
            for (int mw : {0, 43, 26, 64}) {
                auto& opt = pane.add_button({
                    .text = aspect_label(mw),
                    .isSelected = [mw] { return cfg().margin_width == mw; },
                });
                opt.on_pressed([mw] {
                    play_sound(kSoundClick);
                    cfg().margin_width = mw;
                    commit();
                });
            }
            pane.add_text(help);
        });
    }

    // Side margin width
    {
        auto help = Rml::String(i18n::pick(
            "微调扩展 3D/2D 两侧视野边距像素 (0 = 标准 4:3，43 = 16:9，最多 64 像素)。",
            "微調擴展 3D/2D 兩側視野邊距像素 (0 = 標準 4:3，43 = 16:9，最多 64 像素)。",
            "Fine-tune extra 3D side margin width rendered outside standard 256px (0 = 4:3, 43 = 16:9, up to 64px).",
            "標準256pxの左右に追加描画するワイド余白幅を微調整します (0〜64px、43=16:9)。"));
        auto& btn = left.add_child<NumberButton>(NumberButton::Props{
            .key = i18n::pick("宽屏侧边距", "寬螢幕側邊距", "Side Margin Width", "ワイド余白幅"),
            .getValue = [] { return cfg().margin_width; },
            .setValue = [](int v) {
                cfg().margin_width = std::clamp(v, 0, 64);
                commit();
            },
            .min = 0,
            .max = 64,
            .step = 1,
            .suffix = " px",
        });
        auto onFocus = [&right, help](Rml::Event&) { show_help(right, help); };
        btn.listen(Rml::EventId::Focus, onFocus);
        btn.listen(Rml::EventId::Mouseover, onFocus);
    }

    show_help(right, i18n::pick("调整显示布局、全屏与宽屏边距设置。",
                                "調整顯示佈局、全螢幕與寬螢幕邊距設定。",
                                "Configure DS screen layout, fullscreen, and margins.",
                                "画面レイアウト・フルスクリーン・ワイド余白を設定します。"));
}

void SettingsWindow::build_quality_tab(Rml::Element* content) {
    auto& left = add_child<Pane>(content, Pane::Type::Controlled);
    auto& right = add_child<Pane>(content, Pane::Type::Uncontrolled);

    // 3D internal render scale
    {
        auto help = Rml::String(i18n::pick(
            "【需重启游戏生效】渲染分辨率：1× 原版 256×192、2× 512×384、3× 768×576、4× 1024×768（推荐）。"
            "提高倍率可让 3D 画面更清晰，但 GPU 开销同步上升。",
            "【需重啟遊戲生效】渲染解析度：1× 原版 256×192、2× 512×384、3× 768×576、4× 1024×768（推薦）。"
            "提高倍率可讓 3D 畫面更清晰，但 GPU 開銷同步上升。",
            "[Requires game restart] Render resolution: 1× original 256×192, 2× 512×384, 3× 768×576, 4× 1024×768 (recommended). "
            "Higher values sharpen the 3D image but raise GPU cost.",
            "【ゲーム再起動で反映】描画解像度：1× オリジナル 256×192、2× 512×384、3× 768×576、4× 1024×768（推奨）。"));

        auto& btn = left.add_select_button({
            .key = i18n::pick("渲染分辨率", "渲染解析度", "Render Resolution", "描画解像度"),
            .getValue = [] { return Rml::String(render_scale_label(cfg().render_scale_3d)); },
        });
        left.register_control(btn, right, [help](Pane& pane) {
            for (int sc : {1, 2, 3, 4}) {
                auto& opt = pane.add_button({
                    .text = render_scale_label(sc),
                    .isSelected = [sc] { return cfg().render_scale_3d == sc; },
                });
                opt.on_pressed([sc] {
                    play_sound(kSoundClick);
                    cfg().render_scale_3d = sc;
                    commit();
                });
            }
            pane.add_text(help);
        });
    }


    // 120 FPS 实验性模式:即时生效,不进入 needsRestart 判定。
    bool_row(left, right,
        i18n::pick("120 FPS 模式（实验性）", "120 FPS 模式（實驗性）",
                   "120 FPS Mode (Experimental)", "120 FPS モード（実験的）"),
        [](auto& s) -> int32_t& { return s.fps_120_experimental; },
        i18n::pick("通过 GX 命令流矩阵插值把 3D 画面提升到 120 FPS：每帧只混合 GX 矩阵命令的参数并重新重放，"
                   "顶点与多边形拓扑始终来自同一帧，因此不会出现旧版逐顶点插值的重影/闪烁；"
                   "游戏逻辑、动画与音频仍按原版 60Hz 速度运行，不会加速。即时生效，无需重启。"
                   "建议在 120Hz 及以上的高刷新率显示器上使用；如遇画面异常，随时关闭本开关即可恢复 60 FPS。",
                   "透過 GX 命令流矩陣插值將 3D 畫面提升到 120 FPS：每幀只混合 GX 矩陣命令的參數並重新重放，"
                   "頂點與多邊形拓撲始終來自同一幀，因此不會出現舊版逐頂點插值的殘影/閃爍；"
                   "遊戲邏輯、動畫與音訊仍依原版 60Hz 速度執行，不會加速。即時生效，無需重啟。"
                   "建議在 120Hz 以上的高更新率螢幕上使用；若遇到畫面異常，隨時關閉本開關即可恢復 60 FPS。",
                   "Raises 3D output to 120 FPS by interpolating the GX command stream: every display frame blends only the "
                   "matrix-command parameters and replays the stream, so vertices and polygon topology always come from one "
                   "frame (no ghosting/flicker as with per-vertex blending). Game logic, animation and audio still run at the "
                   "original 60 Hz speed. Applies immediately with no restart; 120 Hz or faster displays recommended. "
                   "If you see artifacts, turn it off to return to 60 FPS.",
                   "GX コマンドストリームの行列補間により 3D 映像を 120 FPS に引き上げます。表示フレームごとに行列コマンドの"
                   "パラメータだけを混合してストリームを再実行するため、頂点とポリゴンのトポロジは常に同一フレーム由来で、"
                   "旧来の頂点補間のようなゴースト/ちらつきは発生しません。ゲームロジック・アニメーション・オーディオは"
                   "従来どおり 60Hz の速度のままで、加速はしません。即時反映され再起動は不要です。"
                   "120Hz 以上の高リフレッシュレート表示での使用を推奨します。異常が出た場合はオフにすれば 60 FPS に戻ります。"));


    bool_row(left, right,
        i18n::pick("性能叠加层 (FPS/卡顿监测)", "效能疊加層 (FPS/卡頓監測)", "Performance Overlay", "パフォーマンス表示"),
        [](auto& s) -> int32_t& { return s.show_perf_overlay; },
        i18n::pick("在画面左上角显示实时 FPS、帧耗时 (ms)、峰值卡顿耗时与 ARM9 PC；同时自动将 >40ms 的卡顿帧写入 perf_spikes.log。"
                   "F1 菜单栏的「叠加层」按钮也可一键开关。",
                   "在畫面左上角顯示即時 FPS、幀耗時 (ms)、峰值卡頓耗時與 ARM9 PC；同時自動將 >40ms 的卡頓幀寫入 perf_spikes.log。"
                   "F1 選單列的「疊加層」按鈕也可一鍵開關。",
                   "Shows live FPS, frame time (ms), spike peak, and ARM9 PC in the top-left corner, and logs >40ms spikes to perf_spikes.log. "
                   "The Overlay button in the F1 menu bar toggles this instantly too.",
                   "左上にFPS・フレーム時間・スパイク最大値・ARM9 PCを表示します。F1メニューバーの「オーバーレイ」ボタンでも切替できます。"));

    // 叠加层显示项(overlay_flags 的低 3 位):可以只留自己关心的行,避免遮住画面。
    left.add_section(i18n::pick("叠加层显示项", "疊加層顯示項目", "Overlay Rows", "オーバーレイ項目"));

    overlay_flag_row(left, right,
        i18n::pick("叠加层：窗口与 3D 分辨率", "疊加層：視窗與 3D 解析度",
                   "Overlay: Window & 3D Resolution", "オーバーレイ: 解像度・3D"),
        0x01,
        i18n::pick("在叠加层显示窗口尺寸与 3D 内部分辨率(例如 1024x768 / 4x)。关掉后这一行不再占用屏幕空间。",
                   "在疊加層顯示視窗尺寸與 3D 內部解析度(例如 1024x768 / 4x)。關掉後這一行不再佔用螢幕空間。",
                   "Show the window size and internal 3D resolution (e.g. 1024x768 / 4x) in the overlay.",
                   "オーバーレイにウィンドウサイズと 3D 内部解像度(例: 1024x768 / 4x)を表示します。"));

    overlay_flag_row(left, right,
        i18n::pick("叠加层：FPS 与帧时间", "疊加層：FPS 與幀時間",
                   "Overlay: FPS & Frame Time", "オーバーレイ: FPS・フレーム時間"),
        0x02,
        i18n::pick("在叠加层显示实时 FPS、当前帧耗时与最近峰值卡顿耗时。排查卡顿时建议保留。",
                   "在疊加層顯示即時 FPS、目前幀耗時與最近峰值卡頓耗時。排查卡頓時建議保留。",
                   "Show live FPS, current frame time and the recent peak frame time.",
                   "オーバーレイに FPS・現在のフレーム時間・直近のピーク値を表示します。"));

    overlay_flag_row(left, right,
        i18n::pick("叠加层：GPU 与内存占用", "疊加層：GPU 與記憶體用量",
                   "Overlay: GPU & Memory", "オーバーレイ: GPU・メモリ"),
        0x04,
        i18n::pick("在叠加层显示 GPU 等待/提交耗时与进程内存占用(MB),用于判断瓶颈在 CPU 还是 GPU。",
                   "在疊加層顯示 GPU 等待／提交耗時與行程記憶體用量(MB),用於判斷瓶頸在 CPU 還是 GPU。",
                   "Show GPU submit/wait time and process memory usage (MB).",
                   "オーバーレイに GPU の待ち時間とメモリ使用量(MB)を表示します。"));



    show_help(right, i18n::pick(
        "画质与性能设置。注意：渲染分辨率修改后需要重启游戏才会生效"
        "（关闭设置窗口时会询问是否立即重启）；其余选项立即生效。"
        "大世界 60 帧性能联动已在后台全分辨率自动开启，无需手动配置。",
        "畫質與效能設定。注意：渲染解析度修改後需要重啟遊戲才會生效"
        "（關閉設定視窗時會詢問是否立即重啟）；其餘選項立即生效。"
        "大世界 60 幀效能聯動已在背景全解析度自動開啟，無需手動設定。",
        "Quality and performance settings. The render resolution takes effect only after a restart "
        "(you will be asked whether to restart now when closing this window); everything else applies immediately. "
        "The world-map 60 fps performance linkage is now enabled automatically at every resolution.",
        "画質と性能の設定です。描画解像度はゲームの再起動が必要です"
        "（このウィンドウを閉じる際に確認されます）。その他は即時反映されます。"
        "ワールドマップ60fpsの性能連動は全解像度で自動的に有効になります。"));
}


void SettingsWindow::build_audio_tab(Rml::Element* content) {
    auto& left = add_child<Pane>(content, Pane::Type::Controlled);
    auto& right = add_child<Pane>(content, Pane::Type::Uncontrolled);

    {
        auto help = Rml::String(i18n::pick(
            "主输出音量百分比 (0% - 100%)。",
            "主輸出音量百分比 (0% - 100%)。",
            "Master SDL3 audio output volume (0% - 100%).",
            "マスター音量 (0% - 100%)。"));

        auto& volRow = left.add_child<NumberButton>(NumberButton::Props{
            .key = i18n::pick("主音量", "主音量", "Volume", "音量"),
            .getValue = [] { return cfg().volume; },
            .setValue = [](int v) {
                cfg().volume = std::clamp(v, 0, 100);
                commit();
            },
            .min = 0,
            .max = 100,
            .step = 5,
            .suffix = "%",
        });
        left.register_control(volRow, right, [help](Pane& pane) {
            pane.add_child<Slider>(Slider::Props{
                .min = 0,
                .max = 100,
                .step = 1,
                .suffix = "%",
                .getValue = [] { return cfg().volume; },
                .setValue = [](int v) {
                    cfg().volume = std::clamp(v, 0, 100);
                    apply_live();
                },
                .commit = [] { commit(); },
            });
            pane.add_text(help);
        });
    }

    bool_row(left, right,
        i18n::pick("静音", "靜音", "Mute Audio", "ミュート"),
        [](auto& s) -> int32_t& { return s.muted; },
        i18n::pick("静音所有游戏声音输出。",
                   "靜音所有遊戲聲音輸出。",
                   "Mute all SDL3 game audio output.",
                   "ゲームの音声出力をすべて消音します。"));

    show_help(right, i18n::pick("配置音频音量与静音状态。",
                                "配置音訊音量與靜音狀態。",
                                "Configure SDL3 audio output volume and mute toggle.",
                                "音量とミュート設定を行います。"));
}

void SettingsWindow::build_controls_tab(Rml::Element* content) {
    cancel_capture();
    mControlsPage = ControlsPage::Keyboard;

    auto& left = add_child<Pane>(content, Pane::Type::Controlled);
    auto& right = add_child<Pane>(content, Pane::Type::Uncontrolled);
    mControlsPane = &right;

    // 左栏:键盘映射 / 手柄映射(切换右栏 15 项) / 当前手柄 / 恢复默认按键。
    auto& keyboardBtn =
        left.add_group_button({.text = i18n::pick("键盘映射", "鍵盤映射", "Keyboard", "キーボード")});
    left.register_control(keyboardBtn, right, [this](Pane& pane) {
        cancel_capture();
        render_controls_page(pane, ControlsPage::Keyboard);
    });

    auto& gamepadBtn =
        left.add_group_button({.text = i18n::pick("手柄映射", "手把映射", "Gamepad", "ゲームパッド")});
    left.register_control(gamepadBtn, right, [this](Pane& pane) {
        cancel_capture();
        render_controls_page(pane, ControlsPage::Gamepad);
    });

    // 「当前手柄」只显示已连接手柄名称,不切换右栏(右栏必须常驻 15 项绑定列表)。
    left.add_select_button({
        .key = i18n::pick("当前手柄", "目前手把", "Device", "デバイス"),
        .getValue = [] { return gamepad_name(); },
        .submit = false,
    });

    auto& resetBtn =
        left.add_button(i18n::pick("恢复默认按键", "恢復預設按鍵", "Reset to Defaults", "デフォルトに戻す"));
    resetBtn.on_pressed([this] {
        play_sound(kSoundClick);
        app().bindingsData = ::input::Bindings::defaults();
        commit_bindings();
        refresh_controls_pane();
        push_toast({"info", i18n::pick("按键重置", "按鍵重置", "Controls", "操作設定"),
                    i18n::pick("已恢复默认键位 (WSAD / KJUI / QE / 1 2)。",
                               "已恢復預設鍵位 (WSAD / KJUI / QE / 1 2)。",
                               "Default bindings restored (WSAD / KJUI / QE / 1 2).",
                               "デフォルトキー設定を復元しました。"),
                    std::chrono::milliseconds(1800)});
    });

    // 默认直接渲染键盘 15 项,不需要再点任何按钮。
    render_controls_page(right, ControlsPage::Keyboard);
}

void SettingsWindow::render_controls_page(Pane& pane, ControlsPage page) {
    mControlsPage = page;
    mControlsPane = &pane;
    pane.clear();
    pane.add_section(i18n::pick("NDS 手柄按键", "NDS 手把按鍵", "DS Buttons", "DSボタン"));

    auto add_binding_row = [&](::input::Action act) {
        const Rml::String lbl = control_action_name(act);
        auto& row = pane.add_select_button({
            .key = lbl,
            .getValue = [this, page, act] {
                if (mCapture && mCapture->page == page && mCapture->action == act) {
                    return Rml::String(i18n::pick("请按键...", "請按鍵...", "Press input...", "入力待ち..."));
                }
                if (page == ControlsPage::Keyboard) {
                    return key_text(app().bindingsData.key[int(act)]);
                }
                return pad_text(app().bindingsData.pad[int(act)]);
            },
        });
        row.on_pressed([this, page, act, lbl] {
            play_sound(kSoundClick);
            begin_capture(page, act, lbl);
        });
    };

    using A = ::input::Action;
    for (A a : {A::Up, A::Down, A::Left, A::Right, A::A, A::B, A::X, A::Y, A::L, A::R, A::Select, A::Start}) {
        add_binding_row(a);
    }

    pane.add_section(i18n::pick("系统快捷键", "系統快捷鍵", "Shortcuts", "ショートカット"));
    for (A a : {A::OpenMenu, A::Fullscreen, A::FastForward}) {
        add_binding_row(a);
    }

    pane.add_section(i18n::pick("即时存档快捷键", "即時存檔快捷鍵", "Save State Shortcuts", "ステート保存"));
    for (A a : {A::SlotSave, A::SlotLoad, A::SlotPrev, A::SlotNext}) {
        add_binding_row(a);
    }

    pane.add_text(i18n::pick("点击任意条目后按下新按键 / 手柄按钮;Esc 取消,Delete 或 Backspace 清除绑定。",
                             "點擊任意項目後按下新按鍵 / 手把按鈕;Esc 取消,Delete 或 Backspace 清除綁定。",
                             "Click any row then press a key or gamepad button. Esc cancels; Delete clears the binding.",
                             "項目を選んでキー／パッドボタンを押してください。Escでキャンセル、Deleteで解除。"));
}

void SettingsWindow::refresh_controls_pane() {
    if (mControlsPane != nullptr) {
        render_controls_page(*mControlsPane, mControlsPage);
    }
}

void SettingsWindow::begin_capture(ControlsPage page, ::input::Action action, const Rml::String&) {
    mCapture = CaptureState{page, action, SDL_GetTicks() + kCaptureTimeoutMs};
    ui::set_event_capture([this](const SDL_Event& ev) { return handle_capture_event(ev); });
}

void SettingsWindow::cancel_capture() {
    if (mCapture) {
        mCapture.reset();
        ui::set_event_capture({});
    }
}

bool SettingsWindow::handle_capture_event(const SDL_Event& event) {
    if (!mCapture) {
        return false;
    }

    if (event.type == SDL_EVENT_KEY_DOWN) {
        if (event.key.repeat) {
            return true;
        }
        if (event.key.scancode == SDL_SCANCODE_ESCAPE) {
            play_sound(kSoundWindowClose);
            cancel_capture();
            refresh_controls_pane();
            return true;
        }
        if (event.key.scancode == SDL_SCANCODE_DELETE || event.key.scancode == SDL_SCANCODE_BACKSPACE) {
            if (mCapture->page == ControlsPage::Keyboard) {
                ::input::bind_key(app().bindingsData, mCapture->action, SDL_SCANCODE_UNKNOWN);
            } else {
                ::input::bind_pad(app().bindingsData, mCapture->action, {});
            }
            play_sound(kSoundBindingChanged);
            commit_bindings();
            cancel_capture();
            return true;
        }
        if (mCapture->page == ControlsPage::Keyboard) {
            ::input::bind_key(app().bindingsData, mCapture->action, event.key.scancode);
            play_sound(kSoundBindingChanged);
            commit_bindings();
            cancel_capture();
            return true;
        }
        return true;
    }

    if (mCapture->page == ControlsPage::Gamepad) {
        if (event.type == SDL_EVENT_GAMEPAD_BUTTON_DOWN) {
            ::input::bind_pad(app().bindingsData, mCapture->action,
                              ::input::PadInput::button(SDL_GamepadButton(event.gbutton.button)));
            play_sound(kSoundBindingChanged);
            commit_bindings();
            cancel_capture();
            return true;
        }
        if (event.type == SDL_EVENT_GAMEPAD_AXIS_MOTION) {
            const int v = event.gaxis.value;
            if (v >= kAxisCaptureThreshold || v <= -kAxisCaptureThreshold) {
                ::input::bind_pad(app().bindingsData, mCapture->action,
                                  ::input::PadInput::axis(SDL_GamepadAxis(event.gaxis.axis), v > 0));
                play_sound(kSoundBindingChanged);
                commit_bindings();
                cancel_capture();
                return true;
            }
        }
    }
    return false;
}

void SettingsWindow::build_debug_tab(Rml::Element* content) {
    auto& left = add_child<Pane>(content, Pane::Type::Controlled);
    auto& right = add_child<Pane>(content, Pane::Type::Uncontrolled);

    // 左栏:常用调试动作按钮(直接内嵌,不再弹出独立 DebugWindow)。
    left.add_section(i18n::pick("常用调试操作", "常用除錯操作", "Quick Actions", "操作"));

    auto add_action = [&left](const Rml::String& text, Mm2rAction act) {
        auto& btn = left.add_button(text);
        btn.on_pressed([act] {
            play_sound(kSoundClick);
            app().emit(act);
        });
    };

    add_action(i18n::pick("暂停 / 继续执行", "暫停 / 繼續執行", "Pause / Resume", "一時停止 / 再開"),
               MM2R_ACT_PAUSE_GAME);
    add_action(i18n::pick("单帧步进 (Step Frame)", "單幀步進 (Step Frame)", "Step 1 Frame", "1フレーム進める"),
               MM2R_ACT_STEP_FRAME);
    add_action(i18n::pick("清除屏幕亮度遮罩", "清除螢幕亮度遮罩", "Clear Master Brightness", "ブライトネス遮罩解除"),
               MM2R_ACT_FORCE_BRIGHT_CLEAR);

    left.add_section(i18n::pick("存档操作", "存檔操作", "Save Data", "セーブデータ"));    add_action(i18n::pick("立即写入当前存档到磁盘", "立即寫入目前存檔到磁碟", "Flush Save to Disk", "セーブをディスクへ書込"),
               MM2R_ACT_SAVE_BATTERY);
    add_action(i18n::pick("导入 / 加载存档 (.sav)...", "匯入 / 載入存檔 (.sav)...", "Load / Import Save (.sav)...",
                          "セーブデータ読込 (.sav)..."),
               MM2R_ACT_IMPORT_SAVE);
    add_action(i18n::pick("导出 / 备份存档 (.sav)...", "匯出 / 備份存檔 (.sav)...", "Export / Backup Save (.sav)...",
                          "セーブデータ書き出し (.sav)..."),
               MM2R_ACT_EXPORT_SAVE);

    left.add_text(i18n::pick("存档类操作会弹出系统文件对话框;暂停状态下可用单帧步进配合寄存器观察。",
                             "存檔類操作會彈出系統檔案對話方塊;暫停狀態下可用單幀步進配合暫存器觀察。",
                             "Save actions open the system file dialog; while paused, use single-frame stepping to inspect registers.",
                             "セーブ操作ではシステムのファイルダイアログが開きます。一時停止中は1フレーム実行でレジスタを確認できます。"));


    // 右栏:实时遥测文本(在 update() 中每 200 ms 刷新一次)。
    render_debug_telemetry(right);
    refresh_debug_telemetry();
}

void SettingsWindow::render_debug_telemetry(Pane& pane) {
    pane.clear();
    pane.add_section(i18n::pick("实时遥测", "即時遙測", "Live Telemetry", "リアルタイム計測"));
    mDebugText = pane.add_text(Rml::String());
    pane.add_text(i18n::pick("数值每 200 毫秒自动刷新。",
                             "數值每 200 毫秒自動重新整理。",
                             "Values refresh automatically every 200 ms.",
                             "数値は200ミリ秒ごとに自動更新されます。"));
    mLastTelemetryRefreshMs = 0;
}

void SettingsWindow::refresh_debug_telemetry() {
    if (mDebugText == nullptr) {
        return;
    }

    const auto& t = app().telemetry;
    const char* status = !t.game_running
        ? i18n::pick("未启动", "未啟動", "Idle", "停止中")
        : (t.paused ? i18n::pick("已暂停", "已暫停", "Paused", "一時停止中")
                    : i18n::pick("运行中", "運行中", "Running", "実行中"));

    // 行与行之间用 <br/>,避免依赖中文文本的自动换行。
    std::string rml = std::format(
        "状态 {} · FPS {:.1f} · CPU {:.1f}%<br/>"
        "帧耗时 {:.2f} ms (峰值 {:.2f} ms)<br/>"
        "ARM9 PC {:08X} · ARM7 PC {:08X}<br/>"
        "DISPCNT A {:08X} · B {:08X}<br/>"
        "MASTER_BRIGHT {:04X}/{:04X} · BLDCNT {:04X}/{:04X}<br/>"
        "DISP3DCNT {:08X} · 多边形 {}<br/>"
        "VRAM {} · 调色板 {} · OAM {}<br/>"
        "3D 渲染 {}×{} (Scale3D {}×)",
        status, t.fps, t.cpu_speed_pct,
        t.frame_ms, t.max_frame_ms,
        t.arm9_pc, t.arm7_pc,
        t.disp_a, t.disp_b,
        t.bright_a, t.bright_b, t.bld_cnt_a, t.bld_cnt_b,
        t.disp3d_cnt, t.polygon_count,
        t.vram_nz, t.pal_nz, t.oam_nz,
        t.render_width_3d, t.render_height_3d, t.scale_3d);

    mDebugText->SetInnerRML(rml);
}


void SettingsWindow::build_general_tab(Rml::Element* content) {
    auto& left = add_child<Pane>(content, Pane::Type::Controlled);
    auto& right = add_child<Pane>(content, Pane::Type::Uncontrolled);

    // Language
    {
        auto help = Rml::String(i18n::pick(
            "切换界面显示语言，选择后立即生效并保存到 settings.ini。",
            "切換介面顯示語言，選擇後立即生效並儲存到 settings.ini。",
            "Select interface display language. Applied immediately and saved to settings.ini.",
            "UIの表示言語を切り替えます。選択後すぐに反映されます。"));

        auto& btn = left.add_select_button({
            .key = i18n::pick("界面语言", "介面語言", "Language", "表示言語"),
            .getValue = [] { return Rml::String(i18n::lang_display(cfg().language)); },
        });
        left.register_control(btn, right, [this, help](Pane& pane) {
            for (int lang = 0; lang <= 3; ++lang) {
                auto& opt = pane.add_button({
                    .text = i18n::lang_display(lang),
                    .isSelected = [lang] { return cfg().language == lang; },
                });
                opt.on_pressed([this, lang] {
                    play_sound(kSoundClick);
                    if (cfg().language != lang) {
                        cfg().language = lang;
                        commit();
                        ui::rebuild_localized_documents();
                        // 不能在这个按钮自己的回调里 clear_content()：会销毁正在派发事件的
                        // 选项按钮（以及它的 lambda 闭包），切到繁中/日文时容易崩溃。
                        // 推迟到 SettingsWindow::update() 下一帧再重建页签。
                        mLanguageRebuildPending = true;
                    }
                });
            }
            pane.add_text(help);
        });
    }

    // Interface Style
    {
        auto help = Rml::String(i18n::pick(
            "切换标题、设置与游戏菜单的界面风格，立即生效并保存到 settings.ini。",
            "切換標題、設定與遊戲選單的介面風格，立即生效並儲存到 settings.ini。",
            "Switch the title, settings and in-game menu appearance. Applied immediately and saved to settings.ini.",
            "タイトル、設定、ゲームメニューの外観を切り替えます。すぐに反映され、settings.ini に保存されます。"));
        auto styleValue = []() { return cfg().ui_style == 2 ? 2 : 1; };
        auto& btn = left.add_select_button({
            .key = i18n::pick("界面风格", "介面風格", "Interface Style", "UIスタイル"),
            .getValue = [styleValue] {
                return styleValue() == 2
                    ? Rml::String(i18n::pick("经典版", "經典版", "Classic", "クラシック"))
                    : Rml::String(i18n::pick("荒原终端", "荒原終端", "Wasteland Terminal", "ウェイストランド端末"));
            },
        });
        left.register_control(btn, right, [help, styleValue](Pane& pane) {
            for (int style : {2, 1}) {
                auto& opt = pane.add_button({
                    .text = style == 2
                        ? Rml::String(i18n::pick("经典版", "經典版", "Classic", "クラシック"))
                        : Rml::String(i18n::pick("荒原终端", "荒原終端", "Wasteland Terminal", "ウェイストランド端末")),
                    .isSelected = [style, styleValue] { return styleValue() == style; },
                });
                opt.on_pressed([style] {
                    play_sound(kSoundClick);
                    if ((cfg().ui_style == 2 ? 2 : 1) != style) {
                        cfg().ui_style = style;
                        commit();
                    }
                });
            }
            pane.add_text(help);
        });
    }

    // UI Scale
    {
        static const float kScales[] = {0.0f, 0.75f, 1.0f, 1.25f, 1.5f, 2.0f};
        auto help = Rml::String(i18n::pick(
            "调整菜单字体与控件的界面缩放比例（自动或 75%-200%）。",
            "調整選單字體與控制項的介面縮放比例（自動或 75%-200%）。",
            "Scale factor for UI text and panels (Auto or 75%-200%).",
            "メニューUIの文字・パネル表示倍率を設定します。"));

        auto& btn = left.add_select_button({
            .key = i18n::pick("界面缩放", "介面縮放", "UI Scale", "UIスケール"),
            .getValue = [] {
                if (cfg().ui_scale <= 0.01f) {
                    return Rml::String(i18n::pick("自动", "自動", "Auto", "自動"));
                }
                return Rml::String(std::format("{}%", int(cfg().ui_scale * 100.0f + 0.5f)));
            },
        });
        left.register_control(btn, right, [help](Pane& pane) {
            for (float sc : kScales) {
                Rml::String lbl = sc <= 0.01f
                    ? Rml::String(i18n::pick("自动", "自動", "Auto", "自動"))
                    : Rml::String(std::format("{}%", int(sc * 100.0f + 0.5f)));
                auto& opt = pane.add_button({
                    .text = lbl,
                    .isSelected = [sc] {
                        if (sc <= 0.01f) return cfg().ui_scale <= 0.01f;
                        return std::abs(cfg().ui_scale - sc) < 0.05f;
                    },
                });
                opt.on_pressed([sc] {
                    play_sound(kSoundClick);
                    cfg().ui_scale = sc;
                    commit();
                });
            }
            pane.add_text(help);
        });
    }

    // Fast-Forward Speed
    {
        auto help = Rml::String(i18n::pick(
            "设置按住加速键（默认 Tab，可在按键设置中更改）时的游戏运行倍率。",
            "設定按住加速鍵（預設 Tab）時的遊戲運行倍率。",
            "Target speed when holding the Fast-Forward key (default: Tab).",
            "早送りキー（初期設定 Tab）押下時の動作速度を設定します。"));

        auto& btn = left.add_select_button({
            .key = i18n::pick("快进倍率", "快進倍率", "Fast-Forward Speed", "早送り速度"),
            .getValue = [] { return Rml::String(ff_speed_label(cfg().fast_forward_speed)); },
        });
        left.register_control(btn, right, [help](Pane& pane) {
            for (int spd : {0, 1, 2}) {
                auto& opt = pane.add_button({
                    .text = ff_speed_label(spd),
                    .isSelected = [spd] { return cfg().fast_forward_speed == spd; },
                });
                opt.on_pressed([spd] {
                    play_sound(kSoundClick);
                    cfg().fast_forward_speed = spd;
                    commit();
                });
            }
            pane.add_text(help);
        });
    }

    bool_row(left, right,
        i18n::pick("窗口失焦时暂停", "視窗失焦時暫停", "Pause When Unfocused", "非アクティブ時に一時停止"),
        [](auto& s) -> int32_t& { return s.pause_unfocused; },
        i18n::pick("切换到其他窗口时自动暂停游戏，切回窗口后自动恢复。默认关闭，且联机时强制禁用。",
                   "切換到其他視窗時自動暫停遊戲，切回視窗後自動恢復。預設關閉，且連線時強制停用。",
                   "Automatically pause emulation while the window loses focus. Off by default and forced off during multiplayer.",
                   "ウィンドウが非アクティブになった時に一時停止します。既定オフ、マルチプレイ中は強制無効です。"));

    bool_row(left, right,
        i18n::pick("跳过启动画面直进游戏", "跳過啟動畫面直進遊戲", "Skip Launcher", "ランチャーをスキップ"),
        [](auto& s) -> int32_t& { return s.skip_launcher; },
        i18n::pick("下次启动时直接进入游戏（仍可按 F1 打开菜单）。",
                   "下次啟動時直接進入遊戲（仍可按 F1 開啟選單）。",
                   "Start directly into the game on launch (F1 still opens the menu).",
                   "起動時にランチャーをスキップして直接ゲームを開始します (F1でメニュー表示)。"));

    show_help(right, i18n::pick("设置多语言、界面缩放与启动行为。",
                                "設定多語言、介面縮放與啟動行為。",
                                "Configure language, UI scaling, and startup preferences.",
                                "言語・UIスケール・起動動作を設定します。"));
}


}  // namespace ui
