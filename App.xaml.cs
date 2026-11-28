using LocalCompanion.Localization;
using LocalCompanion.Services;
using Microsoft.UI.Xaml;

namespace LocalCompanion;

public partial class App : Application
{
    public static Window Window { get; private set; } = null!;

    public static Microsoft.UI.Dispatching.DispatcherQueue DispatcherQueue { get; private set; } = null!;

    public static nint WindowHandle =>
        WinRT.Interop.WindowNative.GetWindowHandle(Window);

    public App()
    {
        RequestedTheme = AppAppearanceService.ResolveApplicationTheme(
            AppSettingsStore.ReadThemeModeForStartup());
        InitializeComponent();

        // 未処理例外はログへ残し、利用者が報告できるようにする（startup.log と同じフォルダー）。
        UnhandledException += (_, e) =>
        {
            StartupLog.Write(e.Exception, "UnhandledException");
            try
            {
                CompanionStartup.Shutdown();
            }
            catch
            {
                /* 終了処理中の例外は無視 */
            }
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
                StartupLog.Write(ex, "AppDomain.UnhandledException");
            try
            {
                CompanionStartup.Shutdown();
            }
            catch
            {
                /* 終了処理中の例外は無視 */
            }
        };
        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            StartupLog.Write(e.Exception, "UnobservedTaskException");
            e.SetObserved();
        };

        AppBootstrap.RegisterShutdown(AppPaths.Current);
        CompanionStartup.EnsureProcessExitHook();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        if (!SingleInstanceGate.TryEnter())
        {
            // 2 つ目は起動せず終了（ポート競合・二重 llama を避ける）。無言だと「起動しない」と誤認しやすい。
            SingleInstanceGate.NotifyAlreadyRunning();
            Environment.Exit(0);
            return;
        }

        AppServices.Configure();
        AppServices.Get<McpDoorService>().Apply(AppServices.Get<AppSettingsStore>().Load().McpEnabled);
        AppServices.Get<RemoteDoorService>().Apply(AppServices.Get<RemoteAccessSettingsStore>().Load());
        WinUiLanguageBridge.ApplyFromLocalization();
        LocalizationService.Instance.Changed += (_, _) => WinUiLanguageBridge.ApplyFromLocalization();
        AppServices.Get<AppAppearanceService>().ReloadFromStore();
        Window = new MainWindow();
        DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        Window.Activate();
    }
}
