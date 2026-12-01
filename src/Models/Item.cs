using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows.Media;

namespace WslDashboard.Models;

/// <summary>Dashboard row: a service, a supervisor program or a docker container.</summary>
public sealed class Item : INotifyPropertyChanged
{
    private string _state = "";
    private string _info = "";
    private Brush _brush = Brushes.Gray;

    public required string Name { get; init; }
    public required string Kind { get; init; } // service | supervisor | container
    /// <summary>Docker compose project of a container ("" when started without compose).</summary>
    public string Group { get; init; } = "";
    public bool HasGroup => Group.Length > 0;
    /// <summary>Folder the compose project was started from (a WSL path or a Windows path).</summary>
    public string WorkDir { get; init; } = "";

    private string _version = "";

    private string _note = "";

    /// <summary>Warning shown under a package version: pending update or end of support ("" when fine).</summary>
    public string Note
    {
        get => _note;
        set { if (_note != value) { _note = value; Changed(nameof(Note)); Changed(nameof(HasNote)); } }
    }

    public bool HasNote => _note.Length > 0;

    /// <summary>Version of the package behind a service, shown next to its name ("" when unknown).</summary>
    public string Version
    {
        get => _version;
        set { if (_version != value) { _version = value; Changed(nameof(Version)); } }
    }

    public string State
    {
        get => _state;
        set { if (_state != value) { _state = value; Changed(nameof(State)); } }
    }

    public string Info
    {
        get => _info;
        set { if (_info != value) { _info = value; Changed(nameof(Info)); } }
    }

    public Brush Brush
    {
        get => _brush;
        set { if (!ReferenceEquals(_brush, value)) { _brush = value; Changed(nameof(Brush)); Changed(nameof(IsFailed)); } }
    }

    private string _flags = "";

    /// <summary>
    /// Space-separated words that switch row buttons on and off. Projects use "errors" (there are log errors
    /// to look at), "unread" (some of them are new since the user marked them as read) and "ignored".
    /// </summary>
    public string Flags
    {
        get => _flags;
        set
        {
            if (_flags == value) return;
            _flags = value;
            foreach (var name in new[] { nameof(Flags), nameof(HasErrors), nameof(IsUnread), nameof(IsIgnored), nameof(IsWatched) })
                Changed(name);
        }
    }

    private bool HasFlag(string flag) => $" {_flags} ".Contains($" {flag} ");
    public bool HasErrors => HasFlag("errors");
    public bool IsUnread => HasFlag("unread");
    public bool IsIgnored => HasFlag("ignored");
    public bool IsWatched => !IsIgnored;

    /// <summary>Red state: a service card then offers to clear the failure or to stop starting it at boot.</summary>
    public bool IsFailed => ReferenceEquals(_brush, Palette.Bad);

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
