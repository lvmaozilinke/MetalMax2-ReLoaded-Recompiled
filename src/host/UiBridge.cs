using System.Runtime.InteropServices;
using NDSRenderer;
using Silk.NET.Vulkan;

namespace MetalMax2R;

internal enum Mm2rAction : int
{
    None = 0,
    LaunchGame = 1,
    ResumeGame = 2,
    PauseGame = 3,
    ResetGame = 4,
    Quit = 5,
    SettingsChanged = 6,
    SaveBattery = 7,
    SelectRom = 8,
    StepFrame = 9,
    ForceBrightClear = 10,
    ToggleFullscreen = 11,
    ImportSave = 12,
    ExportSave = 13,
    CycleLayout = 14,
    ToggleSwap = 15,
    CycleFilter = 16,
    RestartApp = 17,
    SaveSlot = 18,
    LoadSlot = 19,
    NextSlot = 20,
    PrevSlot = 21,
    DeleteSlot = 22,
    SetSlot = 23,
}

internal static unsafe class UiBridge
{
    public const int ControlCount = 19;

    [StructLayout(LayoutKind.Sequential)]
    public struct Mm2rUiSettings
    {
        public int Language;
        public int ScreenLayout;
        public int SwapScreens;
        public int WindowScale;
        public int Fullscreen;
        public int MarginWidth;
        public int Volume;
        public int Muted;
        public int SkipLauncher;
        public float UiScale;
        public int PipCorner;
        public int PipSize;
        public int PipPreferOutside;
        public int PipBorderWidthBias;
        public int HorizontalSplitBias;
        public int HorizontalSmallPosBias;
        public int GraphicsFilter;
        public int FilterStrength;
        public int BottomFilter;
        public int BottomFilterStrength;
        public int FastForwardSpeed;
        public int PauseUnfocused;
        public int ShowPerfOverlay;
        public int OverlayFlags;
        public int RenderScale3D;
        public int Fps120Experimental;
        public int UiStyle;
        public fixed int KeyBindings[ControlCount];
        public fixed int PadBindings[ControlCount];
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Mm2rDebugTelemetry
    {
        public float Fps;
        public float CpuSpeedPct;
        public float FrameMs;
        public float MaxFrameMs;
        public uint Arm9Pc;
        public uint Arm7Pc;
        public uint DispA;
        public uint DispB;
        public ushort BrightA;
        public ushort BrightB;
        public ushort BldCntA;
        public ushort BldCntB;
        public uint Disp3dCnt;
        public int PolygonCount;
        public int VramNz;
        public int PalNz;
        public int OamNz;
        public ulong FrameCount;
        public int Paused;
        public int GameRunning;
        public int RomReady;
        public int FastForwarding;
        public fixed byte RomLabel[260];
        public int WinWidth;
        public int WinHeight;
        public int RenderWidth3D;
        public int RenderHeight3D;
        public int Scale3D;
        public float SubmitMs;
        public int MemMb;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Mm2rSaveSlotInfo
    {
        public int Exists;
        public int Reserved;
        public long SavedAtUnix;
        public fixed byte ScreenshotPath[320];
    }

    [DllImport("mm2r_ui", CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool mm2r_ui_init(
        nint sdlWindow,
        Mm2rUiSettings* initialSettings,
        delegate* unmanaged[Cdecl]<int, int, byte*, void> onAction);

    [DllImport("mm2r_ui", CallingConvention = CallingConvention.Cdecl)]
    public static extern void mm2r_ui_shutdown();

    [DllImport("mm2r_ui", CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool mm2r_ui_handle_event(void* sdlEvent);

    [DllImport("mm2r_ui", CallingConvention = CallingConvention.Cdecl)]
    public static extern void mm2r_ui_update(Mm2rDebugTelemetry* telemetry);

    [DllImport("mm2r_ui", CallingConvention = CallingConvention.Cdecl)]
    public static extern void mm2r_ui_set_save_slots(
        Mm2rSaveSlotInfo* slots, int count, int revision, int currentSlot);

    [DllImport("mm2r_ui", CallingConvention = CallingConvention.Cdecl)]
    public static extern void mm2r_ui_get_settings(Mm2rUiSettings* outSettings);

    [DllImport("mm2r_ui", CallingConvention = CallingConvention.Cdecl)]
    public static extern void mm2r_ui_set_settings(Mm2rUiSettings* settings);

    [DllImport("mm2r_ui", CallingConvention = CallingConvention.Cdecl)]
    public static extern void mm2r_ui_show_toast(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string type,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string title,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string message,
        int durationMs);

    [DllImport("mm2r_ui", CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool mm2r_ui_is_menu_open();

    [DllImport("mm2r_ui", CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool mm2r_ui_is_system_menu_open();

    [DllImport("mm2r_ui", CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool mm2r_ui_is_game_paused();

    [DllImport("mm2r_ui", CallingConvention = CallingConvention.Cdecl)]
    public static extern void mm2r_ui_open_prelaunch();

    [DllImport("mm2r_ui", CallingConvention = CallingConvention.Cdecl)]
    public static extern void mm2r_ui_hide_prelaunch();

    [DllImport("mm2r_ui", CallingConvention = CallingConvention.Cdecl)]
    public static extern void mm2r_ui_open_menu_bar();

    [DllImport("mm2r_ui", CallingConvention = CallingConvention.Cdecl)]
    public static extern void mm2r_ui_open_settings();

    [DllImport("mm2r_ui", CallingConvention = CallingConvention.Cdecl)]
    public static extern int mm2r_ui_get_active_prompt_device();

    [DllImport("mm2r_ui", CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool mm2r_ui_vk_init(
        nint vkInstance, nint vkPhysicalDevice, nint vkDevice, nint vkQueue, uint queueFamily);

    [DllImport("mm2r_ui", CallingConvention = CallingConvention.Cdecl)]
    public static extern void mm2r_ui_vk_draw(
        nint vkCommandBuffer, nint vkImage, nint vkImageView, uint vkFormat, uint width, uint height, uint currentLayout);

    [DllImport("mm2r_ui", CallingConvention = CallingConvention.Cdecl)]
    public static extern void mm2r_ui_vk_deinit();

    public sealed class VulkanRenderHooks : IRenderHooks
    {
        public bool Supports(Vk api, PhysicalDevice physicalDevice) => true;

        public void Configure(DeviceConfiguration configuration)
        {
            configuration.TargetUsage |= ImageUsageFlags.ColorAttachmentBit;
        }

        public void Init(RenderDevice device)
        {
            nint instance = device.Api.CurrentInstance?.Handle ?? 0;
            if (!mm2r_ui_vk_init(instance, device.PhysicalDevice.Handle, device.Device.Handle, device.Queue.Handle, device.QueueFamily))
            {
                Console.Error.WriteLine("UI: mm2r_ui_vk_init failed.");
            }
            else
            {
                Console.Error.WriteLine("UI: mm2r_ui_vk_init OK.");
            }
        }

        public void Draw(CommandBuffer commandBuffer, RenderTarget target)
        {
            mm2r_ui_vk_draw(
                commandBuffer.Handle,
                (nint)target.Image.Handle,
                (nint)target.View.Handle,
                (uint)target.Format,
                target.Size.Width,
                target.Size.Height,
                (uint)target.Layout);
        }

        public void Deinit()
        {
            mm2r_ui_vk_deinit();
        }
    }
}
