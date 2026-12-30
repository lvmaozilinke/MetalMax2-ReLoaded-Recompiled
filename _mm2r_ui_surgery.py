#!/usr/bin/env python3
# One-shot deterministic trim of the copied MM3 UI sources for MM2R.
from pathlib import Path
import sys
import traceback

ROOT = Path(__file__).resolve().parent
UI = ROOT / "src" / "ui" / "src"
FILES = [
    "mm2r_ui_api.h", "mm2r_ui_api.cpp", "document.cpp", "window.cpp",
    "prelaunch.cpp", "prelaunch.hpp", "menu_bar.cpp", "menu_bar.hpp",
    "overlay.cpp", "overlay.hpp", "settings_window.cpp", "settings_window.hpp",
    "save_slots_window.cpp", "controls_window.cpp", "debug_window.cpp", "ui.cpp",
]


class EditError(Exception):
    pass


def need(cond, msg):
    if not cond:
        raise EditError(msg)


def cut(s, start, end, label=""):
    i = s.find(start)
    need(i >= 0, f"missing start ({label}): {start[:100]!r}")
    j = s.find(end, i + len(start))
    need(j >= 0, f"missing end ({label}): {end[:100]!r}")
    return s[:i] + s[j:]


def rep(s, old, new, count=1):
    c = s.count(old)
    if count == -1:
        need(c >= 1, f"expected >=1 occurrence, got 0: {old[:140]!r}")
    else:
        need(c == count, f"expected {count} occurrence(s), got {c}: {old[:140]!r}")
    return s.replace(old, new)


texts = {}
newlines = {}
backup_dir = ROOT / "_mm2r_ui_originals"
for name in FILES:
    # If a pristine backup exists, always transform from it (idempotent reruns).
    src = backup_dir / name if (backup_dir / name).exists() else UI / name
    b = src.read_bytes()
    txt = b.decode("utf-8")
    newlines[name] = "\r\n" if "\r\n" in txt else "\n"
    texts[name] = txt.replace("\r\n", "\n")


def apply_line_ops(name, ops):
    lines = texts[name].splitlines(keepends=True)
    for start, end, new, must_start, must_end in sorted(ops, key=lambda o: -o[0]):
        need(1 <= start <= end <= len(lines), f"{name}: bad range {start}-{end} (have {len(lines)})")
        if must_start is not None:
            need(must_start in lines[start - 1],
                 f"{name}:{start} expected {must_start!r}, got {lines[start - 1]!r}")
        if must_end is not None:
            need(must_end in lines[end - 1],
                 f"{name}:{end} expected {must_end!r}, got {lines[end - 1]!r}")
        if new is None:
            repl_lines = []
        else:
            need(new.endswith("\n"), f"{name}: replacement for {start}-{end} lacks newline")
            repl_lines = new.splitlines(keepends=True)
        lines[start - 1:end] = repl_lines
    texts[name] = "".join(lines)


# ---------------------------------------------------------------------------
# mm2r_ui_api.cpp: include settings window + new open_settings export
# ---------------------------------------------------------------------------
s = texts["mm2r_ui_api.cpp"]
s = rep(s, '#include "prompts.hpp"\n#include "ui.hpp"',
        '#include "prompts.hpp"\n#include "settings_window.hpp"\n#include "ui.hpp"')
s = rep(s, '\nMM2R_UI_API int32_t mm2r_ui_get_active_prompt_device(void) {',
        '\nMM2R_UI_API void mm2r_ui_open_settings() {\n'
        '    if (sUiReady) ui::pop_to_or_push<ui::SettingsWindow>([](auto& w) { w.rebuild_for_language(); });\n'
        '}\n'
        '\nMM2R_UI_API int32_t mm2r_ui_get_active_prompt_device(void) {')
texts["mm2r_ui_api.cpp"] = s

# ---------------------------------------------------------------------------
# window.cpp branding
# ---------------------------------------------------------------------------
s = texts["window.cpp"]
s = rep(s, "NDS-03", "NDS-02R")
texts["window.cpp"] = s

