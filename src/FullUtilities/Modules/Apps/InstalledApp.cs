using System.Windows.Media;
using FullUtilities.Core;
using FullUtilities.Services;
using FullUtilities.UI;

namespace FullUtilities.Modules.Apps;

/// <summary>Строка списка установленных программ.</summary>
public sealed class InstalledApp(UninstallEntry entry) : ObservableObject, ISearchable
{
    private ImageSource? _icon;
    private long? _sizeBytes = entry.EstimatedSizeBytes;
    private bool _isMatch;

    public UninstallEntry Entry { get; } = entry;
    public string Name => Entry.DisplayName;

    public string Subtitle => string.Join("  ·  ",
        new[] { Entry.Publisher, string.IsNullOrWhiteSpace(Entry.DisplayVersion) ? null : L.T("версия ") + Entry.DisplayVersion }
            .Where(s => !string.IsNullOrWhiteSpace(s)));

    public ImageSource? Icon { get => _icon; set => Set(ref _icon, value); }

    public long SortSize => _sizeBytes ?? 0;

    public long? SizeBytes
    {
        get => _sizeBytes;
        set { if (Set(ref _sizeBytes, value)) { OnPropertyChanged(nameof(SizeText)); OnPropertyChanged(nameof(SortSize)); } }
    }

    public string SizeText => Format.Size(_sizeBytes);
    public DateTime SortDate => Entry.InstallDate ?? DateTime.MinValue;
    public string DateText => Format.Date(Entry.InstallDate);

    public string SearchText => $"{Name} {Entry.Publisher}";
    public bool IsMatch { get => _isMatch; set => Set(ref _isMatch, value); }
}
