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
            var view = new StatusView();
            bool ten = desktop.Args?.Contains("--demo-10x10") == true;
            bool demoOnly = ten || desktop.Args?.Contains("--demo") == true;
            bool smoke = desktop.Args?.Contains("--smoke-test") == true;
            if (smoke) view.Editor.PersistDemo = false;
            var stop = new CancellationTokenSource();
            CancellationTokenSource? session = null;
            if (demoOnly)
                view.ToggleDemo += () =>
                {
                    ten = !ten;
                    session?.Cancel();
                };
            using var icon = Avalonia.Platform.AssetLoader.Open(new Uri("avares://MiniDSPSharp.Desktop/Assets/DansMiniDSP.png"));
            var window = new Window
            {
                Title = "Dan's miniDSP",
                Icon = new WindowIcon(icon),
                Width = 1080, Height = 760, MinWidth = 640, MinHeight = 480,
                Content = view, DataContext = model
            };
            desktop.MainWindow = window;
            window.Closed += (_, _) => stop.Cancel();
            window.Opened += async (_, _) =>
            {
                while (!stop.IsCancellationRequested)
                {
                    using var current = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                    session = current;
                    var monitor = new DeviceMonitor(demoOnly: demoOnly, demo10x10: ten);
                    try
                    {
                        await Task.Run(async () =>
                        {
                            int samples = 0;
                            await foreach (var sample in monitor.WatchAsync(current.Token))
                            {
                                await Dispatcher.UIThread.InvokeAsync(() =>
                                {
                                    if (!current.IsCancellationRequested) model.Update(sample);
                                });
                                if (smoke && demoOnly && (!sample.IsDemo || sample.Device.Is10x10Hd != ten ||
                                    sample.Controls.Configuration?.Count != sample.Device.Profile.Blocks))
                                    throw new InvalidOperationException("Unexpected simulator profile or incomplete preset.");
                                if (smoke && ++samples == 3) break;
                            }
                        });
                        if (smoke) desktop.Shutdown();
                        break;
                    }
                    catch (OperationCanceledException) when (current.IsCancellationRequested) { }
                    finally { session = null; }
                }
            };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
