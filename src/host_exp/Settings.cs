using System.Globalization;
using NDSRenderer;
using NTRModern;

namespace MetalMax2R;

internal enum AppLanguage
{
    ZhCn = 0,
    ZhTw = 1,
    En = 2,
    Ja = 3,
}

internal enum ScreenLayoutMode
{
    Stacked = 0,
    TopOnly = 1,
    BottomOnly = 2,
    Auto3D = 3,
    Horizontal = 4,
    CornerOverlay = 5,
}

internal enum ControlSlot
{
    Up = 0,
    Down = 1,
    Left = 2,
    Right = 3,
    A = 4,
    B = 5,
    X = 6,
    Y = 7,
    L = 8,
    R = 9,
    Select = 10,
    Start = 11,
    OpenMenu = 12,
    Fullscreen = 13,
    FastForward = 14,
    SlotSave = 15,
    SlotLoad = 16,
    SlotPrev = 17,
    SlotNext = 18,
}

internal sealed class HostSettings
{
    public const string FileName = "settings.ini";

    public AppLanguage Language { get; set; } = AppLanguage.ZhCn;
    public ScreenLayoutMode ScreenLayout { get; set; } = ScreenLayoutMode.Horizontal;
    public bool SwapScreens { get; set; } = false;
    public int WindowScale { get; set; } = 2;
    public bool Fullscreen { get; set; } = false;
    public int MarginWidth { get; set; } = 0;
    public int Volume { get; set; } = 100;
    public bool Muted { get; set; } = false;
    public bool SkipLauncher { get; set; } = false;
    public float UiScale { get; set; } = 0.0f;
    public PipCorner PipCorner { get; set; } = PipCorner.TopLeft;
    /// <summary>0=25%, 1=33%, 2=42%, 3=52%, 4=62%, 5=72%, 6=12%, 7=16%, 8=20%。</summary>
    public int PipSize { get; set; } = 1;
    public bool PipPreferOutside { get; set; } = false;

    /// <summary>画中画黑边偏置，原生编码 1..65：1 对应向内 -32px，33 对应 0，65 对应向外 +32px。</summary>
    public int PipBorderWidthBias { get; set; } = 33;
    /// <summary>横屏上下屏比例偏置，原生编码 1..301：151 表示两屏等大。</summary>
    public int HorizontalSplitBias { get; set; } = 151;
    /// <summary>横屏较小平面的垂直位置，原生编码 1..3：1=居上，2=居中，3=居下。</summary>
    public int HorizontalSmallPosBias { get; set; } = 2;

    public GraphicsFilter GraphicsFilter { get; set; } = GraphicsFilter.Auto;
    public int FilterStrength { get; set; } = 100;
    public GraphicsFilter BottomFilter { get; set; } = GraphicsFilter.Auto;
    public int BottomFilterStrength { get; set; } = 100;
    /// <summary>0=2x，1=4x，2=不限速。</summary>
    public int FastForwardSpeed { get; set; } = 0;
    public bool PauseUnfocused { get; set; } = false;
    public bool ShowPerfOverlay { get; set; } = false;
    public int OverlayFlags { get; set; } = 0x07;
    /// <summary>3D 内部渲染分辨率倍率：1、2、3 或 4。</summary>
    public int RenderScale3D { get; set; } = 4;
    public bool Fps120Experimental { get; set; } = false;
    /// <summary>界面风格：1=新版，2=经典版。</summary>
    public int UiStyle { get; set; } = 1;
    /// <summary>叠加视口下屏聚焦布局录制文本；空字符串表示尚未录制。</summary>
    public string OverlayLayouts { get; set; } = "";

    public int[] KeyBindings { get; } = CreateDefaultScancodes();
    public int[] PadBindings { get; } = new int[UiBridge.ControlCount];

