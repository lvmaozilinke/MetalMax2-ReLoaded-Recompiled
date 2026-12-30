#pragma once

#include <cstdint>

#if defined(_WIN32)
#  if defined(MM2R_UI_EXPORTS)
#    define MM2R_UI_API __declspec(dllexport)
#  else
#    define MM2R_UI_API __declspec(dllimport)
#  endif
#else
#  define MM2R_UI_API __attribute__((visibility("default")))
#endif

enum Mm2rAction : int32_t {
    MM2R_ACT_NONE = 0,
    MM2R_ACT_LAUNCH_GAME = 1,
    MM2R_ACT_RESUME_GAME = 2,
    MM2R_ACT_PAUSE_GAME = 3,
    MM2R_ACT_RESET_GAME = 4,
    MM2R_ACT_QUIT = 5,
    MM2R_ACT_SETTINGS_CHANGED = 6,
    MM2R_ACT_SAVE_BATTERY = 7,
    MM2R_ACT_SELECT_ROM = 8,
    MM2R_ACT_STEP_FRAME = 9,
    MM2R_ACT_FORCE_BRIGHT_CLEAR = 10,
    MM2R_ACT_TOGGLE_FULLSCREEN = 11,
    MM2R_ACT_IMPORT_SAVE = 12,
    MM2R_ACT_EXPORT_SAVE = 13,
    MM2R_ACT_CYCLE_LAYOUT = 14,
    MM2R_ACT_TOGGLE_SWAP = 15,
    MM2R_ACT_CYCLE_FILTER = 16,
    MM2R_ACT_RESTART_APP = 17,
    MM2R_ACT_SAVE_SLOT = 18,
    MM2R_ACT_LOAD_SLOT = 19,
    MM2R_ACT_NEXT_SLOT = 20,
    MM2R_ACT_PREV_SLOT = 21,
    MM2R_ACT_DELETE_SLOT = 22,
    MM2R_ACT_SET_SLOT = 23,
};

enum Mm2rControlIndex : int32_t {
    MM2R_CTRL_UP = 0,
    MM2R_CTRL_DOWN = 1,
    MM2R_CTRL_LEFT = 2,
    MM2R_CTRL_RIGHT = 3,
    MM2R_CTRL_A = 4,
    MM2R_CTRL_B = 5,
    MM2R_CTRL_X = 6,
    MM2R_CTRL_Y = 7,
    MM2R_CTRL_L = 8,
    MM2R_CTRL_R = 9,
    MM2R_CTRL_SELECT = 10,
    MM2R_CTRL_START = 11,
    MM2R_CTRL_OPEN_MENU = 12,
    MM2R_CTRL_FULLSCREEN = 13,
    MM2R_CTRL_FAST_FORWARD = 14,
    MM2R_CTRL_SLOT_SAVE = 15,
    MM2R_CTRL_SLOT_LOAD = 16,
    MM2R_CTRL_SLOT_PREV = 17,
    MM2R_CTRL_SLOT_NEXT = 18,
    MM2R_CTRL_COUNT = 19,
};

struct Mm2rUiSettings {
    int32_t language;
    int32_t screen_layout;
    int32_t swap_screens;
    int32_t window_scale;
    int32_t fullscreen;
    int32_t margin_width;
    int32_t volume;
    int32_t muted;
    int32_t skip_launcher;
    float ui_scale;
    int32_t pip_corner;
    int32_t pip_size;
    int32_t pip_prefer_outside;
    int32_t pip_border_width_bias;
    int32_t horizontal_split_bias;
    int32_t horizontal_small_pos_bias;
    int32_t graphics_filter;
    int32_t filter_strength;
    int32_t bottom_filter;
    int32_t bottom_filter_strength;
    int32_t fast_forward_speed;
    int32_t pause_unfocused;
    int32_t show_perf_overlay;
    int32_t overlay_flags;
    int32_t render_scale_3d;
    int32_t fps_120_experimental;
    int32_t ui_style;
    int32_t key_bindings[MM2R_CTRL_COUNT];
    int32_t pad_bindings[MM2R_CTRL_COUNT];
};
static_assert(sizeof(Mm2rUiSettings) == (27 + 2 * 19) * 4);

struct Mm2rDebugTelemetry {
    float fps;
    float cpu_speed_pct;
    float frame_ms;
    float max_frame_ms;
    uint32_t arm9_pc;
    uint32_t arm7_pc;
    uint32_t disp_a;
    uint32_t disp_b;
    uint16_t bright_a;
    uint16_t bright_b;
    uint16_t bld_cnt_a;
    uint16_t bld_cnt_b;
    uint32_t disp3d_cnt;
    int32_t polygon_count;
    int32_t vram_nz;
    int32_t pal_nz;
    int32_t oam_nz;
    uint64_t frame_count;
    int32_t paused;
    int32_t game_running;
    int32_t rom_ready;
    int32_t fast_forwarding;
    char rom_label[260];
    int32_t win_width;
    int32_t win_height;
    int32_t render_width_3d;
    int32_t render_height_3d;
    int32_t scale_3d;
    float submit_ms;
    int32_t mem_mb;
};

struct Mm2rSaveSlotInfo {
    int32_t exists;
    int32_t reserved;
    int64_t saved_at_unix;
    char screenshot_path[320];
};

typedef void (*Mm2rActionCallback)(int32_t action, int32_t arg, const char* path);

extern "C" {
MM2R_UI_API bool mm2r_ui_init(void* sdlWindow, const Mm2rUiSettings* initialSettings, Mm2rActionCallback onAction);
MM2R_UI_API void mm2r_ui_shutdown();
MM2R_UI_API bool mm2r_ui_handle_event(const void* sdlEvent);
MM2R_UI_API void mm2r_ui_update(const Mm2rDebugTelemetry* telemetry);
MM2R_UI_API void mm2r_ui_set_save_slots(const Mm2rSaveSlotInfo* slots, int32_t count, int32_t revision, int32_t currentSlot);
MM2R_UI_API void mm2r_ui_get_settings(Mm2rUiSettings* settings);
MM2R_UI_API void mm2r_ui_set_settings(const Mm2rUiSettings* settings);
MM2R_UI_API void mm2r_ui_show_toast(const char* type, const char* title, const char* message, int32_t durationMs);
MM2R_UI_API bool mm2r_ui_is_menu_open();
MM2R_UI_API bool mm2r_ui_is_system_menu_open();
MM2R_UI_API bool mm2r_ui_is_game_paused();
MM2R_UI_API void mm2r_ui_open_prelaunch();
MM2R_UI_API void mm2r_ui_hide_prelaunch();
MM2R_UI_API void mm2r_ui_open_menu_bar();
MM2R_UI_API void mm2r_ui_open_settings();
MM2R_UI_API int32_t mm2r_ui_get_active_prompt_device();
MM2R_UI_API bool mm2r_ui_vk_init(void* vkInstance, void* vkPhysicalDevice, void* vkDevice, void* vkQueue, uint32_t queueFamily);
MM2R_UI_API void mm2r_ui_vk_draw(void* vkCommandBuffer, void* vkImage, void* vkImageView,
    uint32_t vkFormat, uint32_t width, uint32_t height, uint32_t currentLayout);
MM2R_UI_API void mm2r_ui_vk_deinit();
}
