using Microsoft.Data.Sqlite;
using Xunit;

namespace iStick.Tests;

public sealed class NoteStoreTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "iStick-tests", Guid.NewGuid().ToString());
    private string DatabasePath => Path.Combine(directory, "notes.db");

    [Fact]
    public void SavesAndReopensFormattedContentAndWindowState()
    {
        var store = new NoteStore(DatabasePath);
        var note = new Note
        {
            Rtf = @"{\rtf1\b hello\b0}", Text = "hello", Color = "Blue",
            IsOpen = true, IsPinned = true, X = -300, Y = 40, Width = 420, Height = 350
        };
        store.Save(note);

        var saved = Assert.Single(new NoteStore(DatabasePath).LoadAll());
        Assert.Equal(note.Id, saved.Id);
        Assert.Equal(note.Rtf, saved.Rtf);
        Assert.Equal("hello", saved.Text);
        Assert.Equal("Blue", saved.Color);
        Assert.True(saved.IsOpen);
        Assert.True(saved.IsPinned);
        Assert.Equal((-300, 40, 420, 350), (saved.X, saved.Y, saved.Width, saved.Height));
    }

    [Fact]
    public void UpdatingAndDeletingOneNoteLeavesOtherNotesIntact()
    {
        var store = new NoteStore(DatabasePath);
        var first = new Note { Text = "first" };
        var second = new Note { Text = "second" };
        store.Save(first);
        store.Save(second);
        first.Text = "updated";
        first.Rtf = @"{\rtf1 updated}";
        first.IsOpen = false;
        store.Save(first);

        var updated = Assert.Single(store.LoadAll(), n => n.Id == first.Id);
        Assert.Equal("updated", updated.Text);
        Assert.Equal(first.Rtf, updated.Rtf);
        store.Delete(first.Id);
        Assert.Equal(second.Id, Assert.Single(store.LoadAll()).Id);
    }

    [Fact]
    public void RejectsNewerSchemaWithoutChangingVersion()
    {
        _ = new NoteStore(DatabasePath);
        using (var connection = new SqliteConnection($"Data Source={DatabasePath}"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version = 99";
            command.ExecuteNonQuery();
        }

        Assert.Throws<InvalidOperationException>(() => new NoteStore(DatabasePath));
        using var check = new SqliteConnection($"Data Source={DatabasePath}");
        check.Open();
        using var query = check.CreateCommand();
        query.CommandText = "PRAGMA user_version";
        Assert.Equal(99L, query.ExecuteScalar());
    }

    [Fact]
    public void MigratesVersionOneDatabaseKeepingExistingNotes()
    {
        Directory.CreateDirectory(directory);
        using (var connection = new SqliteConnection($"Data Source={DatabasePath}"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE Notes (
                    Id TEXT PRIMARY KEY NOT NULL, Rtf TEXT NOT NULL, Text TEXT NOT NULL,
                    Color TEXT NOT NULL, IsOpen INTEGER NOT NULL, IsPinned INTEGER NOT NULL,
                    X INTEGER NOT NULL, Y INTEGER NOT NULL, Width INTEGER NOT NULL,
                    Height INTEGER NOT NULL, UpdatedAt TEXT NOT NULL);
                INSERT INTO Notes VALUES ('old', '{\rtf1 old}', 'old note', 'Pink', 1, 1, 10, 20, 300, 320, '2026-01-02T03:04:05.0000000+00:00');
                PRAGMA user_version = 1;
                """;
            command.ExecuteNonQuery();
        }

        var migrated = Assert.Single(new NoteStore(DatabasePath).LoadAll());
        Assert.Equal("old note", migrated.Text);
        Assert.Equal("Pink", migrated.Color);
        Assert.Equal("Classic", migrated.Shape);
        Assert.False(migrated.IsFavorite);
        Assert.Null(migrated.DeletedAt);
        Assert.Equal(migrated.UpdatedAt, migrated.CreatedAt);
        Assert.NotNull(new NoteStore(DatabasePath).LoadAll().Single());
    }

    [Fact]
    public void PersistsShapeFavoriteAndTrashState()
    {
        var store = new NoteStore(DatabasePath);
        var note = new Note { Shape = "Scroll", IsFavorite = true, DeletedAt = "2026-02-03T00:00:00.0000000+00:00" };
        store.Save(note);

        var saved = Assert.Single(store.LoadAll());
        Assert.Equal("Scroll", saved.Shape);
        Assert.True(saved.IsFavorite);
        Assert.True(saved.IsTrashed);

        saved.DeletedAt = null;
        store.Save(saved);
        Assert.False(Assert.Single(store.LoadAll()).IsTrashed);
    }

    [Fact]
    public void SettingsRoundTripAndFallBackToDefaults()
    {
        var store = new NoteStore(DatabasePath);
        Assert.Equal(HotkeyGesture.Default, AppSettings.Load(store).Hotkey);
        Assert.True(AppSettings.Load(store).KeepRunningInTray);

        var settings = AppSettings.Load(store);
        settings.KeepRunningInTray = false;
        settings.HotkeyEnabled = false;
        settings.Hotkey = new HotkeyGesture(HotkeyGesture.Control | HotkeyGesture.Shift, 0x71);
        settings.DefaultShape = "Scroll";
        settings.Save(store);

        var loaded = AppSettings.Load(new NoteStore(DatabasePath));
        Assert.False(loaded.KeepRunningInTray);
        Assert.False(loaded.HotkeyEnabled);
        Assert.Equal("Ctrl+Shift+F2", loaded.Hotkey.ToString());
        Assert.Equal("Scroll", loaded.DefaultShape);

        // A shortcut without a modifier would hijack normal typing, so it is ignored.
        store.SetSetting("HotkeyModifiers", "0");
        Assert.Equal(HotkeyGesture.Default, AppSettings.Load(store).Hotkey);
    }

    [Fact]
    public void IdleOpacitySettingRoundTripsAndIsClamped()
    {
        var store = new NoteStore(DatabasePath);
        var defaults = AppSettings.Load(store);
        Assert.False(defaults.FadeIdleNotes);
        Assert.Equal(255, defaults.IdleAlpha);

        defaults.FadeIdleNotes = true;
        defaults.IdleOpacityPercent = 40;
        defaults.Save(store);
        var loaded = AppSettings.Load(store);
        Assert.True(loaded.FadeIdleNotes);
        Assert.Equal(40, loaded.IdleOpacityPercent);
        Assert.Equal(102, loaded.IdleAlpha);

        // Out-of-range values must never make a note invisible.
        store.SetSetting("IdleOpacityPercent", "0");
        Assert.Equal(AppSettings.MinIdleOpacityPercent, AppSettings.Load(store).IdleOpacityPercent);
        store.SetSetting("IdleOpacityPercent", "500");
        Assert.Equal(AppSettings.MaxIdleOpacityPercent, AppSettings.Load(store).IdleOpacityPercent);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }
}
