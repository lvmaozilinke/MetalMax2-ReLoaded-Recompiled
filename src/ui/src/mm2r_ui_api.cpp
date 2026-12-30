#include "mm2r_ui_api.h"

#include "app.hpp"
#include "host.hpp"
#include "menu_bar.hpp"
#include "overlay.hpp"
#include "prelaunch.hpp"
#include "prompts.hpp"
#include "settings_window.hpp"
#include "ui.hpp"

#include <SDL3/SDL.h>
#include <chrono>
#include <cstring>

namespace {
bool sUiReady = false;

void normalize(Mm2rUiSettings& s) noexcept {
    s.overlay_flags &= 0x07;
    s.ui_style = s.ui_style == 2 ? 2 : 1;
    if (s.pip_border_width_bias < 1 || s.pip_border_width_bias > 65) s.pip_border_width_bias = 33;
}
}

MM2R_UI_API bool mm2r_ui_init(void* sdlWindow, const Mm2rUiSettings* initialSettings, Mm2rActionCallback onAction) {
    if (sUiReady) return true;
    if (!sdlWindow) return false;
    auto& a = ui::app();
    if (initialSettings) {
        a.settings = *initialSettings;
        normalize(a.settings);
        a.sync_bindings_from_settings();
    } else {
        a.sync_settings_from_bindings();
        normalize(a.settings);
    }
    a.actionCallback = onAction;
    if (!ui::host::init(static_cast<SDL_Window*>(sdlWindow))) return false;
    if (!ui::initialize()) {
        ui::host::shutdown();
        a.actionCallback = nullptr;
        return false;
    }
    ui::push_document(std::make_unique<ui::Overlay>(), true, true);
    ui::push_document(std::make_unique<ui::MenuBar>(), false);
    if (!a.settings.skip_launcher) ui::push_document(std::make_unique<ui::Prelaunch>(), true);
    sUiReady = true;
    return true;
}

MM2R_UI_API void mm2r_ui_shutdown() {
    if (!sUiReady) return;
    ui::shutdown();
    ui::host::shutdown();
    ui::app().actionCallback = nullptr;
    sUiReady = false;
}

MM2R_UI_API bool mm2r_ui_handle_event(const void* sdlEvent) {
    if (!sUiReady || !sdlEvent) return false;
    return ui::handle_event(*static_cast<const SDL_Event*>(sdlEvent));
}

MM2R_UI_API void mm2r_ui_update(const Mm2rDebugTelemetry* telemetry) {
    if (!sUiReady) return;
    if (telemetry) ui::app().telemetry = *telemetry;
    ui::update();
}

MM2R_UI_API void mm2r_ui_set_save_slots(const Mm2rSaveSlotInfo* slots, int32_t count, int32_t revision, int32_t currentSlot) {
    if (!sUiReady) return;
    auto& a = ui::app();
    int n = count < 0 ? 0 : (count > ui::kSaveSlotCount ? ui::kSaveSlotCount : count);
    for (int i = 0; i < ui::kSaveSlotCount; ++i) {
        a.save_slots[i] = (slots != nullptr && i < n) ? slots[i] : Mm2rSaveSlotInfo{};
    }
    a.save_slots_count = n;
    a.save_slots_revision = revision;
    a.save_current_slot = currentSlot;
}

MM2R_UI_API void mm2r_ui_get_settings(Mm2rUiSettings* outSettings) {
    if (!outSettings) return;
    ui::app().sync_settings_from_bindings();
    *outSettings = ui::app().settings;
}

MM2R_UI_API void mm2r_ui_set_settings(const Mm2rUiSettings* settings) {
    if (!settings) return;
    ui::app().settings = *settings;
    normalize(ui::app().settings);
    ui::app().sync_bindings_from_settings();
    ui::apply_scale();
    ui::rebuild_localized_documents();
}

MM2R_UI_API void mm2r_ui_show_toast(const char* type, const char* title, const char* message, int32_t durationMs) {
    if (!sUiReady) return;
    ui::push_toast({
        type ? type : "info",
        title ? title : "",
        message ? message : "",
        std::chrono::milliseconds(durationMs < 0 ? 0 : (durationMs == 0 ? 2500 : durationMs)),
    });
}

MM2R_UI_API bool mm2r_ui_is_menu_open() {
    return sUiReady && ui::any_document_visible();
}

MM2R_UI_API bool mm2r_ui_is_system_menu_open() {
    if (!sUiReady) return false;
    const auto* top = ui::top_document();
    return top && top->visible() && !top->allows_menu_above();
}

MM2R_UI_API bool mm2r_ui_is_game_paused() {
    if (!sUiReady) return false;
    return ui::app().telemetry.paused != 0 || ui::is_prelaunch_open();
}

MM2R_UI_API void mm2r_ui_open_prelaunch() {
    if (sUiReady) ui::pop_to_or_push<ui::Prelaunch>([](auto&) {});
}

MM2R_UI_API void mm2r_ui_hide_prelaunch() {
    if (!sUiReady) return;
    if (auto* doc = ui::find_document(ui::DocumentScope::Prelaunch)) static_cast<ui::Prelaunch*>(doc)->hide(true);
}

MM2R_UI_API void mm2r_ui_open_menu_bar() {
    if (!sUiReady) return;
    if (auto* mb = ui::find_document(ui::DocumentScope::MenuBar)) mb->show();
    else ui::push_document(std::make_unique<ui::MenuBar>(), true);
}

MM2R_UI_API void mm2r_ui_open_settings() {
    if (sUiReady) ui::pop_to_or_push<ui::SettingsWindow>([](auto& w) { w.rebuild_for_language(); });
}

MM2R_UI_API int32_t mm2r_ui_get_active_prompt_device(void) {
    return static_cast<int32_t>(ui::prompts::active_device());
}

MM2R_UI_API bool mm2r_ui_vk_init(void* vkInstance, void* vkPhysicalDevice, void* vkDevice, void* vkQueue, uint32_t queueFamily) {
    return ui::host::vk_init(vkInstance, vkPhysicalDevice, vkDevice, vkQueue, queueFamily);
}

MM2R_UI_API void mm2r_ui_vk_draw(void* vkCommandBuffer, void* vkImage, void* vkImageView, uint32_t vkFormat,
    uint32_t width, uint32_t height, uint32_t currentLayout) {
    ui::host::vk_draw(vkCommandBuffer, vkImage, vkImageView, vkFormat, width, height, currentLayout);
}

MM2R_UI_API void mm2r_ui_vk_deinit() { ui::host::vk_deinit(); }
