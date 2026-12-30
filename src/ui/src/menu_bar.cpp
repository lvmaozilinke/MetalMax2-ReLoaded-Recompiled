#include "menu_bar.hpp"

#include "app.hpp"
#include "host.hpp"
#include "modal.hpp"
#include "save_slots_window.hpp"
#include "settings_window.hpp"
#include "ui.hpp"
#include "ui_i18n.hpp"
#include "window.hpp"

#include <RmlUi/Core.h>
#include <SDL3/SDL_mouse.h>
#include <SDL3/SDL_timer.h>

#include <algorithm>
#include <cmath>
#include <string>
#include <utility>

namespace ui {
namespace {

const Rml::String kDocumentSource = R"RML(
<rml>
<head>
    <link type="text/rcss" href="res/rml/theme.rcss" />
    <link type="text/rcss" href="res/rml/controls.rcss" />
    <link type="text/rcss" href="res/rml/tabbing.rcss" />
    <link type="text/rcss" href="res/rml/popup.rcss" />
</head>
<body>
    <popup id="popup">
        <popup-brand><badge>MM2R</badge><span>RECOMP</span></popup-brand>
    </popup>
</body>
</rml>
)RML";

bool sQuitConfirmOpen = false;
bool sResetConfirmOpen = false;

// 鼠标离开菜单栏后等待这么久再自动收起,避免一次性划过就闪掉。
constexpr uint64_t kAutoHideDelayMs = 200;
// 鼠标被判定为「已进入菜单栏」时允许的容差(dp)。
constexpr float kBarHoverTolerance = 2.0f;

}  // namespace

void request_quit_confirm() {
    if (sQuitConfirmOpen) return;
    sQuitConfirmOpen = true;
    const auto dismiss = [](Modal& modal) {
        sQuitConfirmOpen = false;
        modal.pop();
    };
    push_document(std::make_unique<Modal>(Modal::Props{
        .title = i18n::pick("退出游戏", "結束遊戲", "Quit", "終了"),
        .bodyText = i18n::pick("未保存的进度将会丢失，\n确定退出吗？", "未儲存的進度將會遺失，\n確定結束嗎？",
                               "Unsaved progress will be lost.\nQuit anyway?", "未保存の進行状況は失われます。\n終了しますか？"),
        .actions = {
            ModalAction{
                .label = i18n::pick("取消", "取消", "Cancel", "キャンセル"),
                .onPressed = [dismiss](Modal& modal) {
                    play_sound(kSoundWindowClose);
                    dismiss(modal);
                },
            },
            ModalAction{
                .label = i18n::pick("退出", "結束", "Quit", "終了"),
                .onPressed = [dismiss](Modal& modal) {
                    play_sound(kSoundClick);
                    dismiss(modal);
                    app().emit(MM2R_ACT_QUIT);
                },
            },
        },
        .onDismiss = dismiss,
        .icon = "question-mark",
    }));
}

void request_reset_confirm() {
    if (sResetConfirmOpen) return;
    sResetConfirmOpen = true;
    const auto dismiss = [](Modal& modal) {
        sResetConfirmOpen = false;
        modal.pop();
    };
    push_document(std::make_unique<Modal>(Modal::Props{
        .title = i18n::pick("重置游戏", "重置遊戲", "Reset Game", "ゲームをリセット"),
        .bodyText = i18n::pick(
            "重置将会重启游戏，\n未保存的进度将会丢失，\n确定要重置吗？",
            "重置將會重啟遊戲，\n未儲存的進度將會遺失，\n確定要重置嗎？",
            "Resetting restarts the game, and any\nunsaved progress will be lost.\nContinue?",
            "リセットするとゲームが再起動し、\n未保存の進行状況は失われます。\nよろしいですか？"),
        .actions = {
            ModalAction{
                .label = i18n::pick("取消", "取消", "Cancel", "キャンセル"),
                .onPressed = [dismiss](Modal& modal) {
                    play_sound(kSoundWindowClose);
                    dismiss(modal);
                },
            },
            ModalAction{
                .label = i18n::pick("确认重置", "確認重置", "Confirm Reset", "リセット実行"),
                .onPressed = [dismiss](Modal& modal) {
                    play_sound(kSoundClick);
                    dismiss(modal);
                    app().emit(MM2R_ACT_RESET_GAME);
                    if (auto* doc = find_document(DocumentScope::MenuBar)) {
                        static_cast<MenuBar&>(*doc).hide(false);
                    }
                },
            },
        },
        .onDismiss = dismiss,
        .icon = "question-mark",
    }));
}

