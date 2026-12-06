using Avalonia;
using System;
using System.Linq;

namespace paradrop;

class Program
{
    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static int Main(string[] args)
    {
        // 无界面自检：dotnet run -- --selftest
        if (args.Any(a => string.Equals(a, "--selftest", StringComparison.OrdinalIgnoreCase)))
            return Diagnostics.SelfTest.Run();

        // 单实例：已有实例在运行时唤醒它的窗口后直接退出
        using var guard = new Services.SingleInstanceGuard();
        if (!guard.IsPrimary)
        {
            Services.SingleInstanceGuard.SignalPrimary();
            return 0;
        }

        App.InstanceGuard = guard;
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return 0;
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .WithInterFont()
            .LogToTrace();

        // Linux/X11 下部分驱动与 XWayland 组合会出现“只有鼠标移动才刷新界面”的问题，
        // 默认改用软件渲染；可用环境变量切回硬件加速。
        if (OperatingSystem.IsLinux())
            builder = builder.With(CreateX11Options());

        return builder;
    }

    private static X11PlatformOptions CreateX11Options()
    {
        var options = new X11PlatformOptions();

        // PARADROP_X11_RENDER = software（默认）| glx | egl
        options.RenderingMode = Environment.GetEnvironmentVariable("PARADROP_X11_RENDER")?.ToLowerInvariant() switch
        {
            "glx" => new[] { X11RenderingMode.Glx, X11RenderingMode.Software },
            "egl" => new[] { X11RenderingMode.Egl, X11RenderingMode.Software },
            _ => new[] { X11RenderingMode.Software },
        };

        // 兜底开关：在 UI 线程上渲染（个别驱动需要）
        if (Environment.GetEnvironmentVariable("PARADROP_X11_UI_RENDER") == "1")
            options.ShouldRenderOnUIThread = true;

        // 兜底开关：XWayland / 远程 X 下 XShm 可能不刷新
        if (Environment.GetEnvironmentVariable("PARADROP_X11_NO_XSHM") == "1")
            options.UseXShmFramebuffer = false;

        return options;
    }
}
