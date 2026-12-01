using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows.Media;

namespace WslDashboard.Models;

/// <summary>Containers of one docker compose project, shown as a group with its own buttons.</summary>
public sealed class ContainerGroup : INotifyPropertyChanged
{
    private string _title = "";
    private string _summary = "";
    private Brush _brush = Brushes.Gray;

    /// <summary>Compose project name; "" for containers started without compose.</summary>
    public required string Name { get; init; }
    public bool HasProject => Name.Length > 0;
    public System.Collections.ObjectModel.ObservableCollection<Item> Items { get; } = [];

    private bool _isOpen;
    private string _origin = "";
    private string _path = "";
    private Brush _originBrush = Brushes.Gray;

    /// <summary>Where the project was started from: "WSL", "Windows" or "" when unknown.</summary>
    public string Origin
    {
        get => _origin;
        set { if (_origin != value) { _origin = value; Changed(nameof(Origin)); Changed(nameof(HasOrigin)); } }
    }

    public bool HasOrigin => _origin.Length > 0;

    /// <summary>Project folder (compose working directory).</summary>
    public string Path
    {
        get => _path;
        set { if (_path != value) { _path = value; Changed(nameof(Path)); } }
    }

    public Brush OriginBrush
    {
        get => _originBrush;
        set { if (!ReferenceEquals(_originBrush, value)) { _originBrush = value; Changed(nameof(OriginBrush)); } }
    }

    /// <summary>Whether the container list of the group is expanded.</summary>
    public bool IsOpen
    {
        get => _isOpen;
        set { if (_isOpen != value) { _isOpen = value; Changed(nameof(IsOpen)); } }
    }

    public string Title
    {
        get => _title;
        set { if (_title != value) { _title = value; Changed(nameof(Title)); } }
    }

    public string Summary
    {
        get => _summary;
        set { if (_summary != value) { _summary = value; Changed(nameof(Summary)); } }
    }

    public Brush Brush
    {
        get => _brush;
        set { if (!ReferenceEquals(_brush, value)) { _brush = value; Changed(nameof(Brush)); } }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
