using Avalonia.Controls;

namespace MiniDSPSharp.Desktop;

public partial class StatusView : UserControl
{
    private StatusViewModel? model;
    public StatusView()
    {
        InitializeComponent();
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
