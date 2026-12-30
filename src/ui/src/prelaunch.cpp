#include "prelaunch.hpp"

#include "app.hpp"
#include "host.hpp"
#include "menu_bar.hpp"
#include "modal.hpp"
#include "prompts.hpp"
#include "settings_window.hpp"
#include "ui.hpp"
#include "ui_i18n.hpp"

#include <SDL3/SDL_timer.h>

namespace ui {
namespace {

const Rml::String kDocumentSource = R"RML(
<rml>
<head>
    <link type="text/rcss" href="res/rml/theme.rcss" />
    <link type="text/rcss" href="res/rml/controls.rcss" />
    <link type="text/rcss" href="res/rml/prelaunch.rcss" />
</head>
<body>
    <prelaunch-background />
    <prelaunch-gradient />
    <terminal-top>
        <terminal-chip><badge>MM2R</badge><span>RECOMP</span></terminal-chip>
        <terminal-serial>NDS-02R // CARAVAN NET</terminal-serial>
    </terminal-top>
    <terminal-side>
        <wanted-stamp>
            <wanted-kicker>WANTED // 悬赏通缉</wanted-kicker>
            <wanted-number>02R</wanted-number>
            <wanted-caption>BOUNTY HEAD / HUNTER LICENSE</wanted-caption>
        </wanted-stamp>
        <field-data>
            <span>RIG</span><b>ARMORED CARAVAN</b>
            <span>CREW</span><b>HUNTER + WAR DOG</b>
            <span>POWER</span><b>NDS // 02R</b>
        </field-data>
    </terminal-side>
    <content id="root" open>
        <menu>
            <hero class="intro-item delay-0">
                <eyebrow id="eyebrow">Metal Max 2: Reloaded Static Recompilation</eyebrow>
                <title-text id="title-text">METAL MAX 2: RELOADED</title-text>
                <title-meta><span>WAR DOG</span><i></i><span>TANK</span><i></i><span>BOUNTY</span></title-meta>
            </hero>
            <menu-list id="menu-list" />
        </menu>
        <rom-info class="intro-item delay-5">
            <rom-status id="rom-status">
                <icon />
                <rom-status-label id="rom-status-label" />
            </rom-status>
            <rom-version id="rom-version" />
        </rom-info>
        <version-info class="intro-item delay-6">
            <version-label>Build <version-number id="version-text">SDL3 + RmlUi Vulkan</version-number></version-label>
        </version-info>
    </content>
    <div id="prompt-bar" class="prompt-bar prelaunch-prompt-bar"></div>
</body>
</rml>
)RML";

void apply_delay(Rml::Element* el, const char* cls) {
    if (!el || !cls) return;
    el->SetClass("intro-item", true);
    el->SetClass(cls, true);
}

bool sCreditsOpen = false;

void show_credits_modal() {
    if (sCreditsOpen) return;
    sCreditsOpen = true;
    const auto dismiss = [](Modal& modal) {
        sCreditsOpen = false;
        modal.pop();
    };

    const Rml::String title = i18n::pick("关于", "關於", "About", "概要");
    const Rml::String closeLabel = i18n::pick("关闭", "關閉", "Close", "閉じる");

    const Rml::String secOriginal = i18n::pick("原版游戏信息 · Metal Max 2: Reloaded", "原版遊戲資訊 · Metal Max 2: Reloaded", "Original Game · Metal Max 2: Reloaded", "原作ゲーム情報 · メタルマックス2 リローデッド");
    const Rml::String lblRelease = i18n::pick("发行日期", "發行日期", "Release Date", "発売日");
    const Rml::String valRelease = i18n::pick("2011 年 12 月 8 日（Nintendo DS）", "2011 年 12 月 8 日（Nintendo DS）", "December 8, 2011 (Nintendo DS)", "2011年12月8日（ニンテンドーDS）");
    const Rml::String lblDev = i18n::pick("开发商", "開發商", "Developer", "開発");
    const Rml::String valDev = "Cattle Call / Crea-Tech / Enterbrain / Kadokawa Games";
    const Rml::String lblPub = i18n::pick("发行商", "發行商", "Publisher", "発売");
    const Rml::String valPub = i18n::pick("角川游戏（Kadokawa Games）", "角川遊戲（Kadokawa Games）", "Kadokawa Games", "角川ゲームス（Kadokawa Games）");
    const Rml::String lblDesign = i18n::pick("原作 / 游戏设计", "原作 / 遊戲設計", "Creator / Game Design", "原作・ゲームデザイン");
    const Rml::String valDesign = i18n::pick("宫冈宽（Hiroshi Miyaoka）", "宮岡寬（Hiroshi Miyaoka）", "Hiroshi Miyaoka", "宮岡寛（Hiroshi Miyaoka）");
    const Rml::String lblArt = i18n::pick("角色 / 美术设计", "角色 / 美術設計", "Character / Art Design", "キャラクター・美術");
    const Rml::String valArt = i18n::pick("山本贵嗣（Tatsushi Yamamoto）", "山本貴嗣（Tatsushi Yamamoto）", "Tatsushi Yamamoto", "山本貴嗣（Tatsushi Yamamoto）");
    const Rml::String lblMusic = i18n::pick("音乐作曲", "音樂作曲", "Music Composer", "音楽");
    const Rml::String valMusic = i18n::pick("门仓聪（Satoshi Kadokura）", "門倉聰（Satoshi Kadokura）", "Satoshi Kadokura", "門倉聡（Satoshi Kadokura）");

    const Rml::String secRecomp = i18n::pick("重编译版本", "重編譯版本", "Recompilation Project", "再コンパイル版");
    const Rml::String noteBase = i18n::pick("重编译版本是基于优化计划 ROM 的基础上二次开发的。", "重編譯版本是基於優化計劃 ROM 的基礎上二次開發的。", "Built upon the MM2R optimization plan ROM.", "最適化計画ROMをベースに二次開発したものです。");
    const Rml::String secOpt = i18n::pick("优化计划贡献者", "優化計劃貢獻者", "Optimization Plan Contributors", "最適化計画 貢献者");
    const Rml::String secRecompDev = i18n::pick("重编译计划开发者", "重編譯計劃開發者", "Recompilation Developers", "再コンパイル計画 開発者");
    const Rml::String valSecret = i18n::pick("保密", "保密", "Confidential", "非公開");

    auto modal = std::make_unique<Modal>(Modal::Props{
        .title = title,
        .bodyRml = "",
        .actions = {
            ModalAction{
                .label = closeLabel,
                .onPressed = [dismiss](Modal& m) {
                    play_sound(kSoundWindowClose);
                    dismiss(m);
                },
            },
        },
        .onDismiss = dismiss,
        .variant = "credits",
    });

    Rml::String rml;
    rml.reserve(2048);
    rml += "<div class=\"credits-section\">";
    rml += "<div class=\"credits-heading\">" + secOriginal + "</div>";
    rml += "<div class=\"credits-row\"><span class=\"credits-key\">" + lblRelease + "</span><span class=\"credits-val\">" + valRelease + "</span></div>";
    rml += "<div class=\"credits-row\"><span class=\"credits-key\">" + lblDev + "</span><span class=\"credits-val\">" + valDev + "</span></div>";
    rml += "<div class=\"credits-row\"><span class=\"credits-key\">" + lblPub + "</span><span class=\"credits-val\">" + valPub + "</span></div>";
    rml += "<div class=\"credits-row\"><span class=\"credits-key\">" + lblDesign + "</span><span class=\"credits-val\">" + valDesign + "</span></div>";
    rml += "<div class=\"credits-row\"><span class=\"credits-key\">" + lblArt + "</span><span class=\"credits-val\">" + valArt + "</span></div>";
    rml += "<div class=\"credits-row\"><span class=\"credits-key\">" + lblMusic + "</span><span class=\"credits-val\">" + valMusic + "</span></div>";
    rml += "</div>";

    rml += "<div class=\"credits-section\">";
    rml += "<div class=\"credits-heading\">" + secRecomp + "</div>";
    rml += "<div class=\"credits-note\">" + noteBase + "</div>";
    rml += "<div class=\"credits-subheading\">" + secOpt + "</div>";
    rml += "<div class=\"credits-row\"><span class=\"credits-key\">游戏地图始</span><span class=\"credits-link\">https://space.bilibili.com/176906501</span></div>";
    rml += "<div class=\"credits-row\"><span class=\"credits-key\">B站匿名大佬</span><span class=\"credits-val\">" + valSecret + "</span></div>";
    rml += "<div class=\"credits-row\"><span class=\"credits-key\">叶洛洛</span><span class=\"credits-link\">https://space.bilibili.com/302290904</span></div>";
    rml += "<div class=\"credits-row\"><span class=\"credits-key\">夜歌</span><span class=\"credits-val\"></span></div>";
    rml += "<div class=\"credits-subheading\">" + secRecompDev + "</div>";
    rml += "<div class=\"credits-row\"><span class=\"credits-key\">游戏地图始</span><span class=\"credits-link\">https://space.bilibili.com/176906501</span></div>";
    rml += "<div class=\"credits-row\"><span class=\"credits-key\">李李李李林林林林</span><span class=\"credits-link\">https://space.bilibili.com/122669805</span></div>";
    rml += "</div>";

    if (auto* paneRoot = modal->content_pane().root()) {
        paneRoot->SetInnerRML(rml);
    }
    push_document(std::move(modal));
}

}  // namespace

