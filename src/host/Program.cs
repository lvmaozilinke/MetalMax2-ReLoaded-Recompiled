using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Collections.Concurrent;
using LibRecomp;
using NDSRenderer;
using NTRModern;

namespace MetalMax2R;

internal static unsafe class Program
{
    private const string GameId = "mm2r";
    private const string InternalName = "METALMAX2R";
    private const string RomSha1 = "1b322d7e4e3ebbefa57d5994944697b81b43c538";
    private const string WindowTitle = "Metal Max 2: Reloaded (Static Recomp)";
    private const string DefaultRomPath = @"C:\Games\MM2R\重装机兵2R意译版（臭鼬蓝蛙）.nds";
    private const int SdlMouseButtonOffset = 24;
    private const int SdlMouseXOffset = 28;
    private const int SdlMouseYOffset = 32;

    private static string s_dataDir = "";
    private static HostSettings s_settings = new();
    private static OverlayLayoutStore s_overlayStore = new();
    private static int s_activeOverlayPreset = -1;
    private static bool s_overlayEditorActive;
    private static OverlayLayout s_overlayEditorLayout = new(0.68f, 0.65f, 0.30f, 0.30f);
    private static bool s_overlayDragging;
    private static bool s_overlayResizing;
    private static float s_overlayDragStartX, s_overlayDragStartY;
    private static OverlayLayout s_overlayDragStartLayout;
    private static int s_overlayScreenW = 1024;
    private static int s_overlayScreenH = 576;

    private static FrameRenderer? _renderer;
    private static nint s_sdlWindow;
    private static nint s_audioStream;
    private static nint s_gamepad;
    private static bool s_uiReady;
    private static bool s_running = true;
    private static bool s_emulationStarted;
    private static bool s_paused;
    private static bool s_hasFocus = true;
    private static bool s_fastForwarding;
    private static bool s_romReady;
    private static bool s_hasNewFrame;
    private static bool s_restartRequested;
    private static readonly object s_frameLock = new();

    private static int s_winWidth = 1024;
    private static int s_winHeight = 576;
    private static bool s_isFullscreen;
    private static bool s_hasAppliedFirstScale;
    private static int s_currentSlot = 1;
    private static int s_saveSlotsRevision;
    private static readonly ConcurrentQueue<(Mm2rAction Action, int Arg, string Path)> s_actionQueue = new();
    private static readonly ManualResetEventSlim s_errorSignal = new(false);

    private static long s_frames;
    private static long s_presentedFrames;
    private static uint s_lastDispA, s_lastDispB, s_lastBrightA, s_lastBrightB;
    private static ushort s_lastBldCntA, s_lastBldCntB;
    private static uint s_lastDisp3dCnt;
    private static int s_lastPolygonCount;
    private static int s_lastVramNz, s_lastPalNz, s_lastOamNz;
    private static float s_lastFrameMs, s_maxFrameMs, s_lastSubmitMs;
    private static long s_lastFrameTimestamp;
    private static long s_nextFpsTickMs;
    private static long s_lastFpsFrames;
    private static float s_liveFps;
    private static bool s_mouseDown;
    private static bool s_headless;
    private static int s_stepRequests;
    private static bool s_saveSlotPending;
    private static int s_saveSlotTarget;
    private static long s_testSaveStateFrame;
    private static bool s_testSaveStateTriggered;
    private static long s_testLoadStateFrame;
    private static bool s_testLoadStateTriggered;
    private static bool s_prevFfKey;
    private static bool s_saveHeld, s_loadHeld, s_prevHeld, s_nextHeld, s_fsHeld;

    // Hotkey edge detection
    private static readonly bool[] s_prevKeyState = new bool[UiBridge.ControlCount];
    private static bool s_prevF2, s_prevF3, s_prevF4, s_prevF12;

    // Unattended test harness (env-only, no effect in normal play), modeled after the MM3 host.
    // MM2R_AUTOPRESS uses "startFrame:period:token,token,..." syntax; '+' holds for the whole period.
    private static Buttons[]? s_autopressSequence;
    private static bool[]? s_autopressHolds;
    private static long s_autopressStartFrame = 1060;
    private static int s_autopressPeriodFrames = 40;
    private static bool s_autopressScriptLoaded;
    private static Buttons s_autopressPressed;
    private static long s_stopFrame;
    private static string? s_presentDumpDir;
    private static long s_presentDumpStartFrame = -1;
    private static int s_presentDumpCount;
    private static int s_presentDumpSaved;
    private static bool s_presentDumpLoaded;

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static void OnUiAction(int action, int arg, byte* pathPtr)
    {
        string path = pathPtr != null ? (Marshal.PtrToStringUTF8((nint)pathPtr) ?? "") : "";
        s_actionQueue.Enqueue(((Mm2rAction)action, arg, path));
    }

