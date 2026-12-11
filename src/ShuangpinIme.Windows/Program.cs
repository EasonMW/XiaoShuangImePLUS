using Microsoft.Win32;
using ShuangpinIme.Windows.App;
using static ShuangpinIme.Windows.Native.GdiPlus;
using static ShuangpinIme.Windows.Native.Win32;

namespace ShuangpinIme.Windows;

internal static class Program
{
    private const string TsfClsidSubKey = @"CLSID\{966819AA-B83F-4FC4-92AF-F170982A3949}\InProcServer32";

    private static int Main(string[] args)
    {
        using var mutex = new Mutex(true, "Local\\XiaoShuangIme_SingleInstance_Mutex", out bool createdNew);
        if (!createdNew)
        {
            MessageBoxW(0, "小双输入法已在运行，请查看右下角通知栏或按 Ctrl+Alt+P 显示键盘提示。", "小双输入法", MB_OK | MB_ICONINFORMATION);
            return 0;
        }

        SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);

        var startupInput = new GdiplusStartupInput { GdiplusVersion = 1 };
        if (GdiplusStartup(out nuint gdipToken, startupInput, 0) != 0)
            return 1;

        try
        {
            bool useTsf = ResolveUseTsf(args);
            using var app = new ImeHostApp(useTsf);
            return app.Run();
        }
        finally
        {
            GdiplusShutdown(gdipToken);
        }
    }

    private static bool ResolveUseTsf(string[] args)
    {
        if (args.Contains("--hook", StringComparer.OrdinalIgnoreCase))
            return false;
        if (args.Contains("--tsf", StringComparer.OrdinalIgnoreCase))
            return true;

        try
        {
            using var key = Registry.ClassesRoot.OpenSubKey(TsfClsidSubKey);
            return key?.GetValue(null) is string dllPath && File.Exists(dllPath);
        }
        catch
        {
            return false;
        }
    }
}