Prelaunch::Prelaunch() : Document(kDocumentSource, false, DocumentScope::Prelaunch) {
    mRoot = mDocument->GetElementById("root");
    mMenuList = mDocument->GetElementById("menu-list");
    mPromptBar = mDocument->GetElementById("prompt-bar");
    mRomStatus = mDocument->GetElementById("rom-status");
    mRomStatusLabel = mDocument->GetElementById("rom-status-label");
    mRomDetail = mDocument->GetElementById("rom-version");
    mEyebrow = mDocument->GetElementById("eyebrow");
    mTitleText = mDocument->GetElementById("title-text");
    mVersion = mDocument->GetElementById("version-text");

    listen(mDocument, Rml::EventId::Transitionend, [this](Rml::Event& event) {
        auto* target = event.GetTargetElement();
        if (!target) return;
        if (target == mDocument && !mDocument->HasAttribute("open")) {
            Document::hide(true);
        } else if (target->GetTagName() == "button" && !target->IsClassSet("anim-done")) {
            target->SetClass("anim-done", true);
        }
    });

    build_menu_buttons();
    rebuild_text();
    update_status();
    update_prompt_bar();
}

void Prelaunch::build_menu_buttons() {
    clear_children(mMenuList);

    mPlayButton = std::make_unique<Button>(mMenuList, "");
    apply_delay(mPlayButton->root(), "delay-1");
    mPlayButton->on_pressed([this] {
        if (!app().telemetry.rom_ready) {
            play_sound(kSoundWarning);
            app().emit(MM2R_ACT_SELECT_ROM);
            return;
        }
        play_sound(kSoundPlay);
        if (app().telemetry.game_running) {
            app().emit(MM2R_ACT_RESUME_GAME);
        } else {
            app().emit(MM2R_ACT_LAUNCH_GAME);
            ui::show_menu_notification();
        }
        hide(true);
    });

    mSettingsButton = std::make_unique<Button>(mMenuList, "");
    apply_delay(mSettingsButton->root(), "delay-3");
    mSettingsButton->on_pressed([] {
        play_sound(kSoundWindowOpen);
        pop_to_or_push<SettingsWindow>([](auto& w) { w.rebuild_for_language(); });
    });

    mStyleButton = std::make_unique<Button>(mMenuList, "");
    apply_delay(mStyleButton->root(), "delay-3");
    mStyleButton->on_pressed([] {
        play_sound(kSoundClick);
        app().settings.ui_style = app().settings.ui_style == 2 ? 1 : 2;
        app().emit(MM2R_ACT_SETTINGS_CHANGED);
    });

    mSelectRomButton = std::make_unique<Button>(mMenuList, "");
    apply_delay(mSelectRomButton->root(), "delay-5");
    mSelectRomButton->on_pressed([] {
        play_sound(kSoundClick);
        app().emit(MM2R_ACT_SELECT_ROM);
    });

    mCreditsButton = std::make_unique<Button>(mMenuList, "");
    apply_delay(mCreditsButton->root(), "delay-5");
    mCreditsButton->on_pressed([] {
        play_sound(kSoundWindowOpen);
        show_credits_modal();
    });

    mQuitButton = std::make_unique<Button>(mMenuList, "");
    apply_delay(mQuitButton->root(), "delay-6");
    mQuitButton->on_pressed([] {
        play_sound(kSoundWindowOpen);
        request_quit_confirm();
    });
}

