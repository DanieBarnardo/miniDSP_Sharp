using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using MiniDSPSharp.Core;
using MiniDSPSharp.Desktop;

namespace MiniDSPSharp.Tests;

public class DashboardTests
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions());

    [Fact]
    public async Task DashboardControlsDriveDemoThroughMonitor()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(DashboardTests));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await session.Dispatch(async () =>
        {
            var model = new StatusViewModel();
            var window = new Window { Content = new StatusView(), DataContext = model, Width = 660, Height = 750 };
            window.Show();
            await using var monitor = new DeviceMonitor(() => []).WatchAsync(timeout.Token).GetAsyncEnumerator();

            async Task<DeviceSnapshot> Refresh()
            {
                Assert.True(await monitor.MoveNextAsync());
                model.Update(monitor.Current);
                window.UpdateLayout();
                return monitor.Current;
            }

            async Task<DeviceSnapshot> Click(string label)
            {
                var button = window.GetVisualDescendants().OfType<Button>()
                    .Single(b => b.Content?.ToString() == label);
                Assert.True(button.IsEffectivelyEnabled);
                var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
                Assert.True(monitor.Current.Controls.IsBusy, label);
                return await Refresh();
            }

            try
            {
                Assert.True((await Refresh()).IsDemo);
                Assert.Equal(-39, (await Click("+")).Status.VolumeDb);
                Assert.Equal(-39.5f, (await Click("−")).Status.VolumeDb);
                var slider = window.GetVisualDescendants().OfType<Slider>().Single();
                slider.SetCurrentValue(Slider.ValueProperty, -48d);
                Assert.False(monitor.Current.Controls.IsBusy);
                Assert.Equal(-48, (await Click(model.ApplyLabel)).Status.VolumeDb);
                var muted = await Click("Mute");
                Assert.True(muted.Status.Muted);
                Assert.All(muted.Levels[2..], level => Assert.Equal(-120, level));
                Assert.All(muted.Levels[..2], level => Assert.True(level > -90));
                Assert.Equal(2, (await Click("USB")).Status.SourceId);
                Assert.Equal(3, (await Click("Preset 4")).Status.Preset);
                var final = await Click("Unmute");
                Assert.Equal(new MasterStatus(3, 2, -48, false, null), final.Status);
                Assert.All(final.Levels[2..], level => Assert.InRange(level, -90, -48));
                window.GetVisualDescendants().OfType<TabControl>().Single().SelectedIndex = 1;
                window.UpdateLayout();
                var editor = window.GetVisualDescendants().OfType<DspEditor>().Single();
                var selector = editor.GetVisualDescendants().OfType<ComboBox>().First();
                for (int i = 0; i < 9; i++)
                {
                    selector.SelectedIndex = i;
                    window.UpdateLayout();
                    var toggle = editor.GetVisualDescendants().OfType<CheckBox>().FirstOrDefault();
                    if (toggle != null) toggle.IsChecked = true;
                    var field = editor.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.FindAncestorOfType<ComboBox>() == null);
                    if (i == 0) field!.Text = "-3";
                    if (i == 3) field!.Text = "1.25";
                    if (i == 8) field!.Text = "1 0 0 0 0 0 0";
                    window.UpdateLayout();
                    var button = editor.GetVisualDescendants().OfType<Button>()
                        .Single(b => b.Content?.ToString() == "Apply to demo");
                    button.BringIntoView();
                    window.UpdateLayout();
                    await Click("Apply to demo");
                    Assert.Null(monitor.Current.Controls.Error);
                }
                var controls = monitor.Current.Controls;
                Assert.Equal(new DspSetting.Gain(0, -3), controls.LastSetting(3, typeof(DspSetting.Gain), 0));
                Assert.Equal(new DspSetting.Delay(0, 1.25), controls.LastSetting(3, typeof(DspSetting.Delay), 0));
                Assert.Equal(7, Assert.IsType<DspSetting.Fir>(controls.LastSetting(3, typeof(DspSetting.Fir), 0)).Taps.Length);
                var tapField = editor.GetVisualDescendants().OfType<TextBox>()
                    .Single(t => t.FindAncestorOfType<ComboBox>() == null);
                tapField.Text = "1 0 0 0 0 0";
                var download = editor.GetVisualDescendants().OfType<Button>()
                    .Single(b => b.Content?.ToString() == "Download active preset");
                download.BringIntoView();
                window.UpdateLayout();
                await Click("Download active preset");
                Assert.Equal(104, controls.Configuration!.Count);
                var reloaded = editor.GetVisualDescendants().OfType<TextBox>()
                    .Single(t => t.FindAncestorOfType<ComboBox>() == null);
                Assert.Equal("1 0 0 0 0 0 0", reloaded.Text);
                return true;
            }
            finally { window.Close(); }
        }, timeout.Token);
    }
}
