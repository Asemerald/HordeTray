using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace HordeTray.Ui;

/// <summary>Borderless window above the clock. Closes when it loses focus or on Escape.</summary>
public sealed class PanelWindow : Window
{
    private const double ScreenMargin = 12;
    private long _hiddenAt;

    public PanelWindow(PanelViewModel viewModel)
    {
        Title = "HordeTray";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        View = new PanelView { DataContext = viewModel };
        Content = View;

        Deactivated += (_, _) => HidePanel();
        SizeChanged += (_, _) => Place();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                HidePanel();
            }
        };
    }

    public PanelView View { get; }

    /// <summary>Opens the panel, or closes it when it is open.</summary>
    public void Toggle()
    {
        // Clicking the tray icon first takes the focus away, which already closed the panel.
        if (IsVisible || Environment.TickCount64 - _hiddenAt < 250)
        {
            HidePanel();
            return;
        }
        ShowPanel();
    }

    public void ShowPanel()
    {
        Theme.Apply(View, Theme.SystemUsesDark);
        MaxHeight = Math.Min(620, SystemParameters.WorkArea.Height - 2 * ScreenMargin);
        Show();
        Place();
        Activate();
    }

    private void HidePanel()
    {
        if (IsVisible)
        {
            _hiddenAt = Environment.TickCount64;
            Hide();
        }
    }

    private void Place()
    {
        Rect area = SystemParameters.WorkArea;
        Left = area.Right - ActualWidth - ScreenMargin;
        Top = area.Bottom - ActualHeight - ScreenMargin;
    }
}