void Prelaunch::rebuild_text() {
    set_text_content(mEyebrow, i18n::pick("《重装机兵2 重制版》NDS 静态重编译 PC",
                                          "《重裝機兵2 重製版》NDS 靜態重編譯 PC",
                                          "Metal Max 2: Reloaded — Static Recompilation",
                                          "メタルマックス2 リローデッド 静的再コンパイル版"));
    set_text_content(mTitleText, i18n::pick("重装机兵2 重制版", "重裝機兵2 重製版", "METAL MAX 2: RELOADED", "METAL MAX 2: RELOADED"));
    if (mPlayButton) {
        const char* playLbl = app().telemetry.game_running
            ? i18n::pick("继续游戏", "繼續遊戲", "Resume Game", "ゲームを再開")
            : i18n::pick("开始游戏", "開始遊戲", "Launch Game", "ゲーム開始");
        mPlayButton->set_text(playLbl);
    }
    if (mSettingsButton) mSettingsButton->set_text(i18n::pick("系统设置", "系統設定", "Settings", "システム設定"));
    if (mStyleButton) {
        mStyleButton->set_text(app().settings.ui_style == 2
            ? i18n::pick("界面风格：经典版", "介面風格：經典版", "Interface style: Classic", "UIスタイル：クラシック")
            : i18n::pick("界面风格：荒原终端", "介面風格：荒原終端", "Interface style: Terminal", "UIスタイル：ターミナル"));
    }
    if (mSelectRomButton) mSelectRomButton->set_text(i18n::pick("选择 ROM...", "選擇 ROM...", "Select ROM...", "ROMを選択..."));
    if (mCreditsButton) mCreditsButton->set_text(i18n::pick("关于", "關於", "About", "概要"));
    if (mQuitButton) mQuitButton->set_text(i18n::pick("退出", "結束", "Quit", "終了"));
    mLastLang = app().settings.language;
}