# ---------------------------------------------------------------------------
# prelaunch.cpp
# ---------------------------------------------------------------------------
s = texts["prelaunch.cpp"]
s = rep(s, '#include "wan_window.hpp"\n', "")
s = rep(s,
        '        <terminal-chip><badge>MM3</badge><span>RECOMP</span></terminal-chip>\n'
        '        <terminal-serial>NDS-03 // CARAVAN NET <span id="server-status-dot" class="online-dot checking">CHECKING...</span></terminal-serial>\n',
        '        <terminal-chip><badge>MM2R</badge><span>RECOMP</span></terminal-chip>\n'
        '        <terminal-serial>NDS-02R // CARAVAN NET</terminal-serial>\n')
s = rep(s, "            <wanted-number>03</wanted-number>\n",
        "            <wanted-number>02R</wanted-number>\n")
s = rep(s, "            <span>POWER</span><b>NDS // 03</b>\n",
        "            <span>POWER</span><b>NDS // 02R</b>\n")
s = rep(s,
        '                <eyebrow id="eyebrow">Metal Max 3 Static Recompilation</eyebrow>\n'
        '                <title-text id="title-text">METAL MAX 3</title-text>\n',
        '                <eyebrow id="eyebrow">Metal Max 2: Reloaded Static Recompilation</eyebrow>\n'
        '                <title-text id="title-text">METAL MAX 2: RELOADED</title-text>\n')
s = rep(s,
        '"原版游戏信息 · Metal Max 3", "原版遊戲資訊 · Metal Max 3", "Original Game · Metal Max 3", "原作ゲーム情報 · メタルマックス3"',
        '"原版游戏信息 · Metal Max 2: Reloaded", "原版遊戲資訊 · Metal Max 2: Reloaded", "Original Game · Metal Max 2: Reloaded", "原作ゲーム情報 · メタルマックス2 リローデッド"')
s = rep(s,
        '"2010 年 7 月 29 日（Nintendo DS）", "2010 年 7 月 29 日（Nintendo DS）", "July 29, 2010 (Nintendo DS)", "2010年7月29日（ニンテンドーDS）"',
        '"2011 年 12 月 8 日（Nintendo DS）", "2011 年 12 月 8 日（Nintendo DS）", "December 8, 2011 (Nintendo DS)", "2011年12月8日（ニンテンドーDS）"')
s = rep(s, 'const Rml::String valDev = "Cattle Call / Enterbrain / Crea-Tech";',
        'const Rml::String valDev = "Cattle Call / Crea-Tech / Enterbrain / Kadokawa Games";')
# Remove the MM3 director credit (not part of the requested MM2R credits).
s = cut(s,
        '    const Rml::String lblDir = i18n::pick("导演", "導演", "Director", "ディレクター");\n',
        '    const Rml::String lblDesign = i18n::pick(',
        "credits director declarations")
s = rep(s, '    rml += "<div class=\\"credits-row\\"><span class=\\"credits-key\\">" + lblDir + "</span><span class=\\"credits-val\\">" + valDir + "</span></div>";\n', "")
s = rep(s,
        '"广冈政树、山本贵嗣", "廣岡政樹、山本貴嗣", "Masaki Hirooka, Tatsushi Yamamoto", "廣岡政樹、山本貴嗣"',
        '"山本贵嗣（Tatsushi Yamamoto）", "山本貴嗣（Tatsushi Yamamoto）", "Tatsushi Yamamoto", "山本貴嗣（Tatsushi Yamamoto）"')
s = rep(s, '    mServerStatus = mDocument->GetElementById("server-status-dot");\n', "")
# Remove roguelike + online buttons (keep play button and the rest).
s = cut(s,
        '    // 标题界面直接进入肉鸽远征：宿主打开独立 RmlUi 覆盖层并使用自己的存档，\n',
        '    mSettingsButton = std::make_unique<Button>(mMenuList, "");',
        "prelaunch roguelike/online buttons")
