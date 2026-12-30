using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace MetalMax2R;

/// <summary>
/// MM2R 文件日志：每次启动在 &lt;程序目录&gt;/log/ 下创建 mm2r_*.log。
/// 日志系统本身的任何失败都不会影响游戏启动或运行。
/// </summary>
internal static class GameLogger
{
    private const int MaxRetainedLogFiles = 5;
    private const int MaxExceptionDepth = 8;

    /// <summary>启动头里检查的关键原生 DLL。</summary>
    private static readonly string[] NativeDlls = ["mm2r_ui.dll", "SDL3.dll", "libusb-1.0.dll"];

    private static readonly object s_sync = new();
    private static StreamWriter? s_writer;
    private static bool s_initialized;
    private static bool s_shutdown;

    /// <summary>本次运行的日志文件绝对路径；未初始化时为空串。</summary>
    public static string LogFilePath { get; private set; } = "";

    public static bool IsInitialized { get; private set; }

    public static void Init(string[] args)
    {
        lock (s_sync)
        {
            if (s_initialized || s_shutdown)
            {
                return;
            }

            try
            {
                string logDir = Path.Combine(AppContext.BaseDirectory, "log");
                Directory.CreateDirectory(logDir);
                CleanupOldLogs(logDir);

                string fileName = $"mm2r_{DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture)}_{Environment.ProcessId}.log";
                LogFilePath = Path.Combine(logDir, fileName);

                // FileShare.ReadWrite: 运行中允许其它进程只读打开或复制日志。
                var stream = new FileStream(LogFilePath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
                s_writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
                {
                    AutoFlush = true,
                };
                s_initialized = true;
                IsInitialized = true;
                WriteSessionHeader(args);
            }
            catch
            {
                // 日志初始化失败不允许影响游戏本体。
                s_initialized = false;
                IsInitialized = false;
                try
                {
                    s_writer?.Dispose();
                }
                catch
                {
                }
                s_writer = null;
            }
        }
    }

    public static void Shutdown()
    {
        lock (s_sync)
        {
            if (s_shutdown)
            {
                return;
            }

            s_shutdown = true;
            if (!s_initialized)
            {
                return;
            }

            try
            {
                s_writer?.WriteLine("================ MM2R Session End ================");
                s_writer?.Flush();
                s_writer?.Dispose();
            }
            catch
            {
            }

            s_writer = null;
            s_initialized = false;
            IsInitialized = false;
        }
    }

    public static void Flush(int timeoutMs = 1000)
    {
        _ = timeoutMs;
        lock (s_sync)
        {
            try
            {
                s_writer?.Flush();
            }
            catch
            {
            }
        }
    }

    public static void WriteSessionHeader(string[] args)
    {
        string[] effectiveArgs = args ?? [];
        string processPath;
        try
        {
            processPath = Environment.ProcessPath ?? "-";
        }
        catch
        {
            processPath = "-";
        }

        lock (s_sync)
        {
            if (!s_initialized || s_writer is null)
            {
                return;
            }

            WriteRaw("================ MM2R Session Start ================");
            WriteRaw(FormatLine("INFO", "SESSION", $"started={DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} tz={TimeZoneInfo.Local.Id} utc_offset={TimeZoneInfo.Local.GetUtcOffset(DateTime.Now)}"));
            WriteRaw(FormatLine("INFO", "SESSION", $"pid={Environment.ProcessId} process={processPath}"));
            WriteRaw(FormatLine("INFO", "SESSION", $"base_dir={AppContext.BaseDirectory}"));
            WriteRaw(FormatLine("INFO", "SESSION", $"cwd={SafeCurrentDirectory()}"));
            WriteRaw(FormatLine("INFO", "SESSION", $"argc={effectiveArgs.Length} args=[{string.Join(' ', effectiveArgs)}]"));
            WriteRaw(FormatLine("INFO", "ENV", $"os={RuntimeInformation.OSDescription}"));
            WriteRaw(FormatLine("INFO", "ENV", $"os_arch={RuntimeInformation.OSArchitecture} proc_arch={RuntimeInformation.ProcessArchitecture} framework={RuntimeInformation.FrameworkDescription} cpus={Environment.ProcessorCount}"));

            foreach (string dll in NativeDlls)
            {
                string libPath = Path.Combine(AppContext.BaseDirectory, "lib", dll);
                string path = File.Exists(libPath) ? libPath : Path.Combine(AppContext.BaseDirectory, dll);
                try
                {
                    var info = new FileInfo(path);
                    if (info.Exists)
                    {
                        WriteRaw(FormatLine("INFO", "NATIVE", $"{dll} size={info.Length}"));
                    }
                    else
                    {
                        WriteRaw(FormatLine("WARN", "NATIVE", $"{dll} MISSING (path={path})"));
                    }
                }
                catch (Exception ex)
                {
                    WriteRaw(FormatLine("WARN", "NATIVE", $"{dll} 检查失败: {ex.Message}"));
                }
            }
        }
    }

    public static void WriteSettingsSnapshot(HostSettings s, string settingsPath, string? romPath)
    {
        if (!IsInitialized)
        {
            return;
        }

        Info("SETTINGS", $"path={settingsPath} exists={(SafeFileExists(settingsPath) ? 1 : 0)}");
        string rom = string.IsNullOrWhiteSpace(romPath) ? "<none>" : romPath!;
        Info("SETTINGS", $"rom={rom} exists={(SafeFileExists(romPath) ? 1 : 0)} size={SafeFileSize(romPath)}");
        Info("SETTINGS",
            $"language={s.Language} layout={s.ScreenLayout} swapScreens={(s.SwapScreens ? 1 : 0)} scale={s.WindowScale} " +
            $"fullscreen={(s.Fullscreen ? 1 : 0)} margin={s.MarginWidth} renderScale3D={s.RenderScale3D} " +
            $"filter={(int)s.GraphicsFilter} filterStrength={s.FilterStrength} bottomFilter={(int)s.BottomFilter} " +
            $"bottomFilterStrength={s.BottomFilterStrength} pipCorner={s.PipCorner} pipSize={s.PipSize}({s.GetPipPercent()}%) " +
            $"pipPreferOutside={(s.PipPreferOutside ? 1 : 0)} pipBorderWidthBias={s.PipBorderWidthBias} " +
            $"horizontalSplitBias={s.HorizontalSplitBias} horizontalSmallPosBias={s.HorizontalSmallPosBias}");
        Info("SETTINGS",
            $"ffSpeed={s.GetFastForwardMultiplier()} uiScale={s.UiScale} uiStyle={s.UiStyle} " +
            $"perfOverlay={(s.ShowPerfOverlay ? 1 : 0)} overlayFlags=0x{s.OverlayFlags:X} fps120={(s.Fps120Experimental ? 1 : 0)} " +
            $"volume={s.Volume} muted={(s.Muted ? 1 : 0)} pauseUnfocused={(s.PauseUnfocused ? 1 : 0)} " +
            $"skipLauncher={(s.SkipLauncher ? 1 : 0)} overlayLayoutChars={s.OverlayLayouts?.Length ?? 0}");
    }

    public static void Info(string category, string message) => WriteLine("INFO", category, message);

    public static void Warn(string category, string message) => WriteLine("WARN", category, message);

    public static void Error(string category, string message, Exception? ex = null) =>
        WriteRawLocked(FormatLine("ERROR", category, message) + FormatExceptionChain(ex));

    public static void Fatal(string category, string message, Exception? ex = null) =>
        WriteRawLocked(FormatLine("FATAL", category, message) + FormatExceptionChain(ex));

    internal static void CaptureExternalLine(string category, string line)
    {
        if (line.Length != 0)
        {
            WriteLine("INFO", category, line);
        }
    }

    private static void WriteLine(string level, string category, string message) =>
        WriteRawLocked(FormatLine(level, category, message));

    private static string FormatLine(string level, string category, string message)
    {
        string ts = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
        return $"[{ts}] [{level}] [T{Environment.CurrentManagedThreadId:D2}] [{category}] {message}";
    }

    private static string FormatExceptionChain(Exception? ex)
    {
        if (ex is null)
        {
            return "";
        }

        var sb = new StringBuilder(256);
        int depth = 0;
        for (Exception? cur = ex; cur is not null && depth < MaxExceptionDepth; cur = cur.InnerException, depth++)
        {
            string indent = new(' ', depth * 2);
            sb.AppendLine().Append(indent).Append("-> Exception[").Append(depth).Append("] ").Append(cur.GetType().FullName);
            sb.AppendLine().Append(indent).Append("   Message: ").Append(cur.Message);
            if (!string.IsNullOrWhiteSpace(cur.StackTrace))
            {
                sb.AppendLine().Append(indent).Append("   StackTrace:");
                sb.AppendLine().Append(indent).Append("   ").Append(cur.StackTrace!.Replace("\r\n", "\n").Replace("\n", "\n" + indent + "   "));
            }
        }
        if (ex.InnerException is not null && depth >= MaxExceptionDepth)
        {
            sb.AppendLine().Append("   (InnerException 链超出 ").Append(MaxExceptionDepth).Append(" 层,已截断)");
        }
        return sb.ToString();
    }

    private static void WriteRawLocked(string line)
    {
        lock (s_sync)
        {
            WriteRaw(line);
        }
    }

    // 调用方必须已持有 s_sync。
    private static void WriteRaw(string line)
    {
        if (!s_initialized || s_writer is null)
        {
            return;
        }
        try
        {
            s_writer.WriteLine(line);
            if (line.StartsWith("[", StringComparison.Ordinal) && (line.Contains("[FATAL]", StringComparison.Ordinal) || line.Contains("[ERROR]", StringComparison.Ordinal)))
            {
                s_writer.Flush();
            }
        }
        catch
        {
            // 磁盘满 / 流已关闭：丢弃本行，不向游戏抛异常。
        }
    }

    private static void CleanupOldLogs(string logDir)
    {
        try
        {
            int keepBeforeNew = MaxRetainedLogFiles - 1;
            var files = new DirectoryInfo(logDir).GetFiles("mm2r_*.log");
            if (files.Length <= keepBeforeNew)
            {
                return;
            }
            Array.Sort(files, (a, b) => b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc));
            for (int i = keepBeforeNew; i < files.Length; i++)
            {
                try
                {
                    files[i].Delete();
                }
                catch
                {
                }
            }
        }
        catch
        {
        }
    }

    private static string SafeCurrentDirectory()
    {
        try
        {
            return Environment.CurrentDirectory;
        }
        catch
        {
            return "-";
        }
    }

    private static bool SafeFileExists(string? path)
    {
        try
        {
            return !string.IsNullOrWhiteSpace(path) && File.Exists(path);
        }
        catch
        {
            return false;
        }
    }

    private static long SafeFileSize(string? path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return -1;
            }
            var info = new FileInfo(path!);
            return info.Exists ? info.Length : -1;
        }
        catch
        {
            return -1;
        }
    }
}
