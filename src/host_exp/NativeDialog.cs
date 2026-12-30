using System.Runtime.InteropServices;

namespace MetalMax2R;

/// <summary>
/// 进程级错误提示框(win32 <c>MessageBoxW</c>),用于把“双击没反应”的静默退出变成可反馈的提示。
/// </summary>
internal static class NativeDialog
{
    private const uint MbOk = 0x00000000;
    private const uint MbIconError = 0x00000010;
    private const uint MbSetForeground = 0x00010000;
    private const uint MbTopmost = 0x00040000;

    [DllImport("user32.dll", EntryPoint = "MessageBoxW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int MessageBoxW(nint hWnd, string text, string caption, uint type);

    /// <summary>
    /// 是否允许弹窗。非 Windows 平台默认关闭；也可用环境变量
    /// <c>MM2R_NO_DIALOG=1</c> 强制关闭(便于自动化/录屏脚本)。
    /// </summary>
    public static bool IsEnabled { get; set; } = OperatingSystem.IsWindows();

    public static void ShowError(string caption, string text)
    {
        if (!IsEnabled || IsSuppressedByEnvironment())
            return;

        try
        {
            MessageBoxW(0, text, caption, MbOk | MbIconError | MbSetForeground | MbTopmost);
        }
        catch (Exception)
        {
            // 弹窗失败只丢提示,不影响日志与退出流程。
        }
    }

    private static bool IsSuppressedByEnvironment()
    {
        try
        {
            string? value = Environment.GetEnvironmentVariable("MM2R_NO_DIALOG");
            return value is not null && (value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception)
        {
            return false;
        }
    }
}
