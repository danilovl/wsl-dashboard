using System.Windows;

namespace WslDashboard.Views;

/// <summary>Read-only text viewer: logs of a service, program or container, port details, a config file.</summary>
public partial class LogWindow : Window
{
    private readonly MainWindow _main;
    private readonly Func<Task<string>> _load;
    private readonly bool _scrollToEnd;

    /// <param name="scrollToEnd">True for logs (the newest lines are at the bottom), false for files read from the top.</param>
    public LogWindow(MainWindow main, string title, string command, Func<Task<string>> load, bool scrollToEnd = true)
    {
        InitializeComponent();
        _main = main;
        _load = load;
        _scrollToEnd = scrollToEnd;
        Owner = main;
        Title = title;
        CommandText.Text = "$ " + command;
        RefreshButton.Content = main.LogRefreshText;
        Loaded += async (_, _) => await ReloadAsync();
    }

    public async Task ReloadAsync()
    {
        RefreshButton.IsEnabled = false;
        LogBox.Text = _main.LogLoadingText;
        try
        {
            LogBox.Text = await _load();
        }
        catch (Exception ex)
        {
            LogBox.Text = ex.Message;
        }
        if (_scrollToEnd) LogBox.ScrollToEnd();
        else LogBox.ScrollToHome();
        RefreshButton.IsEnabled = true;
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await ReloadAsync();
}