s = rep(s,
        '    set_text_content(mEyebrow, i18n::pick("《重装机兵3》NDS 静态重编译 PC",\n'
        '                                          "《重裝機兵3》NDS 靜態重編譯 PC",\n'
        '                                          "Metal Max 3 — Static Recompilation",\n'
        '                                          "メタルマックス3 静的再コンパイル版"));\n'
        '    set_text_content(mTitleText, i18n::pick("重装机兵3", "重裝機兵3", "METAL MAX 3", "METAL MAX 3"));\n',
        '    set_text_content(mEyebrow, i18n::pick("《重装机兵2 重制版》NDS 静态重编译 PC",\n'
        '                                          "《重裝機兵2 重製版》NDS 靜態重編譯 PC",\n'
        '                                          "Metal Max 2: Reloaded — Static Recompilation",\n'
        '                                          "メタルマックス2 リローデッド 静的再コンパイル版"));\n'
        '    set_text_content(mTitleText, i18n::pick("重装机兵2 重制版", "重裝機兵2 重製版", "METAL MAX 2: RELOADED", "METAL MAX 2: RELOADED"));\n')
s = rep(s,
        '    if (mRoguelikeButton) mRoguelikeButton->set_text(i18n::pick("肉鸽远征", "肉鴿遠征", "Roguelike Expedition", "ローグライク遠征"));\n'
        '    if (mOnlineButton) mOnlineButton->set_text(i18n::pick("联机对战", "連線對戰", "Online", "オンライン"));\n', "")
s = rep(s, '    mLastServerOnline = -99;\n', "")
# Drop the online server status block at the start of update_status().
s = cut(s,
        '    const int srvOnline = app().telemetry.wan_server_online;\n',
        '    const bool ready = app().telemetry.rom_ready != 0;',
        "prelaunch update_status server status")
s = rep(s, '            mRoguelikeButton.get(),\n            mOnlineButton.get(),\n', "")
texts["prelaunch.cpp"] = s

# prelaunch.hpp
s = texts["prelaunch.hpp"]
for old in [
    '    Rml::Element* mServerStatus = nullptr;\n',
    '    std::unique_ptr<Button> mRoguelikeButton;\n',
    '    std::unique_ptr<Button> mOnlineButton;\n',
    '    int mLastServerOnline = -99;\n',
    '    int mLastServerPingMs = -99;\n',
]:
    s = rep(s, old, "")
texts["prelaunch.hpp"] = s

# ---------------------------------------------------------------------------
# menu_bar.cpp
# ---------------------------------------------------------------------------
s = texts["menu_bar.cpp"]
for inc in ['#include "roguelike_window.hpp"\n', '#include "wan_window.hpp"\n',
            '#include <RmlUi/Core/Elements/ElementFormControlInput.h>\n']:
    s = rep(s, inc, "")
s = rep(s, '<popup-brand><badge>MM3</badge>', '<popup-brand><badge>MM2R</badge>')
s = rep(s, 'bool sChatInputOpen = false;\n', "")
s = cut(s, 'constexpr int kChatMaxLength = 120;\n', '}  // namespace\n', "menu_bar chat input")
s = cut(s,
        '    // 肉鸽模式：独立界面由宿主推送标记，点击后先打开窗口再让宿主刷新当前画面。\n',
        '    mTabBar->add_tab(i18n::pick("即时存档"',
        "menu_bar roguelike tab")
s = cut(s,
        '    // 广域网联机:独立的满屏窗口,复用同一份文档栈(再次点击会回到已有实例)。\n',
        '    // 叠加层一键开关:文案随当前状态切换,点击后立即生效并刷新菜单栏文案。\n',
        "menu_bar online/chat tabs")
s = cut(s,
        '    // 联机状态(上线 / 下线)变化时重建页签,动态增删「发消息」入口。\n',
        '    if (mRebuildPending) {\n', "menu_bar wan update check")
texts["menu_bar.cpp"] = s

# menu_bar.hpp
s = texts["menu_bar.hpp"]
s = rep(s,
        '    // 上一次观察到的联机状态,用于动态增删「发消息」页签。\n'
        '    int32_t mLastWanActive = 0;\n', "")
texts["menu_bar.hpp"] = s

# ---------------------------------------------------------------------------
# overlay.cpp
# ---------------------------------------------------------------------------
s = texts["overlay.cpp"]
s = cut(s, '    <div id="wan-match-overlay" class="wan-match-overlay">\n',
        '    <perf-hud id="perf-hud"></perf-hud>\n', "overlay wan rml")
