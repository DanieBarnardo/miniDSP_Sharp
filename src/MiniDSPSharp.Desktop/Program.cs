using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using MiniDSPSharp.Core;

namespace MiniDSPSharp.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args) =>
        AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
}

public sealed class App : Application
{
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = ThemeVariant.Light;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var model = new StatusViewModel();
            using var icon = Avalonia.Platform.AssetLoader.Open(new Uri("avares://MiniDSPSharp.Desktop/Assets/DansMiniDSP.png"));
            var window = new Window
            {
                Title = "Dan's miniDSP",
                Icon = new WindowIcon(icon),
                Width = 1080, Height = 760, MinWidth = 640, MinHeight = 480,
                Content = new StatusView(), DataContext = model
            };
            desktop.MainWindow = window;
            var stop = new CancellationTokenSource();
            window.Closed += (_, _) => stop.Cancel();
            window.Opened += async (_, _) =>
            {
                bool smoke = desktop.Args?.Contains("--smoke-test") == true;
                var monitor = new DeviceMonitor(demoOnly: desktop.Args?.Contains("--demo") == true);
                try
                {
                    await Task.Run(async () =>
                    {
                        int samples = 0;
                        await foreach (var sample in monitor.WatchAsync(stop.Token))
                        {
                            await Dispatcher.UIThread.InvokeAsync(() => model.Update(sample));
                            if (smoke && ++samples == 3) break;
                        }
                    });
                    if (smoke) desktop.Shutdown();
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
