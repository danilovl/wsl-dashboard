using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WslDashboard.Views;

/// <summary>
/// "WslDashboard.exe --screenshots &lt;folder&gt;": fills the window with demo data and saves every section
/// as its own PNG (full height, not limited by the window), then exits. Used for the README pictures.
/// Nothing is read from WSL and no setting is saved in this mode.
/// </summary>
public partial class MainWindow
{
    /// <summary>Target folder when the app runs in screenshot mode; null in normal use.</summary>
    public static string? ScreenshotDir { get; set; }

    private static readonly Brush ShotBackground = MakeBrush("#FF202020");

    /// <summary>The window is kept off-screen: it is only a rendering surface here.</summary>
    private void PrepareScreenshotWindow()
    {
        Width = 1500;
        Height = 1000;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -6000;
        Top = 0;
        ShowInTaskbar = false;
        ShowActivated = false;
    }

    private async Task SaveScreenshotsAsync(string dir)
    {
        Directory.CreateDirectory(dir);
        await ShowDemoAsync(english: true);

        foreach (var group in ContainerGroups.Take(2)) group.IsOpen = true;
        await SettleAsync();

        // The window as the user sees it: header, side menu and the overview page.
        if (Content is FrameworkElement window) SaveParts(dir, "00-window.png", null, window);

        // Every page at its full height, with the side menu next to it.
        var number = 1;
        foreach (var item in NavItems.Where(n => n.IsAvailable).ToList())
        {
            SelectedNav = item;
            await SettleAsync();
            var parts = _pages.First(p => p.Key == item.Key).Parts;
            SaveParts(dir, $"{number++:00}-{item.Key}.png", NavList, [PageTitleText, .. parts]);

            // The nginx graph with one domain isolated (what a click on a domain does).
            if (item.Key == "nginx" && _sites.FirstOrDefault(s => s.Names.Contains("shop.local") && s.Root.Length > 0) is { } shop)
            {
                _focusedSite = SiteKey(shop);
                RoutesFocused = true;
                DrawRoutes();
                await SettleAsync();
                SaveParts(dir, "20-nginx-one-domain.png", null, RoutesBody);
                _focusedSite = null;
                RoutesFocused = false;
                DrawRoutes();
            }
        }

        // One long picture with all pages one under another (their old headers serve as captions).
        var children = ContentPanel.Children.OfType<FrameworkElement>().ToList();
        var headers = children.OfType<Button>().Where(b => b.Tag is FrameworkElement).ToList();
        foreach (var page in _pages.Where(p => _available.GetValueOrDefault(p.Key)))
            foreach (var part in page.Parts) part.Visibility = Visibility.Visible;
        foreach (var header in headers.Where(h => ((FrameworkElement)h.Tag).IsVisible)) header.Visibility = Visibility.Visible;
        await SettleAsync();
        SaveParts(dir, "23-all-pages.png", null, children.ToArray());
        foreach (var header in headers) header.Visibility = Visibility.Collapsed;
        SelectedNav = NavItems[0];
        ApplyNavigation(scrollToTop: true);

        await SaveSettingsShotAsync(dir);
        await SaveLogShotAsync(dir);
    }

    /// <summary>Switches the language without saving it and loads the demo data.</summary>
    private async Task ShowDemoAsync(bool english)
    {
        L.SetEnglish(english);
        ResetHeaders();
        // Header controls show demo values too; Set() changes the property without saving any setting.
        if (!Distros.Contains(Demo.Distro)) Distros.Add(Demo.Distro);
        Set(Demo.Distro, nameof(SelectedDistro));
        Set(english ? "EN" : "RU", nameof(SelectedLanguage));
        StartScriptHint = "sh bin/start-server.sh";
        StopScriptHint = "sh bin/stop-server.sh";
        if (!DemoMode) DemoMode = true;
        await RefreshAsync();
        await SettleAsync();
    }

    /// <summary>Lets bindings, layout and rendering finish before a picture is taken.</summary>
    private async Task SettleAsync()
    {
        UpdateLayout();
        await Task.Delay(600);
        UpdateLayout();
    }