    public static int[] CreateDefaultScancodes() =>
    [
        Sdl3Native.SDL_SCANCODE_W,
        Sdl3Native.SDL_SCANCODE_S,
        Sdl3Native.SDL_SCANCODE_A,
        Sdl3Native.SDL_SCANCODE_D,
        Sdl3Native.SDL_SCANCODE_K,
        Sdl3Native.SDL_SCANCODE_J,
        Sdl3Native.SDL_SCANCODE_U,
        Sdl3Native.SDL_SCANCODE_I,
        Sdl3Native.SDL_SCANCODE_Q,
        Sdl3Native.SDL_SCANCODE_E,
        Sdl3Native.SDL_SCANCODE_1,
        Sdl3Native.SDL_SCANCODE_2,
        Sdl3Native.SDL_SCANCODE_F1,
        Sdl3Native.SDL_SCANCODE_F11,
        Sdl3Native.SDL_SCANCODE_TAB,
        Sdl3Native.SDL_SCANCODE_F5,
        Sdl3Native.SDL_SCANCODE_F8,
        Sdl3Native.SDL_SCANCODE_F6,
        Sdl3Native.SDL_SCANCODE_F7,
    ];

    public static Buttons ButtonForSlot(ControlSlot slot) => slot switch
    {
        ControlSlot.Up => Buttons.Up,
        ControlSlot.Down => Buttons.Down,
        ControlSlot.Left => Buttons.Left,
        ControlSlot.Right => Buttons.Right,
        ControlSlot.A => Buttons.A,
        ControlSlot.B => Buttons.B,
        ControlSlot.X => Buttons.X,
        ControlSlot.Y => Buttons.Y,
        ControlSlot.L => Buttons.L,
        ControlSlot.R => Buttons.R,
        ControlSlot.Select => Buttons.Select,
        ControlSlot.Start => Buttons.Start,
        _ => Buttons.None,
    };

    public static Buttons ButtonForSlot(int slot) => ButtonForSlot((ControlSlot)slot);

    public unsafe UiBridge.Mm2rUiSettings ToNative()
    {
        var n = new UiBridge.Mm2rUiSettings
        {
            Language = (int)Language,
            ScreenLayout = (int)ScreenLayout,
            SwapScreens = SwapScreens ? 1 : 0,
            WindowScale = Math.Clamp(WindowScale, 1, 6),
            Fullscreen = Fullscreen ? 1 : 0,
            MarginWidth = Math.Clamp(MarginWidth, 0, 64),
            Volume = Math.Clamp(Volume, 0, 100),
            Muted = Muted ? 1 : 0,
            SkipLauncher = SkipLauncher ? 1 : 0,
            UiScale = float.IsFinite(UiScale) ? UiScale : 0f,
            PipCorner = Math.Clamp((int)PipCorner, 0, 3),
            PipSize = Math.Clamp(PipSize, 0, 8),
            PipPreferOutside = PipPreferOutside ? 1 : 0,
            PipBorderWidthBias = Math.Clamp(PipBorderWidthBias, 1, 65),
            HorizontalSplitBias = Math.Clamp(HorizontalSplitBias, 1, 301),
            HorizontalSmallPosBias = Math.Clamp(HorizontalSmallPosBias, 1, 3),
            GraphicsFilter = Math.Clamp((int)GraphicsFilter, 0, 12),
            FilterStrength = Math.Clamp(FilterStrength, 0, 100),
            BottomFilter = Math.Clamp((int)BottomFilter, 0, 12),
            BottomFilterStrength = Math.Clamp(BottomFilterStrength, 0, 100),
            FastForwardSpeed = Math.Clamp(FastForwardSpeed, 0, 2),
            PauseUnfocused = PauseUnfocused ? 1 : 0,
            ShowPerfOverlay = ShowPerfOverlay ? 1 : 0,
            OverlayFlags = OverlayFlags & 0x07,
            RenderScale3D = TryNormalizeRenderScale3D(RenderScale3D, out int scale) ? scale : 4,
            Fps120Experimental = Fps120Experimental ? 1 : 0,
            UiStyle = UiStyle == 2 ? 2 : 1,
        };
        for (int i = 0; i < UiBridge.ControlCount; i++)
        {
            n.KeyBindings[i] = KeyBindings[i];
            n.PadBindings[i] = PadBindings[i];
        }
        return n;
    }