MenuBar::MenuBar()
    : Document(kDocumentSource, false, DocumentScope::MenuBar),
      mRoot(mDocument->GetElementById("popup")) {
    mTabBar = std::make_unique<TabBar>(mRoot, TabBar::Props{
        .onClose = [this] {
            play_sound(kSoundMenuClose);
            hide(false);
        },
        .autoSelect = false,
    });

    listen(mRoot, Rml::EventId::Transitionend, [this](Rml::Event& event) {
        if (event.GetTargetElement() == mRoot && !mRoot->HasAttribute("open") && Document::visible()) {
            Document::hide(mPendingClose);
        }
    });

    rebuild_tabs();
}

void MenuBar::rebuild_tabs() {
    if (!mTabBar) return;
    mTabBar->clear_tabs();

    mTabBar->add_tab(i18n::pick("继续游戏", "繼續遊戲", "Resume", "再開"), [this] {
        play_sound(kSoundMenuClose);
        hide(false);
    });

    mTabBar->add_tab(i18n::pick("即时存档", "即時存檔", "Save States", "ステート"), [] {
        play_sound(kSoundWindowOpen);
        pop_to_or_push<SaveSlotsWindow>([](auto&) {});
    });

    mTabBar->add_tab(i18n::pick("设置", "設定", "Settings", "設定"), [] {
        play_sound(kSoundWindowOpen);
        pop_to_or_push<SettingsWindow>([](auto& w) { w.rebuild_for_language(); });
    });

    // 叠加层一键开关:文案随当前状态切换,点击后立即生效并刷新菜单栏文案。
    const bool overlayOn = app().settings.show_perf_overlay != 0;
    mTabBar->add_tab(overlayOn
            ? i18n::pick("叠加层: 开", "疊加層: 開", "Overlay: On", "オーバーレイ: オン")
            : i18n::pick("叠加层: 关", "疊加層: 關", "Overlay: Off", "オーバーレイ: オフ"),
        [this] {
            play_sound(kSoundClick);
            app().settings.show_perf_overlay = app().settings.show_perf_overlay ? 0 : 1;
            app().emit(MM2R_ACT_SETTINGS_CHANGED);
            // 不能在页签自身的点击回调里重建页签(会销毁正在派发事件的元素),推迟到下一次 update()。
            mRebuildPending = true;
        });

    mTabBar->add_tab(i18n::pick("写入存档", "寫入存檔", "Flush Save", "セーブ書込"), [this] {
        play_sound(kSoundClick);
        app().emit(MM2R_ACT_SAVE_BATTERY);
        hide(false);
    });

    mTabBar->add_tab(i18n::pick("导入存档", "匯入存檔", "Import Save", "セーブ読込"), [this] {
        play_sound(kSoundClick);
        app().emit(MM2R_ACT_IMPORT_SAVE);
        hide(false);
    });

    mTabBar->add_tab(i18n::pick("导出存档", "匯出存檔", "Export Save", "セーブ書出"), [this] {
        play_sound(kSoundClick);
        app().emit(MM2R_ACT_EXPORT_SAVE);
        hide(false);
    });

    mTabBar->add_tab(i18n::pick("重置", "重置", "Reset", "リセット"), [] {
        play_sound(kSoundWindowOpen);
        request_reset_confirm();
    });

    mTabBar->add_tab(i18n::pick("退出", "結束", "Quit", "終了"), [] {
        play_sound(kSoundWindowOpen);
        request_quit_confirm();
    });
}

void MenuBar::show() {
    mHiding = false;
    mOpenedByHover = false;
    mMouseEnteredBar = false;
    mAutoHideAtMs = 0;
    if (mTabBar) {
        mTabBar->set_active_tab(-1);
    }
    Document::show();
    focus();
    if (mRoot) {
        if (host::animations_enabled()) {
            mRoot->SetAttribute("open", true);
        } else {
            mRoot->SetProperty("transition", "none");
            mRoot->SetAttribute("open", true);
        }
    }
    play_sound(kSoundMenuOpen);
}

void MenuBar::show_from_hover() {
    show();
    // show() 会清掉标记,这里再登记「本次由鼠标悬停触发」。
    mOpenedByHover = true;
    mMouseEnteredBar = false;
    mAutoHideAtMs = 0;
}

