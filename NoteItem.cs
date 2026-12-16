using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace iStick;

/// <summary>Presentation wrapper for a note shown as a card in the Notes Manager.</summary>
public sealed class NoteItem : INotifyPropertyChanged
{
    private const int PreviewLength = 220;

    public NoteItem(Note note) => Note = note;

    public Note Note { get; }
    public bool IsOpen { get; private set; }

    public event PropertyChangedEventHandler? PropertyChanged;

    public void Refresh(bool isOpen)
    {
        IsOpen = isOpen;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    public string Preview
    {
        get
        {
            string text = Note.Text.Trim();
            if (text.Length == 0) return "Empty note";
            text = text.Replace("\r", "\n");
            return text.Length > PreviewLength ? text[..PreviewLength].TrimEnd() + "…" : text;
        }
    }

    public Brush BodyBrush => NoteStyles.Brush(NoteStyles.Colors(Note.Color).Body);
    public Brush HeaderBrush => NoteStyles.Brush(NoteStyles.Colors(Note.Color).Header);
    public Brush FlapBrush => NoteStyles.Brush(NoteStyles.Shade(NoteStyles.Colors(Note.Color).Header, 0.9));

    public string StateText => Note.IsTrashed
        ? $"In trash · {DaysLeft} day{(DaysLeft == 1 ? "" : "s")} left"
        : IsOpen ? "● Open" : "○ Closed";

    public string TimeText => $"{ShapeText} · {Relative(Note.UpdatedAt)}";
    public string ShapeText => NoteShapes.Label(Note.Shape);
    public string FavoriteGlyph => Note.IsFavorite ? "\uE735" : "\uE734";
    public string FavoriteName => Note.IsFavorite ? "Remove from favorites" : "Add to favorites";
    public Visibility FavoriteVisibility => Note.IsTrashed ? Visibility.Collapsed : Visibility.Visible;
    public Visibility FlapVisibility => NoteShapes.Normalize(Note.Shape) == NoteShapes.Folded ? Visibility.Visible : Visibility.Collapsed;
    public double CardOpacity => Note.IsTrashed ? 0.7 : 1;

    public CornerRadius CardRadius => NoteShapes.Normalize(Note.Shape) switch
    {
        NoteShapes.Rounded => new CornerRadius(24),
        NoteShapes.Scroll => new CornerRadius(14),
        _ => new CornerRadius(6)
    };

    public string AutomationName => $"{Preview.Split('\n')[0]}, {StateText}";

    private int DaysLeft =>
        DateTimeOffset.TryParse(Note.DeletedAt, out var deleted)
            ? Math.Max(0, 30 - (int)(DateTimeOffset.UtcNow - deleted).TotalDays)
            : 30;

    private static string Relative(string iso)
    {
        if (!DateTimeOffset.TryParse(iso, out var when)) return "";
        var local = when.ToLocalTime();
        var age = DateTimeOffset.Now - local;
        if (age < TimeSpan.FromMinutes(1)) return "Just now";
        if (age < TimeSpan.FromHours(1)) return $"{(int)age.TotalMinutes} min ago";
        if (local.Date == DateTime.Today) return $"Today {local:t}";
        if (local.Date == DateTime.Today.AddDays(-1)) return $"Yesterday {local:t}";
        return local.Year == DateTime.Today.Year ? local.ToString("MMM d") : local.ToString("MMM d, yyyy");
    }
}