s = rep(s, '    <chat-stack id="chat-stack"></chat-stack>\n', "")
s = cut(s, '// 聊天小浮窗最多保留最近 3 条,再多就把最旧的一条顶掉。\n',
        'Rml::Element* create_toast(Rml::Element* parent, const Toast& toast) {\n', "overlay chat constants")
s = cut(s, '// 聊天气泡:发送者与正文一律走 append_text,避免玩家昵称/消息里的 < > & 破坏 RML 结构。\n',
        'Rml::Element* create_menu_notification(Rml::Element* parent) {\n', "overlay create_chat_bubble")
s = cut(s, "// 定长 char[] 字段可能被宿主完全写满而不带 '\\0',按容量做有界读取。\n",
        '}  // namespace\n', "overlay wan helpers")
s = rep(s, '    mEnemyStats = mDocument ? mDocument->GetElementById("enemy-stats") : nullptr;\n', "")
s = cut(s, '    mChatStackElement = mDocument ? mDocument->GetElementById("chat-stack") : nullptr;\n',
        '    listen(mDocument, Rml::EventId::Click, [](Rml::Event& event) {\n', "overlay chat/wan element members")
s = cut(s, '        const auto chatIt = std::find_if(\n',
        '        const auto it = std::find_if(mDisplayedToasts.begin(), mDisplayedToasts.end(),\n',
        "overlay chat transition listener")
s = rep(s, '    update_chats();\n', "")
s = rep(s, '    update_wan_match_loading();\n', "")
s = cut(s, '    if (mEnemyStats) {\n', '    Document::update();\n', "overlay update enemy stats")
s = cut(s, 'void Overlay::update_wan_match_loading() {\n', 'void Overlay::update_perf_hud() {\n',
        "overlay update_wan_match_loading")
s = rep(s, 'app().settings.overlay_flags & 0x0F;', 'app().settings.overlay_flags & 0x07;')
s = rep(s, '或 4 个显示项全部取消勾选时', '或 3 个显示项全部取消勾选时')
s = rep(s,
        '    const bool show =\n'
        '        app().settings.show_perf_overlay && app().telemetry.game_running &&\n'
        '        (flags != 0 || app().telemetry.hd_status != 0);\n',
        '    const bool show =\n'
        '        app().settings.show_perf_overlay && app().telemetry.game_running && flags != 0;\n')
s = cut(s, '    if ((flags & 0x08) != 0 && t.wan_active != 0) {\n', '    if (hud.empty()) {\n',
        "overlay wan/hd perf hud blocks")
s = rep(s, '    // 例如只勾选了联机行但当前未联机:宁可不显示,也不留一个空框遮挡画面。\n',
        '    // 没有任何可显示的叠加层内容:宁可不显示,也不留一个空框遮挡画面。\n')
s = cut(s, '        // 联机聊天走独立的小浮窗,不参与系统 Toast 的互相顶替。\n',
        '        if (mMenuNotificationElement) {\n', "overlay chat toast dispatch")
s = cut(s, 'void Overlay::handle_chat_toast(const Toast& toast) {\n', 'void Overlay::check_menu_notification() {\n',
        "overlay chat toast handlers")
texts["overlay.cpp"] = s

# overlay.hpp
s = texts["overlay.hpp"]
s = cut(s, '    // 联机聊天小浮窗:与系统 Toast 完全独立,最多同时保留 kMaxChatBubbles 条。\n',
        '    void check_toasts();\n', "overlay.hpp DisplayedChat")
s = rep(s, '    void handle_chat_toast(const Toast& toast);\n', "")
s = rep(s, '    void update_chats();\n', "")
s = rep(s, '    void update_wan_match_loading();\n', "")
s = rep(s, '    std::vector<DisplayedChat> mDisplayedChats;\n', "")
s = rep(s, '    Rml::Element* mEnemyStats = nullptr;\n', "")
s = rep(s, '    Rml::String mLastStats;\n', "")
s = rep(s, '    Rml::Element* mChatStackElement = nullptr;\n', "")
s = cut(s, '    Rml::Element* mWanLoadOverlay = nullptr;\n',
        '    std::optional<clock::time_point> mMenuNotificationShownAt;\n', "overlay.hpp wan members")
texts["overlay.hpp"] = s

