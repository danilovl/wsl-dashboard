using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WslDashboard.Views;

/// <summary>
/// Side menu navigation: one page per area instead of one long scrolling page.
/// The markup still lists every area inside <c>ContentPanel</c>; a page is the set of elements
/// shown while its menu item is selected, everything else is collapsed.
/// </summary>
public partial class MainWindow
{
    private sealed record Page(string Key, Func<string> MenuTitle, Func<string> Title, FrameworkElement[] Parts);

    private readonly List<Page> _pages = [];
    /// <summary>Areas that currently have data; a page without data disappears from the menu.</summary>
    private readonly Dictionary<string, bool> _available = new();
    /// <summary>Colour and short text per area, filled by the summary and shown in the menu.</summary>
    private readonly Dictionary<string, (Brush Brush, string Badge)> _areaStatus = new();
    private readonly Dictionary<FrameworkElement, string> _keyByBody = new();

    public ObservableCollection<NavItem> NavItems { get; } = [];

    public NavItem? SelectedNav
    {
        get => Get<NavItem?>(null);
        set { if (value != null && Set(value)) ApplyNavigation(scrollToTop: true); }
    }

    public string PageTitle { get => Get(""); set => Set(value); }

    private void InitNavigation()
    {
        var children = ContentPanel.Children.OfType<FrameworkElement>().ToList();
        // Every button directly inside the panel is an old section header; its body is the next element.
        // (The Tag binding that links them is not resolved yet while the window is being constructed.)
        var headers = children.OfType<Button>().ToList();

        // Section headers were the old way to open an area; the menu replaces them, bodies stay open.
        foreach (var header in headers)
        {
            header.Visibility = Visibility.Collapsed;
            var body = children[children.IndexOf(header) + 1];
            body.LayoutTransform = null;
            body.Opacity = 1;
            body.Margin = new Thickness(0);
        }

        // Everything between the top cards and the first header is the services block;
        // its own caption is dropped because the page already has a title.
        var services = children.Skip(2).Take(children.IndexOf(headers[0]) - 2).ToArray();
        children[1].Visibility = Visibility.Collapsed;

        void Add(string key, Func<string> menu, Func<string> title, params FrameworkElement[] parts)
        {
            _pages.Add(new Page(key, menu, title, parts));
            foreach (var part in parts) _keyByBody[part] = key;
            NavItems.Add(new NavItem { Key = key });
        }

        Add("overview", () => T("Обзор", "Overview"), () => T("Обзор", "Overview"), children[0]);
        Add("services", () => T("Сервисы", "Services"), () => T("Сервисы", "Services"), services);
        Add("nginx", () => "Nginx", () => RoutesHeader, RoutesBody);
        Add("supervisor", () => "Supervisor", () => ProgramsHeader, ProgramsBody);
        Add("docker", () => "Docker", () => ContainersHeader, ContainersBody);
        Add("databases", () => T("Базы данных", "Databases"), () => DatabasesHeader, DatabasesBody);
        Add("projects", () => T("Проекты", "Projects"), () => ProjectsHeader, ProjectsBody);
        Add("cron", () => "Cron", () => CronHeader, CronBody);
        Add("processes", () => T("Процессы", "Processes"), () => ProcessesHeader, ProcessesBody);
        Add("disk", () => T("Место на диске", "Disk space"), () => DiskUsageHeader, DiskUsageBody);
        Add("packages", () => T("Пакеты", "Packages"), () => PackagesHeader, PackagesBody);
        Add("ports", () => T("Порты", "Ports"), () => PortsHeader, PortsBody);
        Add("other", () => T("Прочие сервисы", "Other services"), () => OtherHeader, OtherBody);

        foreach (var key in new[] { "overview", "services", "supervisor", "docker", "other" }) _available[key] = true;
        RefreshNavigation();
        SelectedNav = NavItems[0];
    }

    /// <summary>Marks an area as having data or not; called wherever a section used to be shown or hidden.</summary>
    private void SetSection(FrameworkElement header, FrameworkElement body, bool visible)
    {
        if (!_keyByBody.TryGetValue(body, out var key)) return;
        if (_available.GetValueOrDefault(key) == visible) return;
        _available[key] = visible;
        RefreshNavigation();
    }

    /// <summary>Updates menu texts, colours and counters; leaves a page that lost its data.</summary>
    private void RefreshNavigation()
    {
        if (_pages.Count == 0) return;
        foreach (var item in NavItems)
        {
            var page = _pages.First(p => p.Key == item.Key);
            item.Title = page.MenuTitle();
            var (brush, badge) = _areaStatus.GetValueOrDefault(item.Key, (Palette.Off, ""));
            // An area whose data could not be processed is marked, so stale numbers are not taken for fresh ones.
            // It also stays in the menu even if it never got any data: its page is where the error is explained.
            var broken = AreaError(item.Key) != null;
            item.IsAvailable = _available.GetValueOrDefault(item.Key) || broken;
            item.Brush = broken ? Palette.Warn : brush;
            item.Badge = broken ? "!" : badge;
        }

        if (SelectedNav is { IsAvailable: false }) SelectedNav = NavItems[0];
        else ApplyNavigation(scrollToTop: false);
    }

    private void ApplyNavigation(bool scrollToTop)
    {
        if (SelectedNav is not { } selected) return;
        foreach (var page in _pages)
            foreach (var part in page.Parts)
            {
                // Empty optional captions inside the services block keep their own visibility rules.
                var show = page.Key == selected.Key ? Visibility.Visible : Visibility.Collapsed;
                if (part.Visibility != show) part.Visibility = show;
            }

        PageTitle = _pages.First(p => p.Key == selected.Key).Title();
        PageError = AreaError(selected.Key) is { } error
            ? T("Данные этой страницы не удалось обработать, показано последнее удачное состояние. Ошибка: ",
                "The data of this page could not be processed; the last good state is shown. Error: ") + error
            : "";
        if (scrollToTop) ContentScroll.ScrollToTop();
    }

    /// <summary>Error shown on the open page when its area failed at the last refresh ("" when fine).</summary>
    public string PageError { get => Get(""); set => Set(value); }

    /// <summary>Processing error of a page, or null. The nginx page also covers its certificates part.</summary>
    private string? AreaError(string key) =>
        _areaErrors.GetValueOrDefault(key)
        ?? (key == "nginx" ? _areaErrors.GetValueOrDefault("nginx-certs") : null)
        ?? (key == "overview" ? _areaErrors.GetValueOrDefault("summary") : null);

    /// <summary>A line of the summary card was clicked: open the page of that area.</summary>
    private void SummaryRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: Item { Kind: var key } } && NavItems.FirstOrDefault(n => n.Key == key) is { IsAvailable: true } target)
            SelectedNav = target;
    }
}