    public unsafe void FromNative(in UiBridge.Mm2rUiSettings n)
    {
        Language = (AppLanguage)Math.Clamp(n.Language, 0, 3);
        ScreenLayout = (ScreenLayoutMode)Math.Clamp(n.ScreenLayout, 0, 5);
        SwapScreens = n.SwapScreens != 0;
        WindowScale = Math.Clamp(n.WindowScale, 1, 6);
        Fullscreen = n.Fullscreen != 0;
        MarginWidth = Math.Clamp(n.MarginWidth, 0, 64);
        Volume = Math.Clamp(n.Volume, 0, 100);
        Muted = n.Muted != 0;
        SkipLauncher = n.SkipLauncher != 0;
        if (float.IsFinite(n.UiScale))
        {
            UiScale = n.UiScale;
        }
        PipCorner = (PipCorner)Math.Clamp(n.PipCorner, 0, 3);
        PipSize = Math.Clamp(n.PipSize, 0, 8);
        PipPreferOutside = n.PipPreferOutside != 0;
        // 三类带偏置的字段允许 UI 不写（0），此时保留 INI 中已经加载的值。
        if (n.PipBorderWidthBias is >= 1 and <= 65)
        {
            PipBorderWidthBias = n.PipBorderWidthBias;
        }
        if (n.HorizontalSplitBias is >= 1 and <= 301)
        {
            HorizontalSplitBias = n.HorizontalSplitBias;
        }
        if (n.HorizontalSmallPosBias is >= 1 and <= 3)
        {
            HorizontalSmallPosBias = n.HorizontalSmallPosBias;
        }
        GraphicsFilter = (GraphicsFilter)Math.Clamp(n.GraphicsFilter, 0, 12);
        FilterStrength = Math.Clamp(n.FilterStrength, 0, 100);
        BottomFilter = (GraphicsFilter)Math.Clamp(n.BottomFilter, 0, 12);
        BottomFilterStrength = Math.Clamp(n.BottomFilterStrength, 0, 100);
        FastForwardSpeed = Math.Clamp(n.FastForwardSpeed, 0, 2);
        PauseUnfocused = n.PauseUnfocused != 0;
        ShowPerfOverlay = n.ShowPerfOverlay != 0;
        OverlayFlags = n.OverlayFlags & 0x07;
        RenderScale3D = TryNormalizeRenderScale3D(n.RenderScale3D, out int scale) ? scale : 4;
        Fps120Experimental = n.Fps120Experimental != 0;
        if (n.UiStyle is 1 or 2)
        {
            UiStyle = n.UiStyle;
        }
        for (int i = 0; i < UiBridge.ControlCount; i++)
        {
            KeyBindings[i] = n.KeyBindings[i];
            PadBindings[i] = n.PadBindings[i];
        }
    }

    public static bool IsValidRenderScale3D(int scale) => scale is 1 or 2 or 3 or 4;

    public static bool TryNormalizeRenderScale3D(int raw, out int scale)
    {
        switch (raw)
        {
            case 1: scale = 1; return true;
            case 2: scale = 2; return true;
            case 3: scale = 3; return true;
            default:
                if (raw >= 4)
                {
                    scale = 4;
                    return true;
                }
                scale = 4;
                return false;
        }
    }

    public int GetPipPercent() => PipSize switch
    {
        6 => 12,
        7 => 16,
        8 => 20,
        0 => 25,
        2 => 42,
        3 => 52,
        4 => 62,
        5 => 72,
        _ => 33,
    };

    public float GetFastForwardMultiplier() => FastForwardSpeed switch
    {
        1 => 4.0f,
        2 => 0.0f,
        _ => 2.0f,
    };

    public static string FilterName(int filter) => filter switch
    {
        1 => "pixel",
        2 => "smooth",
        3 => "sharp",
        4 => "scanline",
        5 => "lcd",
        6 => "nds",
        7 => "brightness",
        8 => "saturation",
        9 => "ntsc",
        10 => "ultrasharp",
        11 => "dmg",
        12 => "hd",
        _ => "auto",
    };

    public static string FilterName(GraphicsFilter filter) => FilterName((int)filter);

    private static string SettingsFile(string dataDir) =>
        Path.Combine(string.IsNullOrWhiteSpace(dataDir) ? "." : dataDir, FileName);

