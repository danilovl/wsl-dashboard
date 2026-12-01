using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows.Media;

namespace WslDashboard.Models;

/// <summary>An entry of the side menu: page title, status colour and a short counter.</summary>
public sealed class NavItem : INotifyPropertyChanged
{
    private string _title = "";
    private string _badge = "";
    private bool _isAvailable;
    private Brush _brush = Brushes.Gray;

    public required string Key { get; init; }

    public string Title
    {
        get => _title;
        set { if (_title != value) { _title = value; Changed(nameof(Title)); } }
    }

    public string Badge
    {
        get => _badge;
        set { if (_badge != value) { _badge = value; Changed(nameof(Badge)); } }
    }

    /// <summary>False while the area has no data (for example nginx is not installed): the entry is hidden.</summary>
    public bool IsAvailable
    {
        get => _isAvailable;
        set { if (_isAvailable != value) { _isAvailable = value; Changed(nameof(IsAvailable)); } }
    }

    public Brush Brush
    {
        get => _brush;
        set { if (!ReferenceEquals(_brush, value)) { _brush = value; Changed(nameof(Brush)); } }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
