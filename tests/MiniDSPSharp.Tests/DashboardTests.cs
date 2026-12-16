using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using MiniDSPSharp.Core;
using MiniDSPSharp.Desktop;

namespace MiniDSPSharp.Tests;

[Collection("Avalonia UI")]
public class DashboardTests
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    [Fact]
    public async Task MixerShortcutsPreviewAndApplyOnlyTheSelectedDemoBlock()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(DashboardTests));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await session.Dispatch(async () =>
        {
            var model = new StatusViewModel();
            var window = new Window { Content = new StatusView(), DataContext = model, Width = 1080, Height = 760 };
            window.Show();
            await using var monitor = new DeviceMonitor(demoOnly: true).WatchAsync(timeout.Token).GetAsyncEnumerator();

            async Task Refresh()
            {
                Assert.True(await monitor.MoveNextAsync());
                model.Update(monitor.Current);
                window.UpdateLayout();
            }

            void Select(string label, int index = 0)
            {
                var button = window.GetVisualDescendants().OfType<Button>()
                    .Where(b => b.IsEffectivelyVisible && b.Content?.ToString() == label).ElementAt(index);
                Press(button);
            }

            void Press(Button button)
            {
                Assert.True(button.IsEffectivelyEnabled);
                var pt = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
                window.MouseDown(pt, MouseButton.Left);
                window.MouseUp(pt, MouseButton.Left);
                window.UpdateLayout();
            }

            try
            {
                await Refresh();
                var controls = monitor.Current.Controls;
                Assert.True(monitor.Current.IsDemo);
                Assert.Equal(8, window.GetVisualDescendants().OfType<Button>()
                    .Count(b => Avalonia.Automation.AutomationProperties.GetName(b)?.Contains(" to output ") == true));
                var fader = window.GetVisualDescendants().OfType<Slider>().Single(s =>
                    Avalonia.Automation.AutomationProperties.GetName(s) == "Input 2 gain draft");
                fader.Value = -4.5;
                Assert.False(controls.IsBusy);
                Press(window.GetVisualDescendants().OfType<Button>().Single(b =>
                    Avalonia.Automation.AutomationProperties.GetName(b) == "Input 2 gain"));
                Assert.False(controls.IsBusy);
                Select("Apply to demo");
                await Refresh();
                Assert.Equal(new DspSetting.Gain(1, -4.5f), controls.LastSetting(0, typeof(DspSetting.Gain), 1));
                Select("Inputs & Routing");
                Select("PEQ", 1);
                Select("EQ7");
                var bypass = window.GetVisualDescendants().OfType<CheckBox>().Single(b => b.Content?.ToString() == "Bypass");
                bypass.IsChecked = false;
                var gain = window.GetVisualDescendants().OfType<TextBox>().Single(b =>
                    Avalonia.Automation.AutomationProperties.GetName(b) == "Gain (dB)");
                gain.Text = "-6";
                window.UpdateLayout();
                Select("Advanced");
                Assert.False(controls.IsBusy);
                var preview = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text?.Contains("Biquad preview") == true);
                Assert.True(preview.IsEffectivelyVisible);
                Select("Apply to demo");
                await Refresh();
                var band = Assert.IsType<DspSetting.Peq>(controls.LastSetting(0, typeof(DspSetting.Peq), 1, 6));
                Assert.True(band.Enabled);
                Assert.Equal(-6, band.Db);
                Select("Live edits");
                Assert.False(controls.IsBusy);
                Press(bypass);
                Assert.True(controls.IsBusy);
                await Refresh();
                Assert.False(Assert.IsType<DspSetting.Peq>(controls.LastSetting(0, typeof(DspSetting.Peq), 1, 6)).Enabled);
                Select("Live edits");
                Select("Outputs");
                Select("LPF", 3);
                Assert.False(controls.IsBusy);
                Select("Apply to demo");
                await Refresh();
                Assert.IsType<DspSetting.Crossover>(controls.LastSetting(0, typeof(DspSetting.Crossover), 3, 1));
                Select("Inputs & Routing");
                Press(window.GetVisualDescendants().OfType<Button>().Single(b =>
                    Avalonia.Automation.AutomationProperties.GetName(b) == "Input 2 to output 3"));
                Assert.False(controls.IsBusy);
                Select("Apply to demo");
                await Refresh();
                Assert.IsType<DspSetting.Route>(controls.LastSetting(0, typeof(DspSetting.Route), 1, 2));
                return true;
            }
            finally { window.Close(); }
        }, timeout.Token);
    }

    [Fact]
    public async Task DashboardControlsDriveDemoThroughMonitor()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(DashboardTests));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await session.Dispatch(async () =>
        {
            var model = new StatusViewModel();
            var window = new Window { Content = new StatusView(), DataContext = model, Width = 1080, Height = 760 };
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
                    .First(b => b.IsEffectivelyVisible && b.Content?.ToString() == label);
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
                var slider = window.GetVisualDescendants().OfType<Slider>().Single(s => s.Name == "MasterFader");
                slider.SetCurrentValue(Slider.ValueProperty, -48d);
                Assert.False(monitor.Current.Controls.IsBusy);
                Assert.Equal(-48, (await Click(model.ApplyLabel)).Status.VolumeDb);
                var muted = await Click("Mute");
                Assert.True(muted.Status.Muted);
                Assert.All(muted.Levels[2..], level => Assert.Equal(-120, level));
                Assert.All(muted.Levels[..2], level => Assert.True(level > -90));
                Assert.Equal(2, (await Click("USB")).Status.SourceId);
                Assert.Equal(3, (await Click("Config 4")).Status.Preset);
                var final = await Click("Unmute");
                Assert.Equal(new MasterStatus(3, 2, -48, false, null), final.Status);
                Assert.All(final.Levels[2..], level => Assert.InRange(level, -90, -48));
                var navigation = window.GetVisualDescendants().OfType<Button>().Single(b => b.Content?.ToString() == "Signal processing");
                navigation.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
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
                    .Single(b => b.Content?.ToString() == "Refresh");
                download.BringIntoView();
                window.UpdateLayout();
                await Click("Refresh");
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