void Prelaunch::update_status() {
    const bool ready = app().telemetry.rom_ready != 0;
    const bool running = app().telemetry.game_running != 0;
    const std::string lbl = app().telemetry.rom_label;

    if (mLastRomReady == int(ready) && mLastRunning == int(running) && mLastRomLabel == lbl) {
        return;
    }
    mLastRomReady = int(ready);
    mLastRunning = int(running);
    mLastRomLabel = lbl;

    mDocument->SetClass("rom-ready", ready);
    mDocument->SetClass("game-running", running);
    if (mRomStatus) {
        mRomStatus->SetClass("ready", ready);
        mRomStatus->SetClass("error", !ready);
    }
    set_text_content(mRomStatusLabel,
                     ready ? i18n::pick("ROM 已就绪", "ROM 已就緒", "ROM Ready", "ROM準備完了")
                           : i18n::pick("未找到 ROM", "未找到 ROM", "ROM Missing", "ROM未検出"));
    set_text_content(mRomDetail, lbl.empty() ? i18n::pick("请点击“选择 ROM”指定 .nds 文件",
                                                          "請點擊「選擇 ROM」指定 .nds 檔案",
                                                          "Click Select ROM to pick a .nds file",
                                                          "「ROMを選択」から.ndsファイルを指定してください")
                                             : lbl);
    rebuild_text();
}

void Prelaunch::show() {
    mHiding = false;
    Document::show();
    if (mDocument) {
        mDocument->SetAttribute("open", true);
        mDocument->SetClass("animate-in", true);
        mDocument->SetClass("game-running", app().telemetry.game_running != 0);
    }
    if (mRoot) {
        mRoot->SetAttribute("open", true);
    }
    focus();
}

