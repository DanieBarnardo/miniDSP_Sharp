using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using MiniDSPSharp.Core;
using MiniDSPSharp.Desktop;

namespace MiniDSPSharp.Tests;

[Collection("Avalonia UI")]
public class TenDashboardTests
{
    [Fact]
    public async Task TenChannelMixerRoutesAndEditsLastDigitalOutputAndSwitchesBack()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(DashboardTests));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await session.Dispatch(async () =>
        {
            var model = new StatusViewModel();
            var view = new StatusView();
            var window = new Window { Content = view, DataContext = model, Width = 1080, Height = 760 };
            window.Show();
            await using var ten = new DeviceMonitor(demo10x10: true).WatchAsync(timeout.Token).GetAsyncEnumerator();
            async Task Refresh()
            {
                Assert.True(await ten.MoveNextAsync());
                model.Update(ten.Current);
                window.UpdateLayout();
                Assert.Null(ten.Current.Controls.Error);
            }

            IEnumerable<T> Visible<T>() where T : Control =>
                view.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);
            IEnumerable<Button> Buttons(string label) => Visible<Button>().Where(b => b.Content?.ToString() == label);
            void Click(Button button)
            {
                Assert.True(button.IsEffectivelyEnabled);
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
            }
            void Select(string label) => Click(Buttons(label).Single());
            try
            {
                await Refresh();
                var controls = ten.Current.Controls;
                Assert.Contains("48 kHz", model.Firmware);
                var hide = Visible<CheckBox>().Single(c => c.Content?.ToString() == "Hide digital channels");
                void Hide(bool value)
                {
                    hide.IsChecked = value;
                    window.UpdateLayout();
                }
                Assert.True(hide.IsChecked);
                Assert.Equal(8, Buttons("PEQ").Count());
                Assert.Empty(Buttons("Toslink"));
                Select("Outputs");
                Assert.Equal(8, Buttons("PEQ").Count());
                Click(Buttons("PEQ").First());
                Visible<CheckBox>().Single(b => b.Content?.ToString() == "Bypass").IsChecked = false;
                Visible<TextBox>().Single(t => AutomationProperties.GetName(t) == "Gain (dB)").Text = "-4";
                Hide(false);
                Hide(true);
                Select("Apply to demo");
                await Refresh();
                Assert.Equal(-4, Assert.IsType<DspSetting.Peq>(controls.LastSetting(0, typeof(DspSetting.Peq), 10, 0)).Db);
                Assert.Null(controls.LastSetting(0, typeof(DspSetting.Peq), 8, 0));
                Assert.Empty(Buttons("Try 2x4 HD"));
                bool switched = false;
                view.ToggleDemo += () => switched = true;
                Select("Routing");
                var routes = Visible<Button>().Where(b => AutomationProperties.GetName(b)?.Contains(" to output ") == true);
                Assert.Equal(64, routes.Count());
                Hide(false);
                Assert.Single(Buttons("Toslink"));
                Assert.Equal(100, routes.Count());
                Click(routes.Single(b => AutomationProperties.GetName(b) == "Input 10 to output 9"));
                Assert.DoesNotContain(Visible<TextBlock>(), b => b.Text?.Contains("Mix gain") == true);
                Visible<CheckBox>().Single(b => b.Content?.ToString() == "Route input to output").IsChecked = true;
                Select("Apply to demo");
                await Refresh();
                Assert.Equal(new DspSetting.Route(9, 8, 0, true), controls.LastSetting(0, typeof(DspSetting.Route), 9, 8));
                Select("Outputs");
                Assert.Equal(10, Buttons("PEQ").Count());
                Assert.Empty(Buttons("Comp"));
                Assert.Empty(Buttons("FIR"));
                Click(Buttons("Delay").Last());
                Assert.Contains(Visible<TextBlock>(), t => t.Text?.Contains("0 to 8") == true);
                Select("Outputs");
                Click(Buttons("PEQ").ElementAt(9));
                Assert.Empty(Buttons("EQ7"));
                Select("EQ6");
                Visible<CheckBox>().Single(b => b.Content?.ToString() == "Bypass").IsChecked = false;
                Visible<TextBox>().Single(t => AutomationProperties.GetName(t) == "Gain (dB)").Text = "-6";
                window.UpdateLayout();
                Select("Advanced");
                Assert.Contains(Visible<TextBlock>(), t => t.Text?.Contains("Biquad preview") == true);
                Select("Apply to demo");
                await Refresh();
                var band = Assert.IsType<DspSetting.Peq>(controls.LastSetting(0, typeof(DspSetting.Peq), 19, 5));
                Assert.True(band.Enabled);
                Assert.Equal(-6, band.Db);
                Hide(true);
                Assert.Empty(Buttons("Toslink"));
                Assert.Equal(8, Buttons("PEQ").Count());
                Select("Routing");
                Hide(false);
                Assert.Equal("On", routes.Single(b => AutomationProperties.GetName(b) == "Input 10 to output 9").Content);
                Hide(true);
                Assert.False(controls.IsBusy);
                Select("Try 2x4 HD");
                Assert.True(switched);
                await using var two = new DeviceMonitor(demoOnly: true).WatchAsync(timeout.Token).GetAsyncEnumerator();
                Assert.True(await two.MoveNextAsync());
                model.Update(two.Current);
                window.UpdateLayout();
                Assert.Single(Buttons("Toslink"));
                Assert.False(hide.IsVisible);
                Assert.Equal(2, Buttons("PEQ").Count());
                Select("Outputs");
                Assert.Equal(4, Buttons("FIR").Count());
                Click(Buttons("PEQ").Last());
                Select("EQ10");
                model.Update(ten.Current with { IsDemo = false, Device = new(new(1, 0, 1), 51) });
                window.UpdateLayout();
                Assert.False(model.CanEdit);
                Assert.Equal("USB read-only", model.Mode);
                Assert.Empty(Buttons("Upload to Device"));
                Assert.Empty(Buttons("Apply to demo"));
                Assert.Contains(Visible<TextBlock>(), t => t.Text?.Contains("USB is read-only") == true);
                return true;
            }
            finally { window.Close(); }
        }, timeout.Token);
    }
}