void MenuBar::hide(bool close) {
    mAutoHideAtMs = 0;
    mOpenedByHover = false;
    mMouseEnteredBar = false;
    if (mTabBar) {
        mTabBar->set_active_tab(-1);
    }
    mPendingClose = close;
    mHiding = true;
    mHideStartMs = SDL_GetTicks();
    if (mRoot && mRoot->HasAttribute("open") && host::animations_enabled()) {
        mRoot->RemoveAttribute("open");
    } else {
        mHiding = false;
        Document::hide(close);
    }
}

void MenuBar::update() {
    if (mRebuildPending) {
        mRebuildPending = false;
        rebuild_tabs();
    }
    if (mHiding && SDL_GetTicks() - mHideStartMs >= 260) {
        mHiding = false;
        Document::hide(mPendingClose);
        return;
    }
    if (mTabBar) mTabBar->update();
    update_hover_autohide();
    Document::update();
}

void MenuBar::update_hover_autohide() {
    if (!mRoot || !visible() || !active() || mHiding || !host::window()) {
        return;
    }
    // 只有「鼠标悬停打开」或「鼠标已经移进过菜单栏」才允许自动收起;
    // 纯键盘 F1 打开且鼠标始终停在画面里时不会误隐藏。
    if (!mOpenedByHover && !mMouseEnteredBar) {
        return;
    }

    const auto pos = mRoot->GetAbsoluteOffset();
    const auto size = mRoot->GetBox().GetSize(Rml::BoxArea::Border);
    const float bottom = pos.y + size.y;

    float mx = 0.0f;
    float my = 0.0f;
    const Uint32 buttons = SDL_GetMouseState(&mx, &my);
    const float scale = host::context() ? host::context()->GetDensityIndependentPixelRatio() : 1.0f;
    const float mxDp = mx * scale;
    const float myDp = my * scale;

    const bool insideBar = myDp >= pos.y - kBarHoverTolerance &&
                           myDp <= bottom + kBarHoverTolerance &&
                           mxDp >= pos.x - kBarHoverTolerance &&
                           mxDp <= pos.x + size.x + kBarHoverTolerance;

    if (insideBar) {
        mMouseEnteredBar = true;
        mAutoHideAtMs = 0;
        return;
    }

    // 鼠标已离开菜单栏下方 48dp,且没有任何键按下(避免拖动时误收),延迟 200ms 再收起。
    if (myDp <= bottom + 48.0f || buttons != 0) {
        mAutoHideAtMs = 0;
        return;
    }

    const uint64_t now = SDL_GetTicks();
    if (mAutoHideAtMs == 0) {
        mAutoHideAtMs = now + kAutoHideDelayMs;
        return;
    }
    if (now < mAutoHideAtMs) {
        return;
    }
    mAutoHideAtMs = 0;
    mOpenedByHover = false;
    mMouseEnteredBar = false;
    hide(false);
}

bool MenuBar::hide_on_outside_click(float window_x, float window_y) {
    if (!mRoot || !visible() || !active() || mHiding) {
        return false;
    }
    // 只有当菜单栏确实在顶层(上方没有设置窗口 / 弹窗遮挡)时才响应「点击外部收起」。
    if (top_document() != this) {
        return false;
    }
    const auto pos = mRoot->GetAbsoluteOffset();
    const auto size = mRoot->GetBox().GetSize(Rml::BoxArea::Border);
    if (size.x <= 0.0f || size.y <= 0.0f) {
        return false;  // 布局尚未完成,本轮不做判定,避免误判成「点在外部」。
    }
    const float scale =
        host::context() ? host::context()->GetDensityIndependentPixelRatio() : 1.0f;
    const float mxDp = window_x * scale;
    const float myDp = window_y * scale;
    const bool inside = mxDp >= pos.x && mxDp <= pos.x + size.x &&
                        myDp >= pos.y && myDp <= pos.y + size.y;
    if (inside) {
        return false;
    }
    mAutoHideAtMs = 0;
    mOpenedByHover = false;
    mMouseEnteredBar = false;
    play_sound(kSoundMenuClose);
    hide(false);
    return true;
}

bool MenuBar::focus() {
    return mTabBar ? mTabBar->focus() : Document::focus();
}

bool MenuBar::visible() const {
    return Document::visible();
}

bool MenuBar::handle_nav_command(Rml::Event& event, NavCommand cmd) {
    if (cmd == NavCommand::Menu || cmd == NavCommand::Cancel) {
        play_sound(kSoundMenuClose);
        hide(false);
        return true;
    }
    return Document::handle_nav_command(event, cmd);
}

}  // namespace ui
