using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows.Media;

namespace WslDashboard.Models;

/// <summary>Usage bar of one disk: the distro's virtual disk "/" or a Windows drive mounted under /mnt.</summary>
public sealed class DiskUsage : INotifyPropertyChanged
{
    private string _text = "";
    private double _percent;

    /// <summary>Mount point, e.g. "/" or "/mnt/c".</summary>
    public required string Name { get; init; }
    public required string Title { get; init; }

    public string Text
    {
        get => _text;
        set { if (_text != value) { _text = value; Changed(nameof(Text)); } }
    }

    public double Percent
    {
        get => _percent;
        set { if (_percent != value) { _percent = value; Changed(nameof(Percent)); } }
    }

    private string _header = "";
    private string _note = "";

    /// <summary>Sub-heading shown above the bar when a new kind of disk starts ("" for none).</summary>
    public string Header
    {
        get => _header;
        set { if (_header != value) { _header = value; Changed(nameof(Header)); Changed(nameof(HasHeader)); } }
    }

    public bool HasHeader => _header.Length > 0;

    /// <summary>Explanation under the bar: where a virtual disk lives, which virtual disks a drive holds.</summary>
    public string Note
    {
        get => _note;
        set { if (_note != value) { _note = value; Changed(nameof(Note)); Changed(nameof(HasNote)); } }
    }

    public bool HasNote => _note.Length > 0;

    /// <summary>
    /// For the WSL virtual disk: the mount of the Windows drive whose free space limits it ("" when its own size
    /// is the limit). A full drive then is one problem, not two.
    /// </summary>
    public string LimitedBy { get; set; } = "";

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