# ---------------------------------------------------------------------------
# settings_window.hpp
# ---------------------------------------------------------------------------
apply_line_ops("settings_window.hpp", [
    (100, 108, None, '    // 游戏数据页:左栏指针', '    bool mGameDataOnlyMissing = false;'),
    (90, 98, None, '    Pane* mCheatLeftPane = nullptr;', '    std::vector<unsigned char> mCustomCheatEnabled;'),
    (68, 84, None, '    int32_t mInitialHdBattleBg = 0;', '    std::array<int32_t, 15> mInitialVehicleSeatLimits{};'),
    (59, 61, None, '    // 「游戏数据」页签', '    void select_game_data(int selection);'),
    (46, 46, None, '    void build_cheats_tab(Rml::Element* content);', None),
    (44, 44, None, '    void build_game_data_tab(Rml::Element* content);', None),
    (40, 40, None, '    void build_experimental_tab(Rml::Element* content);', None),
    (20, 20, None, '    void open_cheats_tab();', None),
])

# ---------------------------------------------------------------------------
# settings_window.cpp
# ---------------------------------------------------------------------------
new_snapshot = '''void SettingsWindow::snapshot_restart_settings() {
    mInitialRenderScale3D = cfg().render_scale_3d;
}
'''
new_hide = '''void SettingsWindow::hide(bool close) {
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
'''
apply_line_ops("settings_window.cpp", [
    (3272, 3458, None, 'void SettingsWindow::build_cheats_tab(Rml::Element* content) {', None),
    (2727, 3105, None, 'void SettingsWindow::build_game_data_tab(Rml::Element* content) {', '}'),
    (2596, 2676, None, '    // 战斗调试：属性倍率只影响之后入场的敌人。', '));'),
    (1498, 2330, None, 'void SettingsWindow::build_experimental_tab(Rml::Element* content) {', '}'),
    (1474, 1481, None, '    bool_row(left, right,', '));'),
    (1465, 1472, None, '    overlay_flag_row(left, right,', '));'),
    (1397, 1422, None, '    // Battle Camera Zoom (16:9 side black-bar mitigation)', '    }'),
    (1359, 1371, None, '    // HD battle backdrop package', '));'),
    (336, 695, None, '// ---- 金手指(共 48 项,bit0..bit41 与 bit50..bit54 开关 + bit42..bit49 多档倍率) ----', ''),
    (239, 291, None, '// ---- 游戏数据页:实时背包 / 战车', ''),
    (187, 194, None, 'const char* battle_zoom_label(int mode) {', '}'),
    (120, 121, None, '    case A::DeveloperTools:', '    case A::OpenCheats:'),
    (880, 889, None, '    if (activeTab == kCheatsTabIndex) {', '    }'),
    (802, 870, None, '    if (activeTab != kCheatsTabIndex) {', '    }'),
    (734, 779, new_hide, 'void SettingsWindow::hide(bool close) {', '}'),
    (703, 726, new_snapshot, 'void SettingsWindow::snapshot_restart_settings() {', '}'),
    (976, 978, None, '    // 「金手指」固定追加在最后', 'build_cheats_tab(c); });'),
    (972, 973, None, '    add_tab(i18n::pick("游戏数据"', 'build_game_data_tab(c); });'),
    (964, 965, None, '    add_tab(i18n::pick("实验性功能"', 'build_experimental_tab(c); });'),
    (951, 953, None, 'void SettingsWindow::open_cheats_tab() {', '}'),
    (47, 48, None, '// 「战斗调试」敌人入场 HP 覆盖的上限。', 'constexpr int kMaxEnemyHpOverride = 9999999;'),
])

s = texts["settings_window.cpp"]
s = rep(s, '#include "custom_cheats_window.hpp"\n', "")
s = rep(s, 'constexpr int kControlsTabIndex = 4;', 'constexpr int kControlsTabIndex = 3;')
s = rep(s, 'constexpr int kDebugTabIndex = 5;', 'constexpr int kDebugTabIndex = 4;')
s = rep(s, 'constexpr int kGameDataTabIndex = 6;\n', '')
s = rep(s, 'constexpr int kGeneralTabIndex = 7;', 'constexpr int kGeneralTabIndex = 5;')
s = rep(s, 'constexpr int kCheatsTabIndex = 8;\n', '')
s = rep(s, '    cfg().overlay_flags &= 0x0F;', '    cfg().overlay_flags &= 0x07;')
s = rep(s, '// 叠加层显示项(overlay_flags 的低 4 位):可以只留自己关心的行,避免遮住画面。',
        '// 叠加层显示项(overlay_flags 的低 3 位):可以只留自己关心的行,避免遮住画面。')