    private static int Main(string[] args)
    {
        bool headless = false;
        int seconds = 0;
        int windowSeconds = 0;
        bool autostart = false;
        string? romPathArg = null;
        string? captureUiDir = null;
        string? captureLayoutsDir = null;

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--headless":
                    headless = true;
                    break;
                case "--seconds" when i + 1 < args.Length && int.TryParse(args[i + 1], out int s):
                    seconds = s;
                    headless = true;
                    i++;
                    break;
                case "--window-seconds" when i + 1 < args.Length && int.TryParse(args[i + 1], out int ws):
                    windowSeconds = ws;
                    i++;
                    break;
                case "--capture-ui" when i + 1 < args.Length:
                    captureUiDir = args[i + 1];
                    i++;
                    break;
                case "--capture-layouts" when i + 1 < args.Length:
                    captureLayoutsDir = args[i + 1];
                    autostart = true;
                    i++;
                    break;
                case "--autostart":
                case "--skip-launcher":
                    autostart = true;
                    break;
                case "--rom" when i + 1 < args.Length:
                    romPathArg = args[i + 1];
                    i++;
                    break;
            }
        }

        s_headless = headless;
        string baseDir = AppContext.BaseDirectory;
        s_dataDir = Path.Combine(baseDir, "data");
        Directory.CreateDirectory(s_dataDir);
        Directory.CreateDirectory(Path.Combine(s_dataDir, "saves"));
        Directory.CreateDirectory(Path.Combine(baseDir, "log"));

        if (headless || windowSeconds > 0 || !string.IsNullOrEmpty(captureUiDir) || !string.IsNullOrEmpty(captureLayoutsDir))
        {
            NativeDialog.IsEnabled = false;
        }

        GameLogger.Init(args);
        s_settings = HostSettings.Load(s_dataDir);
        if (!File.Exists(Path.Combine(s_dataDir, HostSettings.FileName)))
        {
            s_settings.Save(s_dataDir);
        }
        s_overlayStore = OverlayLayoutStore.Load(s_settings.OverlayLayouts);
        InitTestHarness();

        Game.RegisterConfigPath(s_dataDir);
        Game.Register(new GameEntry(GameId, InternalName, RomSha1, SaveType.EEPROM64K));
        LibRecomp.ARM9.Recomp.RegisterSections(RecompiledFuncs.ARM9.Funcs.Sections, RecompiledFuncs.ARM9.Funcs.OverlaySections);
        LibRecomp.ARM7.Recomp.RegisterSections(RecompiledFuncs.ARM7.Funcs.Sections, RecompiledFuncs.ARM7.Funcs.OverlaySections);
        LibRecomp.ARM9.Recomp.RegisterResumeTargets(RecompiledFuncs.ARM9.Funcs.ResumeTargets);
        LibRecomp.ARM7.Recomp.RegisterResumeTargets(RecompiledFuncs.ARM7.Funcs.ResumeTargets);
        LibRecomp.ARM9.Recomp.RegisterIndirectTargets(RecompiledFuncs.ARM9.Funcs.ExtraLabelTargets);
        LibRecomp.ARM7.Recomp.RegisterIndirectTargets(RecompiledFuncs.ARM7.Funcs.ExtraLabelTargets);
        InstallPatches();

        s_romReady = EnsureRom(romPathArg, baseDir);
        if (!s_romReady && headless)
        {
            Console.Error.WriteLine("ERROR: MM2R ROM not found.");
            GameLogger.Shutdown();
            return 1;
        }

        // Runtime ABI guard
        int settingsSize = Marshal.SizeOf<UiBridge.Mm2rUiSettings>();
        if (settingsSize != (27 + 2 * UiBridge.ControlCount) * 4)
        {
            Console.Error.WriteLine($"FATAL: Mm2rUiSettings size mismatch: {settingsSize}");
            GameLogger.Shutdown();
            return 1;
        }

        HookVideo();
        NTRModern.Video.VBlank += LibRecomp.Savestate.OnVBlank;

        int rc;
        if (headless)
        {
            rc = RunHeadless(seconds > 0 ? seconds : 20);
        }
        else
        {
            rc = RunWindowed(windowSeconds, autostart || s_settings.SkipLauncher, captureUiDir, captureLayoutsDir);
        }

        Cleanup();
        GameLogger.Shutdown();

        if (s_restartRequested)
        {
            string? exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
            {
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
            }
        }
        return rc;
    }

    private static bool EnsureRom(string? romPathArg, string baseDir)
    {
        if (Game.IsROMValid(GameId))
        {
            return true;
        }
        string[] candidates =
        [
            romPathArg ?? "",
            Path.Combine(s_dataDir, "mm2r.nds"),
            Path.Combine(baseDir, "mm2r.nds"),
            DefaultRomPath,
        ];
        string? found = candidates.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p));
        if (found is null)
        {
            return false;
        }
        var err = Game.SelectROM(found, GameId);
        if (err != ROMValidationError.Good)
        {
            Console.Error.WriteLine($"ERROR: SelectROM failed for {found}: {err}");
            return false;
        }
        Console.Error.WriteLine($"MM2R: validated & stored ROM from {found}");
        return true;
    }

    /// <summary>Parses the test-only MM2R_AUTOPRESS / MM2R_PRESENTDUMP / MM2R_STOP_FRAME environment variables.</summary>
    private static void InitTestHarness()
    {
        if (long.TryParse(Environment.GetEnvironmentVariable("MM2R_STOP_FRAME"), out long stopFrame) && stopFrame > 0)
        {
            s_stopFrame = stopFrame;
        }

        if (long.TryParse(Environment.GetEnvironmentVariable("MM2R_TEST_SAVE_STATE_FRAME"), out long testSaveFrame) && testSaveFrame > 0)
        {
            s_testSaveStateFrame = testSaveFrame;
        }
        if (long.TryParse(Environment.GetEnvironmentVariable("MM2R_TEST_LOAD_STATE_FRAME"), out long testLoadFrame) && testLoadFrame > 0)
        {
            s_testLoadStateFrame = testLoadFrame;
        }

        string? spec = Environment.GetEnvironmentVariable("MM2R_AUTOPRESS");
        if (!string.IsNullOrWhiteSpace(spec))
        {
            ParseAutoPressScript(spec);
        }

        string? dump = Environment.GetEnvironmentVariable("MM2R_PRESENTDUMP");
        if (!string.IsNullOrWhiteSpace(dump) && !s_presentDumpLoaded)
        {
            s_presentDumpLoaded = true;
            string[] pieces = dump.Split(',');
            if (pieces.Length >= 3 && long.TryParse(pieces[1], out long startFrame) &&
                int.TryParse(pieces[2], out int count))
            {
                s_presentDumpDir = pieces[0];
                s_presentDumpStartFrame = startFrame;
                s_presentDumpCount = Math.Clamp(count, 1, 4000);
                Directory.CreateDirectory(s_presentDumpDir);
                Console.Error.WriteLine(
                    $"[PRESENTDUMP] dir={s_presentDumpDir} startFrame={s_presentDumpStartFrame} count={s_presentDumpCount}");
            }
        }
    }

    private static void ParseAutoPressScript(string spec)
    {
        try
        {
            string[] sections = spec.Split(':');
            int tokenStart = 0;
            if (sections.Length >= 3)
            {
                if (long.TryParse(sections[0], out long startFrame) && startFrame >= 0)
                {
                    s_autopressStartFrame = startFrame;
                }

                if (int.TryParse(sections[1], out int period) && period > 0)
                {
                    s_autopressPeriodFrames = period;
                }

                tokenStart = 2;
            }

            var tokens = new List<Buttons>();
            var holds = new List<bool>();
            for (int i = tokenStart; i < sections.Length; i++)
            {
                string[] pieces = sections[i].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (string rawPiece in pieces)
                {
                    string piece = rawPiece.Trim();
                    bool hold = piece.StartsWith('+');
                    if (hold)
                    {
                        piece = piece[1..];
                    }

                    int repeat = 1;
                    int star = piece.IndexOf('*');
                    if (star > 0 && int.TryParse(piece[(star + 1)..], out int count) && count > 0)
                    {
                        repeat = Math.Min(count, 600);
                        piece = piece[..star];
                    }

                    Buttons button = Buttons.None;
                    bool badToken = false;
                    foreach (string part in piece.Split('&', StringSplitOptions.RemoveEmptyEntries))
                    {
                        Buttons single = part.Trim().ToLowerInvariant() switch
                        {
                            "a" => Buttons.A,
                            "b" => Buttons.B,
                            "start" => Buttons.Start,
                            "select" => Buttons.Select,
                            "up" => Buttons.Up,
                            "down" => Buttons.Down,
                            "left" => Buttons.Left,
                            "right" => Buttons.Right,
                            "l" => Buttons.L,
                            "r" => Buttons.R,
                            "x" => Buttons.X,
                            "y" => Buttons.Y,
                            "wait" or "none" or "" => Buttons.None,
                            _ => (Buttons)ushort.MaxValue,
                        };
                        if ((ushort)single == ushort.MaxValue)
                        {
                            badToken = true;
                            break;
                        }

                        button |= single;
                    }

                    if (badToken || piece.Length == 0)
                    {
                        Console.Error.WriteLine($"[AUTOPRESS] unknown token '{piece}', script ignored.");
                        return;
                    }

                    for (int r = 0; r < repeat; r++)
                    {
                        tokens.Add(button);
                        holds.Add(hold);
                    }
                }
            }

            if (tokens.Count == 0)
            {
                return;
            }

            s_autopressSequence = tokens.ToArray();
            s_autopressHolds = holds.ToArray();
            Console.Error.WriteLine(
                $"[AUTOPRESS] script start={s_autopressStartFrame} period={s_autopressPeriodFrames} tokens={s_autopressSequence.Length}");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[AUTOPRESS] script parse failed: {ex.Message}");
        }
    }

    private static void ApplyAutoPressScript(long frame)
    {
        if (s_autopressSequence is null)
        {
            return;
        }

        if (frame < s_autopressStartFrame)
        {
            s_autopressPressed = Buttons.None;
        }
        else
        {
            int slot = (int)(((frame - s_autopressStartFrame) / s_autopressPeriodFrames) % s_autopressSequence.Length);
            Buttons token = s_autopressSequence[slot];
            bool hold = s_autopressHolds?[slot] ?? false;
            long phase = (frame - s_autopressStartFrame) % s_autopressPeriodFrames;
            s_autopressPressed = hold || phase < 6 ? token : Buttons.None;
            if (phase == 0)
            {
                Console.Error.WriteLine($"AUTOPRESS frame={frame} token={token}{(hold ? "(hold)" : "")}");
            }
        }

        if (s_headless)
        {
            Keypad.Pressed = s_autopressPressed;
        }
    }

    private static void DumpPresentedFrame(long presentIndex)
    {
        if (s_presentDumpDir is null || s_presentDumpSaved >= s_presentDumpCount || _renderer is null)
        {
            return;
        }

        long frame = Interlocked.Read(ref s_frames);
        if (frame < s_presentDumpStartFrame)
        {
            return;
        }

        string path = Path.Combine(s_presentDumpDir, $"present_{s_presentDumpSaved:D4}.png");
        SaveFinalCapturePng(path);
        Console.Error.WriteLine($"[PRESENT] idx={s_presentDumpSaved} frame={frame} present={presentIndex}");
        s_presentDumpSaved++;
        if (s_presentDumpSaved >= s_presentDumpCount)
        {
            Console.Error.WriteLine($"[PRESENTDUMP] done {s_presentDumpSaved} frames");
        }
    }

    private static void HookVideo()
    {
        int engineBWordOffset = (VideoFrame.WordsPerLine - 4) / 2;
        var margins = new FrameMargins();
        uint prevDispA = 0xFFFFFFFFu, prevDispB = 0xFFFFFFFFu;
        uint prevBrightA = 0xFFFFFFFFu, prevBrightB = 0xFFFFFFFFu;

        Video.FrameFinished += frame =>
        {
            long nowTs = Stopwatch.GetTimestamp();
            if (s_lastFrameTimestamp != 0)
            {
                float ms = (float)((nowTs - s_lastFrameTimestamp) * 1000.0 / Stopwatch.Frequency);
                s_lastFrameMs = ms;
                if (ms > s_maxFrameMs) s_maxFrameMs = ms;
                if (ms > 40f && s_settings.ShowPerfOverlay)
                {
                    GameLogger.Warn("PERF", $"SPIKE {ms:F1}ms frame={Interlocked.Read(ref s_frames) + 1}");
                }
            }
            s_lastFrameTimestamp = nowTs;

            long n = Interlocked.Increment(ref s_frames);
            LibRecomp.Game.SetPcTraceFrame(n);
            if (s_autopressSequence is not null)
            {
                ApplyAutoPressScript(n);
            }
            s_lastDispA = frame.Lines[0];
            s_lastDispB = frame.Lines[engineBWordOffset];
            s_lastBrightA = frame.Lines[27] & 0xFFFFu;
            s_lastBrightB = frame.Lines[engineBWordOffset + 27] & 0xFFFFu;
            s_lastBldCntA = (ushort)(frame.Lines[20] & 0xFFFFu);
            s_lastBldCntB = (ushort)(frame.Lines[engineBWordOffset + 20] & 0xFFFFu);
            s_lastDisp3dCnt = frame.Lines[24];
            s_lastPolygonCount = 0;

            bool regChanged = s_lastDispA != prevDispA || s_lastDispB != prevDispB ||
                              ((s_lastBrightA == 0) != (prevBrightA == 0)) ||
                              ((s_lastBrightB == 0) != (prevBrightB == 0));

            if (n == 1 || (n % 30) == 0 || regChanged)
            {
                s_lastVramNz = CountNonZero(frame.VRAM);
                s_lastPalNz = CountNonZero(frame.Palettes);
                s_lastOamNz = CountNonZero(frame.OAM);
                prevDispA = s_lastDispA;
                prevDispB = s_lastDispB;
                prevBrightA = s_lastBrightA;
                prevBrightB = s_lastBrightB;
                Console.Error.WriteLine(
                    $"FRAME n={n} dispA=0x{s_lastDispA:X8} dispB=0x{s_lastDispB:X8} " +
                    $"brightA=0x{s_lastBrightA:X4} brightB=0x{s_lastBrightB:X4} " +
                    $"vramNZ={s_lastVramNz} palNZ={s_lastPalNz} oamNZ={s_lastOamNz}");
            }

            if (_renderer is not null && !s_headless)
            {
                var submitSw = Stopwatch.StartNew();
                margins.Width = Math.Clamp(s_settings.MarginWidth, 0, 64);
                var (sizing, viewOptions) = BuildPresentationOptions();
                lock (s_frameLock)
                {
                    _renderer.Submit(frame, sizing, margins, options: viewOptions);
                    s_hasNewFrame = true;
                }
                s_lastSubmitMs = (float)submitSw.Elapsed.TotalMilliseconds;
            }

            // Real pause & single-frame step (matching MM3)
            while ((s_paused || (s_settings.PauseUnfocused && !s_hasFocus) || IsUiPaused()) && s_running && !s_headless)
            {
                if (Interlocked.Exchange(ref s_stepRequests, 0) > 0)
                {
                    break;
                }
                Thread.Sleep(10);
            }
        };
    }

    private static (ScreenSizing Sizing, ViewOptions Options) BuildPresentationOptions()
    {
        bool swap = s_settings.SwapScreens;
        ScreenSizing sizing = s_settings.ScreenLayout switch
        {
            ScreenLayoutMode.TopOnly => swap ? ScreenSizing.BottomOnly : ScreenSizing.TopOnly,
            ScreenLayoutMode.BottomOnly => swap ? ScreenSizing.TopOnly : ScreenSizing.BottomOnly,
            ScreenLayoutMode.Auto3D => ScreenSizing.Auto,
            ScreenLayoutMode.Horizontal => swap ? ScreenSizing.HorizontalSwapped : ScreenSizing.Horizontal,
            ScreenLayoutMode.CornerOverlay => swap ? ScreenSizing.CornerOverlaySwapped : ScreenSizing.CornerOverlay,
            _ => ScreenSizing.Even,
        };

        OverlayLayout? activeOverlay = OverlayLayoutPolicy.GetActiveLayout(
            s_settings.PipPreferOutside && s_settings.ScreenLayout == ScreenLayoutMode.CornerOverlay,
            s_overlayEditorActive,
            s_overlayEditorLayout,
            s_activeOverlayPreset,
            s_overlayStore.Presets);

        int pipBorder = Math.Clamp(s_settings.PipBorderWidthBias - 33, ViewOptions.MinPipBorderWidth, ViewOptions.MaxPipBorderWidth);
        int hSplit = Math.Clamp(s_settings.HorizontalSplitBias - 151, -150, 150);
        int hSmallPos = Math.Clamp(s_settings.HorizontalSmallPosBias - 1, 0, 2);

        var options = new ViewOptions(
            PipCorner: s_settings.PipCorner,
            PipScalePercent: s_settings.GetPipPercent(),
            Filter: s_settings.GraphicsFilter,
            PipPreferOutside: s_settings.PipPreferOutside,
            InBattle: false,
            BattleHudSplit: false,
            HorizontalSplit: hSplit,
            HorizontalSmallPos: hSmallPos,
            FilterStrength: Math.Clamp(s_settings.FilterStrength, 0, 100),
            BottomFilter: s_settings.BottomFilter,
            BottomFilterStrength: Math.Clamp(s_settings.BottomFilterStrength, 0, 100),
            OverlayLayout: activeOverlay,
            PipBorderWidth: pipBorder);

        return (sizing, options);
    }

    private static bool StartEmulation()
    {
        if (s_emulationStarted)
        {
            return true;
        }
        if (!s_romReady)
        {
            ShowToast("warning", "ROM 未就绪", "请先选择有效的重装机兵2重制版 .nds ROM。", 3000);
            return false;
        }

        var userSettings = new UserSettings("PLAYER", "", Language.Japanese, 0, 1, 1);
        Console.Error.WriteLine($"MM2R: starting emulation (headless={s_headless})");
        bool started = Game.Start(GameId, Model.DSLite, userSettings, msg =>
        {
            Console.Error.WriteLine("GAME ERROR: " + msg);
            GameLogger.Error("GAME", msg);
            s_errorSignal.Set();
        });
        if (!started)
        {
            Console.Error.WriteLine("ERROR: Game.Start returned false.");
            ShowToast("error", "启动失败", "Game.Start 返回 false。", 4000);
            return false;
        }
        s_emulationStarted = true;
        s_paused = false;
        return true;
    }

    private static int RunHeadless(int seconds)
    {
        Console.Error.WriteLine($"MM2R: starting (mode=headless, seconds={seconds})");
        if (!StartEmulation())
        {
            return 1;
        }

        var sw = Stopwatch.StartNew();
        long nextTickMs = 2000;
        long maxMs = seconds * 1000L;
        while (sw.ElapsedMilliseconds < maxMs && !s_errorSignal.IsSet)
        {
            Thread.Sleep(50);
            if (s_stopFrame > 0 && Interlocked.Read(ref s_frames) >= s_stopFrame)
            {
                break;
            }
            if (sw.ElapsedMilliseconds >= nextTickMs)
            {
                nextTickMs += 2000;
                Console.Error.WriteLine(
                    $"TICK t={sw.ElapsedMilliseconds / 1000.0:F1}s frames={Interlocked.Read(ref s_frames)} " +
                    $"dispA=0x{s_lastDispA:X8} dispB=0x{s_lastDispB:X8} " +
                    $"brightA=0x{s_lastBrightA:X4} brightB=0x{s_lastBrightB:X4} " +
                    $"vramNZ={s_lastVramNz} palNZ={s_lastPalNz} oamNZ={s_lastOamNz}");
            }
        }
        Console.Error.WriteLine(
            $"MM2R: exit frames={Interlocked.Read(ref s_frames)} presented={Interlocked.Read(ref s_presentedFrames)} " +
            $"uiReady={s_uiReady} error={s_errorSignal.IsSet} vramNZ={s_lastVramNz} palNZ={s_lastPalNz} oamNZ={s_lastOamNz}");
        return s_errorSignal.IsSet ? 1 : 0;
    }

    private static int RunWindowed(int windowSeconds, bool autostart, string? captureUiDir = null, string? captureLayoutsDir = null)
    {
        Sdl3Native.SDL_SetHint("SDL_IME_SHOW_UI", "0");
        if (!Sdl3Native.SDL_Init(Sdl3Native.SDL_INIT_VIDEO | Sdl3Native.SDL_INIT_AUDIO | Sdl3Native.SDL_INIT_GAMEPAD))
        {
            string err = Sdl3Native.GetErrorString();
            Console.Error.WriteLine($"ERROR: SDL_Init failed: {err}");
            NativeDialog.ShowError("Metal Max 2R", $"SDL_Init failed:\n{err}");
            return 1;
        }

        (s_winWidth, s_winHeight) = ComputeWindowSize(1.0f);

        ulong winFlags = Sdl3Native.SDL_WINDOW_VULKAN | Sdl3Native.SDL_WINDOW_RESIZABLE | Sdl3Native.SDL_WINDOW_HIGH_PIXEL_DENSITY;
        if (s_settings.Fullscreen) winFlags |= Sdl3Native.SDL_WINDOW_FULLSCREEN;

        s_sdlWindow = Sdl3Native.SDL_CreateWindow(WindowTitle, s_winWidth, s_winHeight, winFlags);
        if (s_sdlWindow == 0)
        {
            string err = Sdl3Native.GetErrorString();
            Console.Error.WriteLine($"ERROR: SDL_CreateWindow failed: {err}");
            NativeDialog.ShowError("Metal Max 2R", $"SDL_CreateWindow failed:\n{err}");
            return 1;
        }
        Sdl3Native.SDL_GetWindowSizeInPixels(s_sdlWindow, out s_winWidth, out s_winHeight);

        try
        {
            // Init Vulkan + RmlUi hook
            byte** extPtrs = Sdl3Native.SDL_Vulkan_GetInstanceExtensions(out uint extCount);
            string[] vkExts = new string[extCount];
            for (int i = 0; i < extCount; i++)
            {
                vkExts[i] = Marshal.PtrToStringUTF8((nint)extPtrs[i]) ?? "";
            }

            _renderer = new FrameRenderer(vkExts, vkInstance =>
            {
                if (!Sdl3Native.SDL_Vulkan_CreateSurface(s_sdlWindow, vkInstance, 0, out ulong surface))
                {
                    throw new InvalidOperationException($"SDL_Vulkan_CreateSurface failed: {Sdl3Native.GetErrorString()}");
                }
                return surface;
            }, new UiBridge.VulkanRenderHooks());

            int irScale = HostSettings.TryNormalizeRenderScale3D(s_settings.RenderScale3D, out int rs) ? rs : 4;
            _renderer.SetScale3D(irScale);
            GeometryDebug.RenderScale3D = _renderer.Scale3D;
            _renderer.SetHighRefreshMode(s_settings.Fps120Experimental);
            ApplyDisplayOptions();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"ERROR: Vulkan FrameRenderer init failed: {ex.Message}");
            NativeDialog.ShowError("Metal Max 2R", $"Vulkan initialization failed:\n{ex.Message}");
            return 1;
        }
        if (!string.IsNullOrEmpty(s_presentDumpDir))
        {
            _renderer.CaptureFinalFrame = true;
        }

        // Init native C++ RmlUi DLL
        try
        {
            var nativeCfg = s_settings.ToNative();
            s_uiReady = UiBridge.mm2r_ui_init(s_sdlWindow, &nativeCfg, &OnUiAction);
            Console.Error.WriteLine($"MM2R: uiReady={s_uiReady} ({s_winWidth}x{s_winHeight}, present={_renderer.ActivePresentMode}, scale3D={_renderer.Scale3D})");
            if (s_uiReady)
            {
                // Sync default bindings (especially Gamepad PadBindings!) back from mm2r_ui immediately
                var synced = s_settings.ToNative();
                UiBridge.mm2r_ui_get_settings(&synced);
                s_settings.FromNative(in synced);
                s_settings.Save(s_dataDir);
                ApplyWindowSettings(forceResize: false);
                PushSaveSlots();
                if (autostart && s_romReady)
                {
                    UiBridge.mm2r_ui_hide_prelaunch();
                    StartEmulation();
                }
                else
                {
                    UiBridge.mm2r_ui_open_prelaunch();
                }
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"WARN: mm2r_ui_init failed: {ex.Message}");
            s_uiReady = false;
            if (s_romReady) StartEmulation();
        }

        if ((!string.IsNullOrEmpty(captureUiDir) || !string.IsNullOrEmpty(captureLayoutsDir)) && _renderer is not null)
        {
            if (!string.IsNullOrEmpty(captureUiDir)) Directory.CreateDirectory(captureUiDir);
            if (!string.IsNullOrEmpty(captureLayoutsDir)) Directory.CreateDirectory(captureLayoutsDir);
            _renderer.CaptureFinalFrame = true;
        }

        // Init SDL3 audio
        InitAudio();
        Sound.SamplesReady += OnSamplesReady;

        var sw = Stopwatch.StartNew();
        s_nextFpsTickMs = 1000;
        long nextLogTickMs = 2000;
        long maxMs = windowSeconds > 0 ? windowSeconds * 1000L : long.MaxValue;
        byte* evBuf = stackalloc byte[256];
        int captureStage = 0;
        long captureStageFrame = 0;
        int layoutStage = 0;
        long layoutStageFrame = 0;

        while (s_running && !s_errorSignal.IsSet && sw.ElapsedMilliseconds < maxMs)
        {
            while (Sdl3Native.SDL_PollEvent(evBuf))
            {
                HandleSdlEvent(evBuf);
            }

            DrainUiActions();
            PollInput();

            if (!s_testLoadStateTriggered && s_testLoadStateFrame > 0 && s_emulationStarted &&
                Interlocked.Read(ref s_frames) >= s_testLoadStateFrame)
            {
                s_testLoadStateTriggered = true;
                PerformLoadState(1);
            }

            if (!s_testSaveStateTriggered && s_testSaveStateFrame > 0 && s_emulationStarted &&
                Interlocked.Read(ref s_frames) >= s_testSaveStateFrame)
            {
                s_testSaveStateTriggered = true;
                s_saveSlotTarget = 1;
                s_saveSlotPending = true;
            }

            if (s_saveSlotPending && s_emulationStarted)
            {
                s_saveSlotPending = false;
                PerformSaveState(s_saveSlotTarget);
            }

            if (s_uiReady)
            {
                var telemetry = BuildTelemetry();
                UiBridge.mm2r_ui_update(&telemetry);
            }

            bool hasUi = s_uiReady;
            bool shouldRender = hasUi;
            lock (s_frameLock)
            {
                if (s_hasNewFrame)
                {
                    s_hasNewFrame = false;
                    shouldRender = true;
                }
            }

            if (shouldRender && _renderer is not null && s_winWidth > 0 && s_winHeight > 0)
            {
                _renderer.Present(s_winWidth, s_winHeight);
                long pf = Interlocked.Increment(ref s_presentedFrames);
                DumpPresentedFrame(pf);
                if (s_stopFrame > 0 && Interlocked.Read(ref s_frames) >= s_stopFrame)
                {
                    s_running = false;
                }

                if (!string.IsNullOrEmpty(captureUiDir) && s_uiReady)
                {
                    if (captureStage == 0 && pf >= 25)
                    {
                        SaveFinalCapturePng(Path.Combine(captureUiDir, "01_prelaunch.png"));
                        UiBridge.mm2r_ui_hide_prelaunch();
                        UiBridge.mm2r_ui_open_menu_bar();
                        captureStage = 1;
                        captureStageFrame = pf;
                    }
                    else if (captureStage == 1 && pf >= captureStageFrame + 20)
                    {
                        SaveFinalCapturePng(Path.Combine(captureUiDir, "02_menubar.png"));
                        UiBridge.mm2r_ui_open_settings();
                        captureStage = 2;
                        captureStageFrame = pf;
                    }
                    else if (captureStage == 2 && pf >= captureStageFrame + 25)
                    {
                        SaveFinalCapturePng(Path.Combine(captureUiDir, "03_settings.png"));
                        s_running = false;
                    }
                }
                else if (!string.IsNullOrEmpty(captureLayoutsDir) && s_emulationStarted)
                {
                    if (layoutStage == 0 && Interlocked.Read(ref s_frames) >= 810)
                    {
                        s_settings.ScreenLayout = ScreenLayoutMode.Horizontal;
                        s_settings.MarginWidth = 0;
                        ApplyWindowSettings(forceResize: true);
                        PushSettingsToUi();
                        Console.Error.WriteLine($"LAYOUT STAGE 0: Horizontal margin=0 win={s_winWidth}x{s_winHeight}");
                        layoutStage = 1;
                        layoutStageFrame = pf;
                    }
                    else if (layoutStage == 1 && pf >= layoutStageFrame + 20)
                    {
                        SaveFinalCapturePng(Path.Combine(captureLayoutsDir, "01_horizontal.png"));
                        s_settings.ScreenLayout = ScreenLayoutMode.CornerOverlay;
                        s_settings.MarginWidth = 43;
                        ApplyWindowSettings(forceResize: true);
                        PushSettingsToUi();
                        Console.Error.WriteLine($"LAYOUT STAGE 1: CornerOverlay margin=43 win={s_winWidth}x{s_winHeight}");
                        layoutStage = 2;
                        layoutStageFrame = pf;
                    }
                    else if (layoutStage == 2 && pf >= layoutStageFrame + 20)
                    {
                        SaveFinalCapturePng(Path.Combine(captureLayoutsDir, "02_corner_16x9.png"));
                        s_settings.ScreenLayout = ScreenLayoutMode.Stacked;
                        s_settings.MarginWidth = 0;
                        ApplyWindowSettings(forceResize: true);
                        PushSettingsToUi();
                        Console.Error.WriteLine($"LAYOUT STAGE 2: Stacked margin=0 win={s_winWidth}x{s_winHeight}");
                        layoutStage = 3;
                        layoutStageFrame = pf;
                    }
                    else if (layoutStage == 3 && pf >= layoutStageFrame + 20)
                    {
                        SaveFinalCapturePng(Path.Combine(captureLayoutsDir, "03_stacked.png"));
                        s_running = false;
                    }
                }
            }
            else
            {
                Thread.Sleep(2);
            }

            long elapsed = sw.ElapsedMilliseconds;
            if (elapsed >= s_nextFpsTickMs)
            {
                long curF = Interlocked.Read(ref s_frames);
                s_liveFps = (curF - s_lastFpsFrames) * 1000f / Math.Max(1, elapsed - (s_nextFpsTickMs - 1000));
                s_lastFpsFrames = curF;
                s_nextFpsTickMs = elapsed + 1000;
            }
            if (elapsed >= nextLogTickMs)
            {
                nextLogTickMs += 2000;
                Console.Error.WriteLine(
                    $"TICK t={elapsed / 1000.0:F1}s frames={Interlocked.Read(ref s_frames)} " +
                    $"presented={Interlocked.Read(ref s_presentedFrames)} uiReady={s_uiReady} " +
                    $"emulation={s_emulationStarted} dispA=0x{s_lastDispA:X8} dispB=0x{s_lastDispB:X8} " +
                    $"brightA=0x{s_lastBrightA:X4} brightB=0x{s_lastBrightB:X4} " +
                    $"vramNZ={s_lastVramNz} palNZ={s_lastPalNz} oamNZ={s_lastOamNz}");
            }
        }

        Console.Error.WriteLine(
            $"MM2R: exit frames={Interlocked.Read(ref s_frames)} presented={Interlocked.Read(ref s_presentedFrames)} " +
            $"uiReady={s_uiReady} error={s_errorSignal.IsSet} vramNZ={s_lastVramNz} palNZ={s_lastPalNz} oamNZ={s_lastOamNz}");
        return s_errorSignal.IsSet ? 1 : 0;
    }

    private static void HandleSdlEvent(byte* ev)
    {
        uint type = *(uint*)ev;
        if (type == Sdl3Native.SDL_EVENT_QUIT)
        {
            s_running = false;
            return;
        }
        if (type == Sdl3Native.SDL_EVENT_WINDOW_PIXEL_SIZE_CHANGED)
        {
            Sdl3Native.SDL_GetWindowSizeInPixels(s_sdlWindow, out s_winWidth, out s_winHeight);
        }
        else if (type == Sdl3Native.SDL_EVENT_WINDOW_FOCUS_GAINED)
        {
            s_hasFocus = true;
            if (s_emulationStarted && s_settings.PauseUnfocused && !IsUiPaused())
            {
                s_paused = false;
            }
        }
        else if (type == Sdl3Native.SDL_EVENT_WINDOW_FOCUS_LOST)
        {
            s_hasFocus = false;
            if (s_emulationStarted && s_settings.PauseUnfocused)
            {
                s_paused = true;
            }
        }
        else if (type == Sdl3Native.SDL_EVENT_DROP_FILE)
        {
            // Ignore or forward later
        }

        // F12 overlay editor intercepts mouse events when active
        if (s_overlayEditorActive && (type == Sdl3Native.SDL_EVENT_MOUSE_BUTTON_DOWN ||
            type == Sdl3Native.SDL_EVENT_MOUSE_BUTTON_UP || type == Sdl3Native.SDL_EVENT_MOUSE_MOTION))
        {
            HandleOverlayEditorMouse(ev, type);
            return;
        }

        if (s_uiReady && UiBridge.mm2r_ui_handle_event(ev))
        {
            return;
        }

        if (_renderer is not null && s_emulationStarted && !IsUiPaused())
        {
            if (type == Sdl3Native.SDL_EVENT_MOUSE_BUTTON_DOWN)
            {
                if (ev[SdlMouseButtonOffset] == 1)
                {
                    s_mouseDown = true;
                    float mx = *(float*)(ev + SdlMouseXOffset);
                    float my = *(float*)(ev + SdlMouseYOffset);
                    UpdateTouch(mx, my);
                }
            }
            else if (type == Sdl3Native.SDL_EVENT_MOUSE_MOTION && s_mouseDown)
            {
                float mx = *(float*)(ev + SdlMouseXOffset);
                float my = *(float*)(ev + SdlMouseYOffset);
                UpdateTouch(mx, my);
            }
            else if (type == Sdl3Native.SDL_EVENT_MOUSE_BUTTON_UP)
            {
                if (ev[SdlMouseButtonOffset] == 1)
                {
                    s_mouseDown = false;
                    TouchScreen.Release();
                }
            }
        }
    }

    private static void HandleOverlayEditorMouse(byte* ev, uint type)
    {
        if (_renderer is null) return;
        float mx = *(float*)(ev + SdlMouseXOffset);
        float my = *(float*)(ev + SdlMouseYOffset);
        if (type == Sdl3Native.SDL_EVENT_MOUSE_BUTTON_DOWN)
        {
            byte button = ev[SdlMouseButtonOffset];
            if (_renderer.TryMapOverlayWindowPoint(mx, my, out float nx, out float ny, true))
            {
                s_overlayDragStartX = nx;
                s_overlayDragStartY = ny;
                s_overlayDragStartLayout = s_overlayEditorLayout;
                if (button == 1) s_overlayDragging = true;
                else if (button == 3) s_overlayResizing = true;
            }
        }
        else if (type == Sdl3Native.SDL_EVENT_MOUSE_BUTTON_UP)
        {
            s_overlayDragging = false;
            s_overlayResizing = false;
        }
        else if (type == Sdl3Native.SDL_EVENT_MOUSE_MOTION && (s_overlayDragging || s_overlayResizing))
        {
            if (_renderer.TryMapOverlayWindowPoint(mx, my, out float nx, out float ny, true))
            {
                float dx = nx - s_overlayDragStartX;
                float dy = ny - s_overlayDragStartY;
                var l = s_overlayDragStartLayout;
                if (s_overlayDragging)
                {
                    s_overlayEditorLayout = OverlayLayoutStore.Normalize(l with { X = l.X + dx, Y = l.Y + dy });
                }
                else if (s_overlayResizing)
                {
                    s_overlayEditorLayout = OverlayLayoutStore.Normalize(l with { Width = l.Width + dx, Height = l.Height + dy });
                }
            }
        }
    }

    private static void UpdateTouch(float windowX, float windowY)
    {
        if (_renderer is null) return;
        Sdl3Native.SDL_GetWindowSize(s_sdlWindow, out int lw, out int lh);
        if (lw <= 0 || lh <= 0) return;
        float pxScaleX = s_winWidth / (float)lw;
        float pxScaleY = s_winHeight / (float)lh;
        if (_renderer.TryFindPixel(windowX * pxScaleX, windowY * pxScaleY, s_winWidth, s_winHeight, out int px, out int py))
        {
            TouchScreen.Touch(Math.Clamp(px, 0, 255), Math.Clamp(py, 0, 191));
        }
    }

    private static bool IsUiPaused() => s_uiReady && UiBridge.mm2r_ui_is_game_paused();

    private static nint FirstGamepad()
    {
        uint* pads = Sdl3Native.SDL_GetGamepads(out int count);
        if (pads == null) return 0;
        uint id = count > 0 ? pads[0] : 0;
        Sdl3Native.SDL_free(pads);
        if (id == 0) return 0;
        nint pad = Sdl3Native.SDL_GetGamepadFromID(id);
        return pad != 0 ? pad : Sdl3Native.SDL_OpenGamepad(id);
    }

    private static bool PadDown(int binding, bool held = false)
    {
        if (s_gamepad == 0 || binding == 0) return false;
        int kind = (binding >> 16) & 0xFF;
        int index = binding & 0xFF;
        if (kind == 1) return Sdl3Native.SDL_GetGamepadButton(s_gamepad, index);
        if (kind != 2) return false;
        int value = Sdl3Native.SDL_GetGamepadAxis(s_gamepad, index);
        if ((binding & 0x100) == 0) value = -value;
        return value >= (held ? 12000 : 16384);
    }

    private static void PollSlot(ControlSlot slot, Mm2rAction action, ref bool held, byte* keys, int numKeys, bool enabled)
    {
        int i = (int)slot;
        int sc = s_settings.KeyBindings[i];
        int pad = s_settings.PadBindings[i];
        bool down = (sc > 0 && sc < numKeys && keys[sc] != 0) || PadDown(pad, held);
        if (enabled && down && !held)
        {
            s_actionQueue.Enqueue((action, 0, ""));
        }
        held = down;
    }

    private static void PollInput()
    {
        s_gamepad = FirstGamepad();
        byte* keys = Sdl3Native.SDL_GetKeyboardState(out int numKeys);
        if (keys == null) return;

        bool Key(int sc) => sc > 0 && sc < numKeys && keys[sc] != 0;

        bool menuOpen = s_uiReady && UiBridge.mm2r_ui_is_menu_open();
        // Global hotkeys
        bool f2 = Key(Sdl3Native.SDL_SCANCODE_F2);
        bool f3 = Key(Sdl3Native.SDL_SCANCODE_F3);
        bool f4 = Key(Sdl3Native.SDL_SCANCODE_F4);
        bool f12 = Key(Sdl3Native.SDL_SCANCODE_F12);

        if (f2 && !s_prevF2) s_actionQueue.Enqueue((Mm2rAction.CycleLayout, 0, ""));
        if (f3 && !s_prevF3) s_actionQueue.Enqueue((Mm2rAction.ToggleSwap, 0, ""));
        if (f4 && !s_prevF4) s_actionQueue.Enqueue((Mm2rAction.CycleFilter, 0, ""));
        if (f12 && !s_prevF12 && s_settings.ScreenLayout == ScreenLayoutMode.CornerOverlay && s_settings.PipPreferOutside)
        {
            s_overlayEditorActive = !s_overlayEditorActive;
            if (s_overlayEditorActive && _renderer is not null && _renderer.TryGetOverlayEditorLayout(out var cur))
            {
                s_overlayEditorLayout = cur;
            }
            ShowToast("info", "叠加视口编辑", s_overlayEditorActive ? "已开启 F12 布局编辑（再按 F12 保存退出）" : "已退出布局编辑", 2000);
        }
        s_prevF2 = f2;
        s_prevF3 = f3;
        s_prevF4 = f4;
        s_prevF12 = f12;

        // Bound shortcuts (keyboard OR gamepad)
        PollSlot(ControlSlot.Fullscreen, Mm2rAction.ToggleFullscreen, ref s_fsHeld, keys, numKeys, true);
        PollSlot(ControlSlot.SlotSave, Mm2rAction.SaveSlot, ref s_saveHeld, keys, numKeys, s_emulationStarted);
        PollSlot(ControlSlot.SlotLoad, Mm2rAction.LoadSlot, ref s_loadHeld, keys, numKeys, s_emulationStarted);
        PollSlot(ControlSlot.SlotPrev, Mm2rAction.PrevSlot, ref s_prevHeld, keys, numKeys, true);
        PollSlot(ControlSlot.SlotNext, Mm2rAction.NextSlot, ref s_nextHeld, keys, numKeys, true);

        bool testInput = s_autopressSequence is not null;
        if (!s_emulationStarted || (menuOpen && s_uiReady && UiBridge.mm2r_ui_is_system_menu_open()) || s_paused || (!s_hasFocus && !testInput))
        {
            s_fastForwarding = false;
            s_prevFfKey = false;
            Video.SetSpeedMultiplier(1.0f);
            Keypad.Pressed = testInput ? s_autopressPressed : Buttons.None;
            return;
        }

        // Fast-forward toggle (keyboard OR gamepad)
        bool ffActive = Key(s_settings.KeyBindings[(int)ControlSlot.FastForward]) || PadDown(s_settings.PadBindings[(int)ControlSlot.FastForward]);
        if (ffActive && !s_prevFfKey)
        {
            s_fastForwarding = !s_fastForwarding;
        }
        s_prevFfKey = ffActive;
        Video.SetSpeedMultiplier(s_fastForwarding ? s_settings.GetFastForwardMultiplier() : 1.0f);

        Buttons pressed = Buttons.None;
        for (int i = 0; i < 12; i++)
        {
            if (Key(s_settings.KeyBindings[i]))
            {
                pressed |= HostSettings.ButtonForSlot((ControlSlot)i);
            }
        }
        if (s_gamepad != 0)
        {
            for (int i = 0; i < 12; i++)
            {
                if (PadDown(s_settings.PadBindings[i]))
                {
                    pressed |= HostSettings.ButtonForSlot((ControlSlot)i);
                }
            }
            // Left thumbstick fallback for D-Pad
            short lx = Sdl3Native.SDL_GetGamepadAxis(s_gamepad, 0);
            short ly = Sdl3Native.SDL_GetGamepadAxis(s_gamepad, 1);
            if (lx < -16384) pressed |= Buttons.Left;
            if (lx > 16384) pressed |= Buttons.Right;
            if (ly < -16384) pressed |= Buttons.Up;
            if (ly > 16384) pressed |= Buttons.Down;
        }
        Keypad.Pressed = testInput ? s_autopressPressed : pressed;
    }

    private static void DrainUiActions()
    {
        while (s_actionQueue.TryDequeue(out var item))
        {
            switch (item.Action)
            {
                case Mm2rAction.LaunchGame:
                    if (StartEmulation())
                    {
                        UiBridge.mm2r_ui_hide_prelaunch();
                    }
                    break;
                case Mm2rAction.ResumeGame:
                    s_paused = false;
                    UiBridge.mm2r_ui_hide_prelaunch();
                    break;
                case Mm2rAction.PauseGame:
                    s_paused = !s_paused;
                    break;
                case Mm2rAction.StepFrame:
                    s_paused = true;
                    Interlocked.Increment(ref s_stepRequests);
                    break;
                case Mm2rAction.ForceBrightClear:
                    NTRModern.ARM9.Memory.Write16(0x0400006Cu, 0);
                    NTRModern.ARM9.Memory.Write16(0x0400106Cu, 0);
                    ShowToast("info", "亮度遮罩", "已清除 MASTER_BRIGHT 遮罩。", 1800);
                    break;
                case Mm2rAction.Quit:
                    s_running = false;
                    break;
                case Mm2rAction.ResetGame:
                case Mm2rAction.RestartApp:
                    s_settings.Save(s_dataDir);
                    s_restartRequested = true;
                    s_running = false;
                    break;
                case Mm2rAction.SettingsChanged:
                    SyncSettingsFromUi();
                    break;
                case Mm2rAction.ToggleFullscreen:
                    s_settings.Fullscreen = !s_settings.Fullscreen;
                    ApplyWindowSettings(forceResize: false);
                    PushSettingsToUi();
                    s_settings.Save(s_dataDir);
                    break;
                case Mm2rAction.CycleLayout:
                {
                    s_settings.ScreenLayout = s_settings.ScreenLayout switch
                    {
                        ScreenLayoutMode.Horizontal => ScreenLayoutMode.CornerOverlay,
                        ScreenLayoutMode.CornerOverlay => ScreenLayoutMode.Stacked,
                        ScreenLayoutMode.Stacked => ScreenLayoutMode.TopOnly,
                        ScreenLayoutMode.TopOnly => ScreenLayoutMode.BottomOnly,
                        ScreenLayoutMode.BottomOnly => ScreenLayoutMode.Auto3D,
                        _ => ScreenLayoutMode.Horizontal,
                    };
                    ApplyWindowSettings(forceResize: true);
                    PushSettingsToUi();
                    s_settings.Save(s_dataDir);
                    string lbl = s_settings.ScreenLayout switch
                    {
                        ScreenLayoutMode.Horizontal => "左右并排（横屏）",
                        ScreenLayoutMode.CornerOverlay => "画中画叠加（角落小屏）",
                        ScreenLayoutMode.Stacked => "上下并排",
                        ScreenLayoutMode.TopOnly => "仅上屏",
                        ScreenLayoutMode.BottomOnly => "仅下屏",
                        _ => "自动主屏",
                    };
                    ShowToast("info", "屏幕布局", lbl, 1400);
                    break;
                }
                case Mm2rAction.ToggleSwap:
                    s_settings.SwapScreens = !s_settings.SwapScreens;
                    ApplyDisplayOptions();
                    PushSettingsToUi();
                    s_settings.Save(s_dataDir);
                    break;
                case Mm2rAction.CycleFilter:
                    s_settings.GraphicsFilter = (GraphicsFilter)(((int)s_settings.GraphicsFilter + 1) % 13);
                    ApplyDisplayOptions();
                    PushSettingsToUi();
                    s_settings.Save(s_dataDir);
                    ShowToast("info", "画面滤镜", HostSettings.FilterName((int)s_settings.GraphicsFilter), 1200);
                    break;
                case Mm2rAction.SaveBattery:
                    bool flushed = Game.FlushSave();
                    ShowToast(flushed ? "success" : "warning", "写入存档", flushed ? "已将电池存档写入磁盘。" : "当前没有可写入的电池存档。", 2200);
                    break;
                case Mm2rAction.SaveSlot:
                    s_saveSlotTarget = item.Arg > 0 ? Math.Clamp(item.Arg, 1, SaveSlots.Count) : s_currentSlot;
                    s_saveSlotPending = true;
                    break;
                case Mm2rAction.LoadSlot:
                    PerformLoadState(item.Arg > 0 ? Math.Clamp(item.Arg, 1, SaveSlots.Count) : s_currentSlot);
                    break;
                case Mm2rAction.DeleteSlot:
                    if (SaveSlots.DeleteState(s_dataDir, item.Arg > 0 ? item.Arg : s_currentSlot, out string delMsg))
                    {
                        PushSaveSlots();
                        ShowToast("info", "即时存档", delMsg, 2000);
                    }
                    else
                    {
                        ShowToast("warning", "即时存档", delMsg, 2000);
                    }
                    break;
                case Mm2rAction.SetSlot:
                    s_currentSlot = Math.Clamp(item.Arg, 1, SaveSlots.Count);
                    PushSaveSlots();
                    break;
                case Mm2rAction.NextSlot:
                    s_currentSlot = s_currentSlot >= SaveSlots.Count ? 1 : s_currentSlot + 1;
                    PushSaveSlots();
                    ShowToast("info", "即时存档", $"当前槽位：{s_currentSlot}", 1200);
                    break;
                case Mm2rAction.PrevSlot:
                    s_currentSlot = s_currentSlot <= 1 ? SaveSlots.Count : s_currentSlot - 1;
                    PushSaveSlots();
                    ShowToast("info", "即时存档", $"当前槽位：{s_currentSlot}", 1200);
                    break;
                case Mm2rAction.SelectRom:
                    if (!string.IsNullOrEmpty(item.Path))
                    {
                        var err = Game.SelectROM(item.Path, GameId);
                        s_romReady = err == ROMValidationError.Good;
                        ShowToast(s_romReady ? "success" : "error", "选择 ROM", s_romReady ? "ROM 校验通过。" : $"ROM 无效：{err}", 2500);
                    }
                    else
                    {
                        ShowOpenRomDialog();
                    }
                    break;
                case Mm2rAction.ImportSave:
                    if (!string.IsNullOrEmpty(item.Path))
                    {
                        bool ok = Game.ImportSave(item.Path, GameId, out string info);
                        ShowToast(ok ? "success" : "error", "导入存档", ok ? "存档已导入，请重启游戏生效。" : info, 2600);
                    }
                    else
                    {
                        ShowImportSaveDialog();
                    }
                    break;
                case Mm2rAction.ExportSave:
                    if (!string.IsNullOrEmpty(item.Path))
                    {
                        Game.FlushSave();
                        string src = Game.GetSavePath(GameId);
                        if (File.Exists(src))
                        {
                            File.Copy(src, item.Path, true);
                            ShowToast("success", "导出存档", $"已导出至 {Path.GetFileName(item.Path)}", 2200);
                        }
                        else
                        {
                            ShowToast("warning", "导出存档", "找不到电池存档文件。", 2200);
                        }
                    }
                    else
                    {
                        ShowExportSaveDialog();
                    }
                    break;
            }
        }
    }

    private static void PerformSaveState(int slot)
    {
        bool saveOk = SaveSlots.SaveState(s_dataDir, slot, out string msg);
        if (s_testSaveStateFrame > 0)
        {
            Console.Error.WriteLine($"[TEST-SAVE-STATE] ok={saveOk} msg={msg}");
        }
        if (saveOk)
        {
            s_currentSlot = slot;
            if (_renderer is not null)
            {
                try
                {
                    bool prevCap = _renderer.CaptureFinalFrame;
                    _renderer.CaptureFinalFrame = true;
                    SaveSlots.DeleteScreenshots(s_dataDir, slot);
                    long ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    string shotPath = SaveSlots.ScreenshotPathOf(s_dataDir, slot, ts);
                    SaveFinalCapturePng(shotPath);
                    _renderer.CaptureFinalFrame = prevCap;
                }
                catch { }
            }
            PushSaveSlots();
            ShowToast("success", "即时存档", msg, 2000);
        }
        else
        {
            ShowToast("error", "即时存档", msg, 2600);
        }
    }

    private static void PerformLoadState(int slot)
    {
        string path = SaveSlots.StatePathOf(s_dataDir, slot);
        if (!File.Exists(path))
        {
            ShowToast("warning", "即时读档", $"槽位 {slot} 为空。", 1800);
            return;
        }
        try
        {
            byte[] data = File.ReadAllBytes(path);
            if (!LibRecomp.Savestate.TryValidate(data, out string msg))
            {
                ShowToast("error", "即时读档", $"存档无效：{msg}", 2600);
                return;
            }
            Game.StopForReload();
            s_emulationStarted = false;
            var userSettings = new UserSettings("PLAYER", "", Language.Japanese, 0, 1, 1);
            if (Game.Start(GameId, Model.DSLite, userSettings, err => { Console.Error.WriteLine("GAME ERROR: " + err); s_errorSignal.Set(); }, state: data))
            {
                s_emulationStarted = true;
                s_paused = false;
                s_currentSlot = slot;
                PushSaveSlots();
                ShowToast("success", "即时读档", $"已读取槽位 {slot}。", 1800);
            }
            else
            {
                ShowToast("error", "即时读档", "读档重启失败。", 2600);
            }
        }
        catch (Exception ex)
        {
            ShowToast("error", "即时读档", $"读档异常：{ex.Message}", 2600);
        }
    }

    private static (int Width, int Height) ComputeWindowSize(float dpiScale)
    {
        int scale = Math.Clamp(s_settings.WindowScale, 1, 6);
        int marginW = Math.Clamp(s_settings.MarginWidth, 0, 64);
        int singleW = 256 + 2 * marginW;
        int rawW = (s_settings.ScreenLayout == ScreenLayoutMode.Horizontal ? singleW * 2 : singleW) * scale;
        int rawH = (s_settings.ScreenLayout == ScreenLayoutMode.Stacked ? 384 : 192) * scale;
        if (s_settings.ScreenLayout == ScreenLayoutMode.Horizontal)
        {
            double topScale = 1.0 - Math.Clamp(s_settings.HorizontalSplitBias - 151, -150, 150) / 300.0;
            double bottomScale = 2.0 - topScale;
            rawW = (int)Math.Round((512 + 2.0 * marginW * topScale) * scale);
            rawH = (int)Math.Round(rawH * Math.Max(topScale, bottomScale));
        }

        int minW = s_settings.ScreenLayout == ScreenLayoutMode.Horizontal ? 1280 : 1024;
        int minH = s_settings.ScreenLayout == ScreenLayoutMode.Horizontal ? 720 : 576;
        int dpW = Math.Max(rawW, minW);
        int dpH = Math.Max(rawH, minH);
        float clampedScale = Math.Clamp(dpiScale, 1.0f, 2.0f);
        int pxW = (int)MathF.Round(dpW * clampedScale);
        int pxH = (int)MathF.Round(dpH * clampedScale);

        uint disp = Sdl3Native.SDL_GetPrimaryDisplay();
        if (disp != 0 && Sdl3Native.SDL_GetDisplayUsableBounds(disp, out var bounds) && bounds.W > 0 && bounds.H > 0)
        {
            pxW = Math.Min(pxW, (int)(bounds.W * 0.92f));
            pxH = Math.Min(pxH, (int)(bounds.H * 0.90f));
        }
        return (Math.Max(640, pxW), Math.Max(420, pxH));
    }

    private static void ApplyWindowSettings(bool forceResize = false)
    {
        _renderer?.SetHighRefreshMode(s_settings.Fps120Experimental);
        ApplyDisplayOptions();

        if (s_sdlWindow == 0) return;

        if (s_settings.Fullscreen != s_isFullscreen)
        {
            s_isFullscreen = s_settings.Fullscreen;
            Sdl3Native.SDL_SetWindowFullscreen(s_sdlWindow, s_isFullscreen);
        }

        if (!s_isFullscreen && (!s_hasAppliedFirstScale || forceResize))
        {
            s_hasAppliedFirstScale = true;
            float dispScale = Sdl3Native.SDL_GetWindowDisplayScale(s_sdlWindow);
            if (dispScale <= 0.0f) dispScale = 1.0f;
            var (w, h) = ComputeWindowSize(dispScale);
            Sdl3Native.SDL_SetWindowSize(s_sdlWindow, w, h);
            Sdl3Native.SDL_SetWindowPosition(s_sdlWindow, Sdl3Native.SDL_WINDOWPOS_CENTERED, Sdl3Native.SDL_WINDOWPOS_CENTERED);
            Sdl3Native.SDL_GetWindowSizeInPixels(s_sdlWindow, out s_winWidth, out s_winHeight);
        }
    }

    private static void SyncSettingsFromUi()
    {
        if (!s_uiReady) return;
        int oldScale = s_settings.WindowScale;
        var oldLayout = s_settings.ScreenLayout;
        int oldMargin = s_settings.MarginWidth;
        UiBridge.Mm2rUiSettings native;
        UiBridge.mm2r_ui_get_settings(&native);
        s_settings.FromNative(in native);
        s_settings.Save(s_dataDir);

        ApplyWindowSettings(forceResize: oldScale != s_settings.WindowScale || oldLayout != s_settings.ScreenLayout || oldMargin != s_settings.MarginWidth);
    }

    private static void ApplyDisplayOptions()
    {
        if (_renderer is null) return;
        var (sizing, viewOptions) = BuildPresentationOptions();
        _renderer.SetDisplayOptions(sizing, viewOptions);
    }

    private static void PushSettingsToUi()
    {
        if (!s_uiReady) return;
        var native = s_settings.ToNative();
        UiBridge.mm2r_ui_set_settings(&native);
    }

    private static void PushSaveSlots()
    {
        if (!s_uiReady) return;
        var slots = stackalloc UiBridge.Mm2rSaveSlotInfo[SaveSlots.Count];
        for (int i = 0; i < SaveSlots.Count; i++)
        {
            int slotNum = i + 1;
            slots[i] = default;
            if (SaveSlots.HasState(s_dataDir, slotNum))
            {
                slots[i].Exists = 1;
                string statePath = SaveSlots.StatePathOf(s_dataDir, slotNum);
                var dto = new DateTimeOffset(File.GetLastWriteTimeUtc(statePath));
                slots[i].SavedAtUnix = dto.ToUnixTimeSeconds();
                string? shot = SaveSlots.FindScreenshotPath(s_dataDir, slotNum);
                if (!string.IsNullOrEmpty(shot))
                {
                    WriteFixedUtf8(slots[i].ScreenshotPath, 320, shot.Replace('\\', '/'));
                }
            }
        }
        s_saveSlotsRevision++;
        UiBridge.mm2r_ui_set_save_slots(slots, SaveSlots.Count, s_saveSlotsRevision, s_currentSlot);
    }

    private static UiBridge.Mm2rDebugTelemetry BuildTelemetry()
    {
        var t = new UiBridge.Mm2rDebugTelemetry
        {
            Fps = s_liveFps,
            CpuSpeedPct = s_liveFps > 0 ? s_liveFps / 60f * 100f : 0f,
            FrameMs = s_lastFrameMs,
            MaxFrameMs = s_maxFrameMs,
            Arm9Pc = 0,
            Arm7Pc = 0,
            DispA = s_lastDispA,
            DispB = s_lastDispB,
            BrightA = (ushort)s_lastBrightA,
            BrightB = (ushort)s_lastBrightB,
            BldCntA = s_lastBldCntA,
            BldCntB = s_lastBldCntB,
            Disp3dCnt = s_lastDisp3dCnt,
            PolygonCount = s_lastPolygonCount,
            VramNz = s_lastVramNz,
            PalNz = s_lastPalNz,
            OamNz = s_lastOamNz,
            FrameCount = (ulong)Interlocked.Read(ref s_frames),
            Paused = s_paused ? 1 : 0,
            GameRunning = s_emulationStarted ? 1 : 0,
            RomReady = s_romReady ? 1 : 0,
            FastForwarding = s_fastForwarding ? 1 : 0,
            WinWidth = s_winWidth,
            WinHeight = s_winHeight,
            RenderWidth3D = 256 * (_renderer?.Scale3D ?? 1),
            RenderHeight3D = 192 * (_renderer?.Scale3D ?? 1),
            Scale3D = _renderer?.Scale3D ?? 1,
            SubmitMs = s_lastSubmitMs,
            MemMb = (int)(Environment.WorkingSet / (1024 * 1024)),
        };
        WriteFixedUtf8(t.RomLabel, 260, s_romReady ? "METALMAX2R (TMXJ / V0.99)" : "");
        return t;
    }

    private static void WriteFixedUtf8(byte* dst, int capacity, string value)
    {
        if (capacity <= 0) return;
        byte[] bytes = Encoding.UTF8.GetBytes(value ?? "");
        int n = Math.Min(bytes.Length, capacity - 1);
        for (int i = 0; i < n; i++) dst[i] = bytes[i];
        dst[n] = 0;
    }

    private static void ShowToast(string type, string title, string message, int durationMs)
    {
        if (!s_uiReady) return;
        UiBridge.mm2r_ui_show_toast(type, title, message, durationMs);
    }

    private sealed class DialogAlloc(byte* name, byte* pat, Sdl3Native.SDL_DialogFileFilter* filter)
    {
        public void Free()
        {
            NativeMemory.Free(name);
            NativeMemory.Free(pat);
            NativeMemory.Free(filter);
        }
    }

    private static nint AllocFilter(ReadOnlySpan<byte> nameUtf8, ReadOnlySpan<byte> patUtf8, out Sdl3Native.SDL_DialogFileFilter* filterPtr)
    {
        byte* name = (byte*)NativeMemory.Alloc((nuint)(nameUtf8.Length + 1));
        nameUtf8.CopyTo(new Span<byte>(name, nameUtf8.Length));
        name[nameUtf8.Length] = 0;

        byte* pat = (byte*)NativeMemory.Alloc((nuint)(patUtf8.Length + 1));
        patUtf8.CopyTo(new Span<byte>(pat, patUtf8.Length));
        pat[patUtf8.Length] = 0;

        filterPtr = (Sdl3Native.SDL_DialogFileFilter*)NativeMemory.Alloc((nuint)sizeof(Sdl3Native.SDL_DialogFileFilter));
        *filterPtr = new Sdl3Native.SDL_DialogFileFilter { Name = name, Pattern = pat };
        return GCHandle.ToIntPtr(GCHandle.Alloc(new DialogAlloc(name, pat, filterPtr)));
    }

    private static void FreeFilter(nint userdata)
    {
        if (userdata == 0) return;
        var h = GCHandle.FromIntPtr(userdata);
        (h.Target as DialogAlloc)?.Free();
        h.Free();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static void OnRomPicked(nint userdata, byte** filelist, int filter)
    {
        FreeFilter(userdata);
        if (filelist != null && filelist[0] != null)
        {
            string? picked = Marshal.PtrToStringUTF8((nint)filelist[0]);
            if (!string.IsNullOrEmpty(picked)) s_actionQueue.Enqueue((Mm2rAction.SelectRom, 1, picked));
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static void OnImportSavePicked(nint userdata, byte** filelist, int filter)
    {
        FreeFilter(userdata);
        if (filelist != null && filelist[0] != null)
        {
            string? picked = Marshal.PtrToStringUTF8((nint)filelist[0]);
            if (!string.IsNullOrEmpty(picked)) s_actionQueue.Enqueue((Mm2rAction.ImportSave, 1, picked));
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static void OnExportSavePicked(nint userdata, byte** filelist, int filter)
    {
        FreeFilter(userdata);
        if (filelist != null && filelist[0] != null)
        {
            string? picked = Marshal.PtrToStringUTF8((nint)filelist[0]);
            if (!string.IsNullOrEmpty(picked)) s_actionQueue.Enqueue((Mm2rAction.ExportSave, 1, picked));
        }
    }

    private static void ShowOpenRomDialog()
    {
        nint userdata = AllocFilter("NDS ROM"u8, "nds"u8, out var filterPtr);
        Sdl3Native.SDL_ShowOpenFileDialog(&OnRomPicked, userdata, s_sdlWindow, filterPtr, 1, null, false);
    }

    private static void ShowImportSaveDialog()
    {
        nint userdata = AllocFilter("Save Files"u8, "sav"u8, out var filterPtr);
        Sdl3Native.SDL_ShowOpenFileDialog(&OnImportSavePicked, userdata, s_sdlWindow, filterPtr, 1, null, false);
    }

    private static void ShowExportSaveDialog()
    {
        nint userdata = AllocFilter("Save Files"u8, "sav"u8, out var filterPtr);
        Sdl3Native.SDL_ShowSaveFileDialog(&OnExportSavePicked, userdata, s_sdlWindow, filterPtr, 1, "mm2r.sav");
    }

    private static void InitAudio()
    {
        var spec = new Sdl3Native.SDL_AudioSpec
        {
            Format = Sdl3Native.SDL_AUDIO_S16,
            Channels = 2,
            Freq = 32768,
        };
        s_audioStream = Sdl3Native.SDL_OpenAudioDeviceStream(Sdl3Native.SDL_AUDIO_DEVICE_DEFAULT_PLAYBACK, &spec, 0, 0);
        if (s_audioStream != 0)
        {
            Sdl3Native.SDL_ResumeAudioStreamDevice(s_audioStream);
        }
    }

    private static void OnSamplesReady(ReadOnlySpan<short> samples, int sampleRate)
    {
        if (s_audioStream == 0 || samples.IsEmpty || s_settings.Muted || s_settings.Volume <= 0)
        {
            return;
        }
        // Cap queued audio to ~120ms to prevent drift
        if (Sdl3Native.SDL_GetAudioStreamQueued(s_audioStream) > 32768 * 2 * 2 / 8)
        {
            return;
        }
        if (s_settings.Volume >= 100)
        {
            fixed (short* p = samples)
            {
                Sdl3Native.SDL_PutAudioStreamData(s_audioStream, p, samples.Length * 2);
            }
            return;
        }
        float gain = Math.Clamp(s_settings.Volume, 0, 100) / 100f;
        short[] scaled = new short[samples.Length];
        for (int i = 0; i < samples.Length; i++)
        {
            scaled[i] = (short)Math.Clamp((int)(samples[i] * gain), short.MinValue, short.MaxValue);
        }
        fixed (short* p = scaled)
        {
            Sdl3Native.SDL_PutAudioStreamData(s_audioStream, p, scaled.Length * 2);
        }
    }

    private static void Cleanup()
    {
        s_running = false;
        Sound.SamplesReady -= OnSamplesReady;
        if (s_emulationStarted)
        {
            Game.Quit();
            s_emulationStarted = false;
        }
        if (s_audioStream != 0)
        {
            Sdl3Native.SDL_DestroyAudioStream(s_audioStream);
            s_audioStream = 0;
        }
        if (s_uiReady)
        {
            try { UiBridge.mm2r_ui_shutdown(); } catch { }
            s_uiReady = false;
        }
        _renderer?.Dispose();
        _renderer = null;
        if (s_sdlWindow != 0)
        {
            Sdl3Native.SDL_DestroyWindow(s_sdlWindow);
            s_sdlWindow = 0;
        }
        if (!s_headless)
        {
            Sdl3Native.SDL_Quit();
        }
    }

    private static void SaveFinalCapturePng(string path)
    {
        if (_renderer is null) return;
        var shot = _renderer.TakeFinalScreenshot();
        if (shot is null || shot.Width <= 0 || shot.Height <= 0 || shot.Pixels.Length < shot.Width * shot.Height * 4)
        {
            Console.Error.WriteLine($"CAPTURE FAIL: {path} (null or empty)");
            return;
        }
        int w = shot.Width, h = shot.Height;
        int stride = w * 4;
        byte[] raw = new byte[h * (1 + stride)];
        int nonDark = 0;
        for (int y = 0; y < h; y++)
        {
            int srcY = shot.PixelsStartAtBottom ? (h - 1 - y) : y;
            int dstRow = y * (1 + stride);
            raw[dstRow] = 0; // filter: None
            int srcRow = srcY * stride;
            Buffer.BlockCopy(shot.Pixels, srcRow, raw, dstRow + 1, stride);
            // Swap BGRA -> RGBA for accurate PNG colors
            for (int x = 0; x < w; x++)
            {
                int p = dstRow + 1 + x * 4;
                (raw[p], raw[p + 2]) = (raw[p + 2], raw[p]);
            }
            for (int x = 0; x < w; x += 8)
            {
                int p = srcRow + x * 4;
                if (shot.Pixels[p] > 20 || shot.Pixels[p + 1] > 20 || shot.Pixels[p + 2] > 20) nonDark++;
            }
        }
        WritePngRgba(path, w, h, raw);
        Console.Error.WriteLine($"CAPTURE OK: {path} ({w}x{h}, nonDarkSamples={nonDark})");
    }

    private static void WritePngRgba(string path, int w, int h, byte[] filteredRows)
    {
        using var fs = File.Create(path);
        fs.Write([137, 80, 78, 71, 13, 10, 26, 10]);

        byte[] ihdr = new byte[13];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), w);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 4), h);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 6; // RGBA
        WritePngChunk(fs, "IHDR"u8, ihdr);

        using var zms = new MemoryStream();
        using (var zlib = new ZLibStream(zms, CompressionLevel.Fastest, leaveOpen: true))
        {
            zlib.Write(filteredRows);
        }
        WritePngChunk(fs, "IDAT"u8, zms.ToArray());
        WritePngChunk(fs, "IEND"u8, []);
    }

    private static void WritePngChunk(Stream s, ReadOnlySpan<byte> type, byte[] data)
    {
        Span<byte> len = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
        s.Write(len);
        s.Write(type);
        if (data.Length > 0) s.Write(data);

        uint crc = 0xFFFFFFFFu;
        crc = Crc32Update(crc, type);
        crc = Crc32Update(crc, data);
        crc ^= 0xFFFFFFFFu;
        Span<byte> crcBytes = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        s.Write(crcBytes);
    }

    private static uint Crc32Update(uint crc, ReadOnlySpan<byte> data)
    {
        for (int i = 0; i < data.Length; i++)
        {
            crc ^= data[i];
            for (int b = 0; b < 8; b++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : (crc >> 1);
            }
        }
        return crc;
    }

    private static int CountNonZero(ReadOnlySpan<byte> span)
    {
        int count = 0;
        for (int i = 0; i < span.Length; i++)
        {
            if (span[i] != 0) count++;
        }
        return count;
    }

    // ---- MM2R-specific NitroSDK patches (preserved verbatim) ----
    private static void InstallPatches()
    {
        // OS_SaveContext (ARM9 & ARM7)
        RecompiledFuncs.ARM9.Funcs.Patches.FUN_02005E70 =
            ctx => LibRecomp.ARM9.Recomp.SaveContext(ctx, RecompiledFuncs.ARM9.Funcs.Original.FUN_02005E70);
        RecompiledFuncs.ARM7.Funcs.Patches.FUN_037FCC18 =
            ctx => LibRecomp.ARM7.Recomp.SaveContext(ctx, RecompiledFuncs.ARM7.Funcs.Original.FUN_037FCC18);

        // ITCM __fill_mem (r0 = dst, r1 = byteVal, r2 = len)
        RecompiledFuncs.ARM9.Funcs.Patches.FUN_01FF963C = ctx =>
        {
            uint dst = ctx.R0;
            byte val = (byte)(ctx.R1 & 0xFFu);
            uint len = ctx.R2;
            uint end = dst + len;
            if (NTRModern.ARM9.Memory.TryFastFillMainRam(dst, val, len))
            {
                ctx.R0 = end;
                ctx.R2 = 0;
                return;
            }
            while (len > 0 && (dst & 3u) != 0)
            {
                NTRModern.ARM9.Memory.Write8(dst++, val);
                len--;
            }
            if (len >= 4)
            {
                uint word = val * 0x01010101u;
                while (len >= 4)
                {
                    NTRModern.ARM9.Memory.Write32(dst, word);
                    dst += 4;
                    len -= 4;
                }
            }
            while (len > 0)
            {
                NTRModern.ARM9.Memory.Write8(dst++, val);
                len--;
            }
            ctx.R0 = end;
            ctx.R2 = 0;
        };

        // ITCM __copy_mem (r0 = src, r1 = dst, r2 = len) - NitroSDK argument order!
        RecompiledFuncs.ARM9.Funcs.Patches.FUN_01FF9850 = ctx =>
        {
            uint src = ctx.R0;
            uint dst = ctx.R1;
            uint len = ctx.R2;
            uint srcEnd = src + len;
            uint dstEnd = dst + len;
            if (NTRModern.ARM9.Memory.TryFastCopyMainRam(src, dst, len))
            {
                ctx.R0 = srcEnd;
                ctx.R1 = dstEnd;
                ctx.R2 = 0;
                return;
            }
            if (((src | dst) & 3u) == 0)
            {
                while (len >= 4)
                {
                    NTRModern.ARM9.Memory.Write32(dst, NTRModern.ARM9.Memory.Read32(src));
                    src += 4;
                    dst += 4;
                    len -= 4;
                }
            }
            while (len > 0)
            {
                NTRModern.ARM9.Memory.Write8(dst++, NTRModern.ARM9.Memory.Read8(src++));
                len--;
            }
            ctx.R0 = srcEnd;
            ctx.R1 = dstEnd;
            ctx.R2 = 0;
        };

        // Dynamic ARM9 overlay loading on FS_StartOverlay (FUN_02009BF8)
        var origStartOverlay = RecompiledFuncs.ARM9.Funcs.Original.FUN_02009BF8;
        RecompiledFuncs.ARM9.Funcs.Patches.FUN_02009BF8 = ctx =>
        {
            uint ovId = 0, ovRam = 0;
            bool loading = !LibRecomp.ARM9.Recomp.IsUnwinding;
            if (loading)
            {
                ovId = NTRModern.ARM9.Memory.Read32(ctx.R0);
                uint ram = NTRModern.ARM9.Memory.Read32(ctx.R0 + 4u);
                uint size = NTRModern.ARM9.Memory.Read32(ctx.R0 + 8u);
                ovRam = ram;
                Console.Error.WriteLine($"OVLOAD frame={Interlocked.Read(ref s_frames)} id={ovId} ram=0x{ram:X8} size=0x{size:X}");
                LibRecomp.ARM9.Recomp.LoadOverlayById(ovId);
                if (ovId is 0 or 1 or 2 or 3 or 4 or 6 or 7)
                {
                    // Entry/exit stubs at overlay base are two 2-byte Thumb bx lr (70 47 00 00 70 47 00 00).
                    LibRecomp.ARM9.Recomp.RegisterOverlayFunc(ram, static _ => { });
                    LibRecomp.ARM9.Recomp.RegisterOverlayFunc(ram + 4u, static _ => { });
                }
                if (ovId == 0)
                {
                    InstallOv0Bypass();
                }
            }
            origStartOverlay(ctx);
            if (loading && ovId == 0 && ovRam == 0x02274CC0u)
            {
                PatchOv0Ram(ovRam);
            }
        };
    }

    // Overlay 0 carries a code-protection layer (self-decrypting stubs, hash gates, lazy blob
    // unpackers). Its decrypted image is recompiled statically (recomp/ov0_full.bin); at run time
    // the image is written to guest RAM on load, the protection stubs become no-ops and the
    // trampolines jump straight to their unpacked functions.
    private static byte[]? s_ov0Image;

    private static void InstallOv0Bypass()
    {
        foreach (uint stub in new uint[] { 0x022762A4u, 0x022775A4u, 0x022765E0u, 0x02275478u, 0x022759B8u })
        {
            LibRecomp.ARM9.Recomp.RegisterOverlayFunc(stub, static _ => { });
        }

        void Tramp(uint tramp, RecompFunc target) => LibRecomp.ARM9.Recomp.RegisterOverlayFunc(tramp, target);

        Tramp(0x02275258u, RecompiledFuncs.ARM9.Funcs.OV0_FUN_02274DE8);
        Tramp(0x022752E0u, RecompiledFuncs.ARM9.Funcs.OV0_FUN_02274F04);
        Tramp(0x02275368u, RecompiledFuncs.ARM9.Funcs.OV0_FUN_02275020);
        Tramp(0x022753F0u, RecompiledFuncs.ARM9.Funcs.OV0_FUN_0227513C);
        Tramp(0x02276084u, RecompiledFuncs.ARM9.Funcs.OV0_FUN_02275A04);
        Tramp(0x0227610Cu, RecompiledFuncs.ARM9.Funcs.OV0_FUN_02275D44);
        Tramp(0x02276194u, RecompiledFuncs.ARM9.Funcs.OV0_FUN_02275BA4);
        Tramp(0x0227621Cu, RecompiledFuncs.ARM9.Funcs.OV0_FUN_02275EE4);
        Tramp(0x02277384u, RecompiledFuncs.ARM9.Funcs.OV0_FUN_02276874);
        Tramp(0x0227740Cu, RecompiledFuncs.ARM9.Funcs.OV0_FUN_02276DFC);
        Tramp(0x02277494u, RecompiledFuncs.ARM9.Funcs.OV0_FUN_0227660C);
        Tramp(0x0227751Cu, RecompiledFuncs.ARM9.Funcs.OV0_FUN_022766E4);
    }

    private static void PatchOv0Ram(uint ram)
    {
        if (s_ov0Image is null)
        {
            using var res = typeof(Program).Assembly.GetManifestResourceStream("ov0_full.bin");
            if (res is null)
            {
                Console.Error.WriteLine("[OV0] embedded ov0_full.bin missing; overlay 0 stays encrypted.");
                s_ov0Image = [];
            }
            else
            {
                s_ov0Image = new byte[res.Length];
                res.ReadExactly(s_ov0Image, 0, s_ov0Image.Length);
            }
        }
        if (s_ov0Image.Length == 0)
        {
            return;
        }
        for (int i = 0; i < s_ov0Image.Length; i++)
        {
            NTRModern.ARM9.Memory.Write8(ram + (uint)i, s_ov0Image[i]);
        }
        Console.Error.WriteLine($"[OV0] wrote decrypted image ({s_ov0Image.Length} bytes) at 0x{ram:X8} frame={Interlocked.Read(ref s_frames)}");
    }
}