void Prelaunch::hide(bool close) {
    mPendingClose = close;
    mHiding = true;
    mHideStartMs = SDL_GetTicks();
    if (mDocument && host::animations_enabled()) {
        mDocument->RemoveAttribute("open");
    } else {
        mHiding = false;
        Document::hide(close);
    }
}

void Prelaunch::update() {
    if (mHiding && SDL_GetTicks() - mHideStartMs >= 260) {
        mHiding = false;
        Document::hide(mPendingClose);
        return;
    }
    if (mLastLang != app().settings.language) {
        rebuild_text();
    }
    update_status();
    update_prompt_bar();
    Document::update();
}

void Prelaunch::update_prompt_bar() {
    if (!mPromptBar) return;
    const uint64_t rev = prompts::device_revision();
    const int running = app().telemetry.game_running != 0 ? 1 : 0;
    const int lang = app().settings.language;
    if (mLastPromptRev == rev && mLastPromptRunning == running && mLastPromptLang == lang) {
        return;
    }
    mLastPromptRev = rev;
    mLastPromptRunning = running;
    mLastPromptLang = lang;
    clear_children(mPromptBar);

    const auto device = prompts::active_device();
    const char* confirmFallback = device == prompts::DeviceKind::Keyboard ? "Enter" : "A";
    const char* cancelFallback = device == prompts::DeviceKind::Keyboard ? "Esc" : "B";
    std::string confirmIcon = device == prompts::DeviceKind::Keyboard
        ? std::string("res/prompts/kb_enter.png")
        : prompts::action_icon_path(::input::Action::A, device);
    std::string cancelIcon = device == prompts::DeviceKind::Keyboard
        ? std::string("res/prompts/kb_escape.png")
        : prompts::action_icon_path(::input::Action::B, device);

    prompts::append_prompt_item(mPromptBar, prompts::vertical_move_icon_path(device), "↑↓",
                                i18n::pick("选择", "選擇", "Move", "選択"));
    prompts::append_prompt_item(mPromptBar, confirmIcon, confirmFallback,
                                i18n::pick("确认", "確認", "Confirm", "決定"));
    if (running) {
        prompts::append_prompt_item(mPromptBar, cancelIcon, cancelFallback,
                                    i18n::pick("返回", "返回", "Back", "戻る"));
    }
}

bool Prelaunch::focus() {
    return mPlayButton ? mPlayButton->focus() : Document::focus();
}

bool Prelaunch::visible() const {
    return Document::visible();
}

bool Prelaunch::handle_nav_command(Rml::Event& event, NavCommand cmd) {
    if (cmd == NavCommand::Cancel && app().telemetry.game_running) {
        play_sound(kSoundWindowClose);
        hide(true);
        return true;
    }
    if (cmd == NavCommand::Up || cmd == NavCommand::Down) {
        Button* buttons[] = {
            mPlayButton.get(),
            mSettingsButton.get(),
            mStyleButton.get(),
            mSelectRomButton.get(),
            mCreditsButton.get(),
            mQuitButton.get(),
        };
        constexpr int kCount = static_cast<int>(sizeof(buttons) / sizeof(buttons[0]));
        const int direction = cmd == NavCommand::Down ? 1 : -1;
        auto* target = event.GetTargetElement();
        int current = -1;
        for (int i = 0; i < kCount; ++i) {
            if (buttons[i] != nullptr && buttons[i]->contains(target)) {
                current = i;
                break;
            }
        }
        if (current < 0) {
            for (int i = 0; i < kCount; ++i) {
                if (buttons[i] != nullptr && buttons[i]->focus()) {
                    play_sound(kSoundItemFocus);
                    return true;
                }
            }
            return false;
        }
        for (int step = 1; step <= kCount; ++step) {
            const int next = (current + direction * step + kCount) % kCount;
            if (buttons[next] != nullptr && buttons[next]->focus()) {
                play_sound(kSoundItemFocus);
                return true;
            }
        }
        return false;
    }
    return Document::handle_nav_command(event, cmd);
}

}  // namespace ui