s = rep(s, '        "画质与性能设置。注意：渲染分辨率与战斗场景高清材质包修改后需要重启游戏才会生效"',
        '        "画质与性能设置。注意：渲染分辨率修改后需要重启游戏才会生效"')
s = rep(s, '        "畫質與效能設定。注意：渲染解析度與戰鬥場景高畫質材質包修改後需要重啟遊戲才會生效"',
        '        "畫質與效能設定。注意：渲染解析度修改後需要重啟遊戲才會生效"')
s = rep(s, '        "Quality and performance settings. The render resolution and HD battle texture pack take effect only after a restart "',
        '        "Quality and performance settings. The render resolution takes effect only after a restart "')
s = rep(s, '        "画質と性能の設定です。描画解像度と戦闘シーン HD テクスチャパックはゲームの再起動が必要です"',
        '        "画質と性能の設定です。描画解像度はゲームの再起動が必要です"')
s = rep(s, '        // 第 8 个页签(索引 7)就是「通用 · 语言」。', '        // 最后一个页签(索引 5)就是「通用 · 语言」。')
s = rep(s, '    for (A a : {A::OpenMenu, A::Fullscreen, A::FastForward, A::OpenCheats, A::DeveloperTools}) {',
        '    for (A a : {A::OpenMenu, A::Fullscreen, A::FastForward}) {')
s = rep(s, '.mm3save / .sav', '.sav', -1)
texts["settings_window.cpp"] = s

# ---------------------------------------------------------------------------
# ui.cpp
# ---------------------------------------------------------------------------
s = texts["ui.cpp"]
s = rep(s, 'namespace ui::developer_tools { bool open(); }\n', "")
s = rep(s, 'bool sCheatsAxisHeld = false;\n', "")
s = cut(s, 'bool sDevAxisHeld = false;\nbool shortcut_pressed(',
        'std::vector<std::unique_ptr<Document>> sDocumentStack;\n', "ui.cpp shortcut_pressed helper")
s = rep(s, '    sDevAxisHeld = sCheatsAxisHeld = false;\n', "")
s = cut(s, '    if (app().bindings && shortcut_pressed(event, *app().bindings, ::input::Action::OpenCheats, sCheatsAxisHeld) &&\n',
        '    SDL_Event ev = event;\n', "ui.cpp OpenCheats hotkey")
s = cut(s, '    if (app().bindings && shortcut_pressed(event, *app().bindings, ::input::Action::DeveloperTools, sDevAxisHeld) &&\n',
        '    if (!uiWasVisible && ev.type == SDL_EVENT_KEY_DOWN && !ev.key.repeat &&\n', "ui.cpp DeveloperTools hotkey")
texts["ui.cpp"] = s

# ---------------------------------------------------------------------------
# controls_window.cpp
# ---------------------------------------------------------------------------
s = texts["controls_window.cpp"]
s = rep(s, '    for (A a : {A::OpenMenu, A::Fullscreen, A::FastForward, A::OpenCheats, A::DeveloperTools}) {',
        '    for (A a : {A::OpenMenu, A::Fullscreen, A::FastForward}) {')
s = rep(s, '    case A::DeveloperTools: return i18n::pick("开发者工具（需 --dev-tools）", "開發者工具（需 --dev-tools）", "Developer tools (--dev-tools)", "開発ツール (--dev-tools)");\n', "")
s = rep(s, '    case A::OpenCheats: return i18n::pick("打开金手指面板", "開啟金手指面板", "Open Cheats", "チート画面を開く");\n', "")
texts["controls_window.cpp"] = s

# ---------------------------------------------------------------------------
# debug_window.cpp: MM3 save path in prompts -> mm2r.sav
# ---------------------------------------------------------------------------
s = texts["debug_window.cpp"]
s = rep(s, "data/saves/mm3.sav", "data/saves/mm2r.sav", -1)
texts["debug_window.cpp"] = s