    public static HostSettings Load(string dataDir)
    {
        var s = new HostSettings();
        string path = SettingsFile(dataDir);
        if (!File.Exists(path))
        {
            return s;
        }
        var inv = CultureInfo.InvariantCulture;
        foreach (string rawLine in File.ReadLines(path))
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line[0] == '#' || line[0] == ';')
            {
                continue;
            }
            int eq = line.IndexOf('=');
            if (eq <= 0)
            {
                continue;
            }
            string key = line[..eq].Trim();
            string val = line[(eq + 1)..].Trim();
            switch (key)
            {
                case "ui.language":
                    s.Language = val switch
                    {
                        "zh-CN" => AppLanguage.ZhCn,
                        "zh-TW" => AppLanguage.ZhTw,
                        "en" => AppLanguage.En,
                        "ja" => AppLanguage.Ja,
                        _ => s.Language,
                    };
                    break;
                case "ui.skip_launcher":
                    if (TryParseBool(val, out bool skip)) s.SkipLauncher = skip;
                    break;
                case "ui.scale":
                    if (float.TryParse(val, NumberStyles.Float, inv, out float uiScale) && float.IsFinite(uiScale))
                        s.UiScale = uiScale;
                    break;
                case "ui.style":
                    if (val.Equals("classic", StringComparison.OrdinalIgnoreCase) || val == "2")
                        s.UiStyle = 2;
                    else if (val.Equals("terminal", StringComparison.OrdinalIgnoreCase) || val == "1")
                        s.UiStyle = 1;
                    break;
                case "display.layout":
                    s.ScreenLayout = val switch
                    {
                        "stacked" => ScreenLayoutMode.Stacked,
                        "top" => ScreenLayoutMode.TopOnly,
                        "bottom" => ScreenLayoutMode.BottomOnly,
                        "auto" => ScreenLayoutMode.Auto3D,
                        "horizontal" => ScreenLayoutMode.Horizontal,
                        "corner" => ScreenLayoutMode.CornerOverlay,
                        _ => s.ScreenLayout,
                    };
                    break;
                case "display.swap":
                    if (TryParseBool(val, out bool swap)) s.SwapScreens = swap;
                    break;
                case "display.scale":
                    if (int.TryParse(val, NumberStyles.Integer, inv, out int scale))
                        s.WindowScale = Math.Clamp(scale, 1, 6);
                    break;
                case "display.fullscreen":
                    if (TryParseBool(val, out bool fullscreen)) s.Fullscreen = fullscreen;
                    break;
                case "display.margin_width":
                    if (int.TryParse(val, NumberStyles.Integer, inv, out int margin))
                        s.MarginWidth = Math.Clamp(margin, 0, 64);
                    break;
                case "display.pip_corner":
                    s.PipCorner = val switch
                    {
                        "topleft" => PipCorner.TopLeft,
                        "topright" => PipCorner.TopRight,
                        "bottomleft" => PipCorner.BottomLeft,
                        "bottomright" => PipCorner.BottomRight,
                        _ => s.PipCorner,
                    };
                    break;
                case "display.pip_size":
                    s.PipSize = val switch
                    {
                        "tiny" => 6,
                        "xsmall" => 7,
                        "mini" => 8,
                        "small" => 0,
                        "medium" => 1,
                        "large" => 2,
                        "xlarge" => 3,
                        "2xlarge" => 4,
                        "max" => 5,
                        _ => s.PipSize,
                    };
                    break;
                case "display.pip_prefer_outside":
                    if (TryParseBool(val, out bool outside)) s.PipPreferOutside = outside;
                    break;
                case "display.pip_border_width_bias":
                case "display.pip_border_width":
                    if (int.TryParse(val, NumberStyles.Integer, inv, out int pipBias) && pipBias is >= 1 and <= 65)
                        s.PipBorderWidthBias = pipBias;
                    break;
                case "display.horizontal_split_bias":
                case "display.horizontal_split":
                    if (int.TryParse(val, NumberStyles.Integer, inv, out int split) && split is >= 1 and <= 301)
                        s.HorizontalSplitBias = split;
                    break;
                case "display.horizontal_small_pos_bias":
                case "display.horizontal_small_pos":
                    if (int.TryParse(val, NumberStyles.Integer, inv, out int smallPos) && smallPos is >= 1 and <= 3)
                        s.HorizontalSmallPosBias = smallPos;
                    break;
                case "display.filter":
                    if (TryParseFilter(val, out GraphicsFilter filter)) s.GraphicsFilter = filter;
                    break;
                case "display.filter_strength":
                    if (int.TryParse(val, NumberStyles.Integer, inv, out int strength))
                        s.FilterStrength = Math.Clamp(strength, 0, 100);
                    break;
                case "display.bottom_filter":
                    if (TryParseFilter(val, out GraphicsFilter bottomFilter)) s.BottomFilter = bottomFilter;
                    break;
                case "display.bottom_filter_strength":
                    if (int.TryParse(val, NumberStyles.Integer, inv, out int bottomStrength))
                        s.BottomFilterStrength = Math.Clamp(bottomStrength, 0, 100);
                    break;
                case "display.overlay_layouts":
                    s.OverlayLayouts = val;
                    break;
                case "display.perf_overlay":
                    if (TryParseBool(val, out bool perf)) s.ShowPerfOverlay = perf;
                    break;
                case "video.render_scale_3d":
                    if (int.TryParse(val, NumberStyles.Integer, inv, out int renderScale)
                        && TryNormalizeRenderScale3D(renderScale, out int normalizedScale))
                        s.RenderScale3D = normalizedScale;
                    break;
                case "video.fps_120_experimental":
                    if (TryParseBool(val, out bool fps120)) s.Fps120Experimental = fps120;
                    break;
                case "video.overlay_flags":
                    if (int.TryParse(val, NumberStyles.Integer, inv, out int overlayFlags))
                        s.OverlayFlags = overlayFlags & 0x07;
                    break;
                case "emulation.ff_speed":
                    s.FastForwardSpeed = val switch
                    {
                        "2x" => 0,
                        "4x" => 1,
                        "max" => 2,
                        _ => int.TryParse(val, NumberStyles.Integer, inv, out int ff) && ff is >= 0 and <= 2
                            ? ff : s.FastForwardSpeed,
                    };
                    break;
                case "emulation.pause_unfocused":
                    if (TryParseBool(val, out bool pause)) s.PauseUnfocused = pause;
                    break;
                case "audio.volume":
                    if (int.TryParse(val, NumberStyles.Integer, inv, out int volume))
                        s.Volume = Math.Clamp(volume, 0, 100);
                    break;
                case "audio.muted":
                    if (TryParseBool(val, out bool muted)) s.Muted = muted;
                    break;
                default:
                    if (key.StartsWith("controls.scancode.", StringComparison.Ordinal)
                        && Enum.TryParse(key["controls.scancode.".Length..], true, out ControlSlot scSlot)
                        && (int)scSlot < UiBridge.ControlCount
                        && int.TryParse(val, NumberStyles.Integer, inv, out int sc)
                        && sc is >= 0 and < 512)
                    {
                        s.KeyBindings[(int)scSlot] = sc;
                    }
                    else if (key.StartsWith("controls.pad.", StringComparison.Ordinal)
                        && Enum.TryParse(key["controls.pad.".Length..], true, out ControlSlot pSlot)
                        && (int)pSlot < UiBridge.ControlCount
                        && int.TryParse(val, NumberStyles.Integer, inv, out int pb))
                    {
                        s.PadBindings[(int)pSlot] = pb;
                    }
                    break;
            }
        }
        return s;
    }

    public void Save(string dataDir)
    {
        string dir = string.IsNullOrWhiteSpace(dataDir) ? "." : dataDir;
        string path = SettingsFile(dir);
        Directory.CreateDirectory(dir);
        var inv = CultureInfo.InvariantCulture;
        var lines = new List<string>
        {
            "# Metal Max 2R Static Recompilation Settings",
            $"ui.language = {Language switch { AppLanguage.ZhCn => "zh-CN", AppLanguage.ZhTw => "zh-TW", AppLanguage.En => "en", AppLanguage.Ja => "ja", _ => "zh-CN" }}",
            $"ui.skip_launcher = {Bool(SkipLauncher)}",
            $"ui.scale = {(float.IsFinite(UiScale) ? UiScale : 0f).ToString(inv)}",
            $"ui.style = {(UiStyle == 2 ? "classic" : "terminal")}",
            $"display.layout = {ScreenLayout switch { ScreenLayoutMode.Stacked => "stacked", ScreenLayoutMode.TopOnly => "top", ScreenLayoutMode.BottomOnly => "bottom", ScreenLayoutMode.Auto3D => "auto", ScreenLayoutMode.Horizontal => "horizontal", ScreenLayoutMode.CornerOverlay => "corner", _ => "horizontal" }}",
            $"display.swap = {Bool(SwapScreens)}",
            $"display.scale = {Math.Clamp(WindowScale, 1, 6)}",
            $"display.fullscreen = {Bool(Fullscreen)}",
            $"display.margin_width = {Math.Clamp(MarginWidth, 0, 64)}",
            $"display.pip_corner = {((int)PipCorner) switch { 1 => "topright", 2 => "bottomleft", 3 => "bottomright", _ => "topleft" }}",
            $"display.pip_size = {PipSize switch { 6 => "tiny", 7 => "xsmall", 8 => "mini", 0 => "small", 2 => "large", 3 => "xlarge", 4 => "2xlarge", 5 => "max", _ => "medium" }}",
            $"display.pip_prefer_outside = {Bool(PipPreferOutside)}",
            $"display.pip_border_width_bias = {Math.Clamp(PipBorderWidthBias, 1, 65)}",
            $"display.horizontal_split_bias = {Math.Clamp(HorizontalSplitBias, 1, 301)}",
            $"display.horizontal_small_pos_bias = {Math.Clamp(HorizontalSmallPosBias, 1, 3)}",
            $"display.filter = {FilterName((int)GraphicsFilter)}",
            $"display.filter_strength = {Math.Clamp(FilterStrength, 0, 100)}",
            $"display.bottom_filter = {FilterName((int)BottomFilter)}",
            $"display.bottom_filter_strength = {Math.Clamp(BottomFilterStrength, 0, 100)}",
            $"display.overlay_layouts = {OverlayLayouts}",
            $"display.perf_overlay = {Bool(ShowPerfOverlay)}",
            $"video.render_scale_3d = {(TryNormalizeRenderScale3D(RenderScale3D, out int renderScale) ? renderScale : 4)}",
            $"video.fps_120_experimental = {Bool(Fps120Experimental)}",
            $"video.overlay_flags = {OverlayFlags & 0x07}",
            $"emulation.ff_speed = {FastForwardSpeed switch { 1 => "4x", 2 => "max", _ => "2x" }}",
            $"emulation.pause_unfocused = {Bool(PauseUnfocused)}",
            $"audio.volume = {Math.Clamp(Volume, 0, 100)}",
            $"audio.muted = {Bool(Muted)}",
        };
        for (int i = 0; i < UiBridge.ControlCount; i++)
        {
            string slotName = ((ControlSlot)i).ToString().ToLowerInvariant();
            lines.Add($"controls.scancode.{slotName} = {KeyBindings[i]}");
            lines.Add($"controls.pad.{slotName} = {PadBindings[i]}");
        }
        File.WriteAllLines(path, lines);
    }

    private static string Bool(bool value) => value ? "true" : "false";

    private static bool TryParseBool(string text, out bool value)
    {
        if (bool.TryParse(text, out value))
        {
            return true;
        }
        if (text == "1") { value = true; return true; }
        if (text == "0") { value = false; return true; }
        return false;
    }

    private static bool TryParseFilter(string text, out GraphicsFilter filter)
    {
        switch (text.Trim().ToLowerInvariant())
        {
            case "auto": filter = GraphicsFilter.Auto; return true;
            case "pixel": filter = GraphicsFilter.Pixel; return true;
            case "smooth": filter = GraphicsFilter.Smooth; return true;
            case "sharp": filter = GraphicsFilter.Sharp; return true;
            case "scanline": filter = GraphicsFilter.Scanline; return true;
            case "lcd": filter = GraphicsFilter.Lcd; return true;
            case "nds": filter = GraphicsFilter.NdsColor; return true;
            case "brightness": filter = GraphicsFilter.Brightness; return true;
            case "saturation": filter = GraphicsFilter.Saturation; return true;
            case "ntsc": filter = GraphicsFilter.Ntsc; return true;
            case "ultrasharp": filter = GraphicsFilter.UltraSharp; return true;
            case "dmg": filter = GraphicsFilter.Dmg; return true;
            case "hd": filter = GraphicsFilter.HdEnhance; return true;
            default:
                filter = GraphicsFilter.Auto;
                return false;
        }
    }
}
