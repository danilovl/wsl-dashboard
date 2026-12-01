using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows.Media;

namespace WslDashboard.Models;

public static class Palette
{
    public static readonly Brush Ok = Make("#3FB950");
    public static readonly Brush Bad = Make("#F85149");
    public static readonly Brush Warn = Make("#D29922");
    public static readonly Brush Off = Make("#8B949E");
    public static readonly Brush Wsl = Make("#58A6FF");
    public static readonly Brush Windows = Make("#BC8CFF");

    private static Brush Make(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}
