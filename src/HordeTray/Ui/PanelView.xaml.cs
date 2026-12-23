using System.Windows;
using System.Windows.Controls;

namespace HordeTray.Ui;

/// <summary>The content of the panel, independent of the window that hosts it.</summary>
public partial class PanelView : UserControl
{
    public PanelView()
    {
        InitializeComponent();
        RefreshButton.Click += (_, _) => RefreshRequested?.Invoke();
        SettingsButton.Click += (_, _) => SettingsRequested?.Invoke();
    }

    public event Action? RefreshRequested;
    public event Action? SettingsRequested;
    public event Action<string>? JobRequested;

    private void OnJobClick(object sender, RoutedEventArgs e) =>
        JobRequested?.Invoke(((JobRow)((FrameworkElement)sender).DataContext).Id);
}
