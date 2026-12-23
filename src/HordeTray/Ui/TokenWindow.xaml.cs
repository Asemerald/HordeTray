using System.Windows;
using HordeTray.Settings;

namespace HordeTray.Ui;

public partial class TokenWindow : Window
{
    private readonly TokenStore _store;
    private readonly Uri _server;

    public TokenWindow(TokenStore store, Uri server)
    {
        (_store, _server) = (store, server);
        InitializeComponent();
        Intro.Text = $"Paste an access token for {server.Authority}. Servers without sign-in do not need one.";
        HttpWarning.Visibility = IsExposed(server) ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>True when a token sent to this server could be read on the network.</summary>
    public static bool IsExposed(Uri server) => server.Scheme == Uri.UriSchemeHttp && !server.IsLoopback;

    private void OnSave(object sender, RoutedEventArgs e) => Try(() => _store.Save(_server, TokenBox.Password));

    private void OnRemove(object sender, RoutedEventArgs e) => Try(_store.Clear);

    private void Try(Action action)
    {
        try
        {
            action();
            DialogResult = true;
        }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
        {
            ErrorText.Text = ex is FormatException ? ex.Message : "The token file cannot be written.";
        }
    }
}