# ---------------------------------------------------------------------------
# Global symbol renames across all 16 touched files.
# ---------------------------------------------------------------------------
for name in FILES:
    s = texts[name]
    s = s.replace("mm3_ui_", "mm2r_ui_")
    s = s.replace("MM3_", "MM2R_")
    s = s.replace("Mm3", "Mm2r")
    s = s.replace("MM3", "MM2R")
    texts[name] = s


# ---------------------------------------------------------------------------
# Report only: are there any suspicious leftovers in the transformed sources?
# ---------------------------------------------------------------------------
suspicious = [
    r"MM3|Mm3|mm3", r"\bwan\b|wan_|WanWindow", r"roguelike|Roguelike",
    r"ChatInput|chat_|open_chat_input|handle_chat_toast|update_chats|mDisplayedChats",
    r"enemy-stats|enemy_stats|mEnemyStats|mLastStats",
    r"Cheat|cheat_flags|mCheat|CustomCheat", r"GameData|game_data|mGameData",
    r"OpenCheats|DeveloperTools|open_cheats_tab", r"bounded_string",
    r"battle_zoom_label|kMaxEnemyHpOverride",
    r"hd_battle_bg|battle_camera_zoom|hd_status_overlay|hd_status|mInitialHd|mInitialTank|mInitialRmi|mInitialDifficulty|mInitialScrap|mInitialSubjobs|mInitialSubjobDedup|mInitialDialog|mInitialNpc|mInitialDisabled|mInitialStamp|mInitialVehicle|mInitialAllowDog",
    r"build_experimental_tab|build_game_data_tab|build_cheats_tab",
    r"mServerStatus|mRoguelikeButton|mOnlineButton|mLastServerOnline|mLastServerPingMs|mLastWanActive",
    r"mWanLoad|update_wan_match_loading|wan-match-overlay",
]

import re

problems = []
for name in FILES:
    for i, line in enumerate(texts[name].splitlines(), 1):
        for pat in suspicious:
            if re.search(pat, line):
                problems.append(f"{name}:{i}: {line.strip()[:180]}")
                break

# Hard sanity checks.
sw = texts["settings_window.cpp"]
need(sw.count("void SettingsWindow::build_") == 7,
     f"settings_window.cpp expected build_tabs + 6 build_*_tab definitions, got {sw.count('void SettingsWindow::build_')}")
for fn in ("build_display_tab", "build_quality_tab", "build_audio_tab", "build_controls_tab", "build_debug_tab", "build_general_tab"):
    need(f"void SettingsWindow::{fn}(Rml::Element* content)" in sw, f"missing {fn}")
need("kControlsTabIndex = 3;" in sw and "kDebugTabIndex = 4;" in sw and "kGeneralTabIndex = 5;" in sw,
     "settings tab indices were not updated correctly")
need("kGameDataTabIndex" not in sw and "kCheatsTabIndex" not in sw, "old tab constants survived")
need("A::OpenCheats" not in sw and "A::DeveloperTools" not in sw, "removed input actions survived in settings")
need('void mm2r_ui_open_settings()' in texts["mm2r_ui_api.cpp"], "missing open_settings implementation")
need('void mm2r_ui_open_settings();' in texts["mm2r_ui_api.h"], "missing open_settings declaration")

if "--check-only" in sys.argv:
    print("CHECK ONLY: transformations build OK")
    if problems:
        print("SUSPICIOUS LEFTOVER LINES:")
        print("\n".join(problems))
    else:
        print("No suspicious leftovers.")
    sys.exit(0)

if problems:
    print("SUSPICIOUS LEFTOVER LINES (not necessarily fatal; review after apply):")
    print("\n".join(problems))

# Backup originals only once.
backup_dir = ROOT / "_mm2r_ui_originals"
if not backup_dir.exists():
    backup_dir.mkdir()
    for name in FILES:
        (backup_dir / name).write_bytes((UI / name).read_bytes())

# Write all files atomically-ish (all transformations already computed).
for name in FILES:
    nl = newlines[name]
    out = texts[name].replace("\n", nl).encode("utf-8")
    (UI / name).write_bytes(out)
    print(f"WROTE {name} ({len(out)} bytes)")
print("OK: mm2r UI surgical trim applied.")
