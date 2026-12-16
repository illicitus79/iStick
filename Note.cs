namespace iStick;

public sealed class Note
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Rtf { get; set; } = "";
    public string Text { get; set; } = "";
    public string Color { get; set; } = "Yellow";
    public string Shape { get; set; } = "Classic";
    public bool IsOpen { get; set; }
    public bool IsPinned { get; set; }
    public bool IsFavorite { get; set; }
    public int X { get; set; } = int.MinValue;
    public int Y { get; set; } = int.MinValue;
    public int Width { get; set; } = 360;
    public int Height { get; set; } = 400;
    public string CreatedAt { get; set; } = DateTimeOffset.UtcNow.ToString("O");
    public string UpdatedAt { get; set; } = DateTimeOffset.UtcNow.ToString("O");
    public string? DeletedAt { get; set; }

    public bool IsTrashed => DeletedAt is not null;
}
