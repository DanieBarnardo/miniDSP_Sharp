using Avalonia.Controls;

namespace MiniDSPSharp.Desktop;

public partial class StatusView : UserControl
{
    private StatusViewModel? model;
    private Action? toggleDemo;
    public event Action? ToggleDemo
    {
        add { toggleDemo += value; SwitchDemo.IsVisible = true; }
        remove { toggleDemo -= value; SwitchDemo.IsVisible = toggleDemo != null; }
    }

    public StatusView()
    {
        InitializeComponent();
        SwitchDemo.Click += (_, _) =>
        {
            if (model?.Snapshot is { IsDemo: true, Controls.IsBusy: false } && Editor.CanSwitchDemo)
                toggleDemo?.Invoke();
        };
        Editor.DigitalVisibilityChanged += hidden => SourcePanel.IsVisible = !hidden;
        Editor.OfflineChanged += offline => DevicePanel.IsEnabled = !offline;
        DataContextChanged += (_, _) =>
        {
            if (model != null) model.Sampled -= Editor.Update;
            model = DataContext as StatusViewModel;
            if (model == null) return;
            model.Sampled += Editor.Update;
            if (model.Snapshot != null) Editor.Update(model.Snapshot);
        };
    }
}