    private async Task SaveSettingsShotAsync(string dir)
    {
        // Made-up values instead of the real .wslconfig and script paths.
        LoadWslConfigFields();
        CfgStartScript = "bin/start-server.sh";
        CfgStopScript = "bin/stop-server.sh";
        CfgRefreshSeconds = "5";
        CfgAutoStart = true;
        CfgStatus = "";
        WslCfgCurrent = "";
        foreach (var option in WslOptions)
            option.Value = option.Key switch
            {
                "memory" => "16GB",
                "processors" => "8",
                "swap" => "8GB",
                "networkingMode" => "mirrored",
                "dnsTunneling" => "true",
                "autoMemoryReclaim" => "gradual",
                "sparseVhd" => "true",
                _ => "",
            };

        var dialog = new SettingsWindow(this)
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -6000,
            Top = 1100,
            ShowInTaskbar = false,
            ShowActivated = false,
        };
        dialog.Show();
        await Task.Delay(900);
        if (dialog.Content is FrameworkElement content) SaveParts(dir, "21-settings.png", null, content);
        dialog.Close();
    }

    /// <summary>The log viewer with made-up text.</summary>
    private async Task SaveLogShotAsync(string dir)
    {
        var viewer = new LogWindow(this, "shop-messenger-async", "supervisorctl tail -12000 shop-messenger-async stderr",
            () => Task.FromResult(Demo.LogText("shop-messenger-async")))
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -6000,
            Top = 1100,
            Width = 1100,
            Height = 560,
            ShowInTaskbar = false,
            ShowActivated = false,
        };
        viewer.Show();
        await Task.Delay(900);
        if (viewer.Content is FrameworkElement content) SaveParts(dir, "22-logs.png", null, content);
        viewer.Close();
    }

    /// <summary>
    /// Draws the given elements one under another (at their full size) and saves the picture.
    /// <paramref name="left"/>, when given, is drawn as a column on the left (the side menu).
    /// </summary>
    private static void SaveParts(string dir, string file, FrameworkElement? left, params FrameworkElement[] parts)
    {
        const double pad = 20;
        const double scale = 1.5; // sharper text in the README

        var visible = parts.Where(p => p.IsVisible && p.ActualWidth > 0 && p.ActualHeight > 0).ToList();
        if (visible.Count == 0) return;

        var offset = left == null ? 0 : left.ActualWidth + 16;
        var width = offset + visible.Max(p => p.ActualWidth) + pad * 2;
        var height = Math.Max(left?.ActualHeight ?? 0, visible.Sum(p => p.ActualHeight + Math.Max(0, p.Margin.Top) + p.Margin.Bottom)) + pad * 2;

        static VisualBrush Picture(FrameworkElement element) =>
            new(element) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top };

        var drawing = new DrawingVisual();
        using (var dc = drawing.RenderOpen())
        {
            dc.DrawRectangle(ShotBackground, null, new Rect(0, 0, width, height));
            if (left != null) dc.DrawRectangle(Picture(left), null, new Rect(pad, pad, left.ActualWidth, left.ActualHeight));

            var y = pad;
            foreach (var part in visible)
            {
                y += Math.Max(0, part.Margin.Top);
                dc.DrawRectangle(Picture(part), null, new Rect(pad + offset, y, part.ActualWidth, part.ActualHeight));
                y += part.ActualHeight + part.Margin.Bottom;
            }
        }

        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(width * scale), (int)Math.Ceiling(height * scale),
            96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(drawing);

        // The original goes to "origin"; the README uses a copy that is at most ReadmeWidth pixels wide.
        Directory.CreateDirectory(Path.Combine(dir, "origin"));
        SavePng(bitmap, Path.Combine(dir, "origin", file));
        SavePng(Shrink(bitmap, ReadmeWidth), Path.Combine(dir, file));
    }

    /// <summary>Width of the pictures embedded in the README, in pixels.</summary>
    private const int ReadmeWidth = 1000;

    private static BitmapSource Shrink(BitmapSource source, int maxWidth)
    {
        if (source.PixelWidth <= maxWidth) return source;
        var height = (int)Math.Round(source.PixelHeight * (double)maxWidth / source.PixelWidth);

        var drawing = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(drawing, BitmapScalingMode.HighQuality);
        using (var dc = drawing.RenderOpen())
            dc.DrawImage(source, new Rect(0, 0, maxWidth, height));

        var small = new RenderTargetBitmap(maxWidth, height, 96, 96, PixelFormats.Pbgra32);
        small.Render(drawing);
        return small;
    }

    private static void SavePng(BitmapSource bitmap, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
