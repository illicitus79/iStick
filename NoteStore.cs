using Microsoft.Data.Sqlite;

namespace iStick;

public sealed class NoteStore
{
    private readonly string connectionString;

    public static string DefaultPath =>
        Environment.GetEnvironmentVariable("ISTICK_DATABASE_PATH") is { Length: > 0 } path
            ? path
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "iStick", "notes.db");

    private const int CurrentVersion = 2;

    public NoteStore(string path)
    {
        string? directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (directory is not null) Directory.CreateDirectory(directory);
        connectionString = new SqliteConnectionStringBuilder { DataSource = path }.ToString();
        using var connection = Open();
        long version = Scalar(connection, "PRAGMA user_version");
        if (version > CurrentVersion)
            throw new InvalidOperationException($"This notes database was created by a newer version of iStick (schema {version}).");
        if (version == CurrentVersion) return;

        using var transaction = connection.BeginTransaction();
        if (version == 0)
        {
            Execute(connection, """
                CREATE TABLE Notes (
                    Id TEXT PRIMARY KEY NOT NULL, Rtf TEXT NOT NULL, Text TEXT NOT NULL,
                    Color TEXT NOT NULL, IsOpen INTEGER NOT NULL, IsPinned INTEGER NOT NULL,
                    X INTEGER NOT NULL, Y INTEGER NOT NULL, Width INTEGER NOT NULL,
                    Height INTEGER NOT NULL, UpdatedAt TEXT NOT NULL
                )
                """);
        }
        // Version 2: shapes, favorites, creation time, recoverable deletion, and settings.
        Execute(connection, "ALTER TABLE Notes ADD COLUMN Shape TEXT NOT NULL DEFAULT 'Classic'");
        Execute(connection, "ALTER TABLE Notes ADD COLUMN IsFavorite INTEGER NOT NULL DEFAULT 0");
        Execute(connection, "ALTER TABLE Notes ADD COLUMN CreatedAt TEXT NOT NULL DEFAULT ''");
        Execute(connection, "ALTER TABLE Notes ADD COLUMN DeletedAt TEXT NULL");
        Execute(connection, "UPDATE Notes SET CreatedAt = UpdatedAt WHERE CreatedAt = ''");
        Execute(connection, "CREATE TABLE IF NOT EXISTS Settings (Key TEXT PRIMARY KEY NOT NULL, Value TEXT NOT NULL)");
        Execute(connection, $"PRAGMA user_version = {CurrentVersion}");
        transaction.Commit();
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static long Scalar(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (long)command.ExecuteScalar()!;
    }

    public string? GetSetting(string key)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Value FROM Settings WHERE Key = $key";
        command.Parameters.AddWithValue("$key", key);
        return command.ExecuteScalar() as string;
    }

    public void SetSetting(string key, string value)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO Settings (Key, Value) VALUES ($key, $value) ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value";
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$value", value);
        command.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(connectionString);
        connection.Open();
        return connection;
    }

    public List<Note> LoadAll()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Rtf, Text, Color, IsOpen, IsPinned, X, Y, Width, Height, UpdatedAt, Shape, IsFavorite, CreatedAt, DeletedAt FROM Notes ORDER BY UpdatedAt DESC";
        using var reader = command.ExecuteReader();
        var notes = new List<Note>();
        while (reader.Read())
        {
            notes.Add(new Note
            {
                Id = reader.GetString(0), Rtf = reader.GetString(1), Text = reader.GetString(2),
                Color = reader.GetString(3), IsOpen = reader.GetBoolean(4), IsPinned = reader.GetBoolean(5),
                X = reader.GetInt32(6), Y = reader.GetInt32(7), Width = reader.GetInt32(8),
                Height = reader.GetInt32(9), UpdatedAt = reader.GetString(10), Shape = reader.GetString(11),
                IsFavorite = reader.GetBoolean(12), CreatedAt = reader.GetString(13),
                DeletedAt = reader.IsDBNull(14) ? null : reader.GetString(14)
            });
        }
        return notes;
    }

    public void Save(Note note)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Notes (Id, Rtf, Text, Color, IsOpen, IsPinned, X, Y, Width, Height, UpdatedAt, Shape, IsFavorite, CreatedAt, DeletedAt)
            VALUES ($id, $rtf, $text, $color, $open, $pinned, $x, $y, $width, $height, $updated, $shape, $favorite, $created, $deleted)
            ON CONFLICT(Id) DO UPDATE SET Rtf=excluded.Rtf, Text=excluded.Text,
                Color=excluded.Color, IsOpen=excluded.IsOpen, IsPinned=excluded.IsPinned,
                X=excluded.X, Y=excluded.Y, Width=excluded.Width, Height=excluded.Height,
                UpdatedAt=excluded.UpdatedAt, Shape=excluded.Shape, IsFavorite=excluded.IsFavorite,
                CreatedAt=excluded.CreatedAt, DeletedAt=excluded.DeletedAt
            """;
        command.Parameters.AddWithValue("$id", note.Id);
        command.Parameters.AddWithValue("$rtf", note.Rtf);
        command.Parameters.AddWithValue("$text", note.Text);
        command.Parameters.AddWithValue("$color", note.Color);
        command.Parameters.AddWithValue("$open", note.IsOpen);
        command.Parameters.AddWithValue("$pinned", note.IsPinned);
        command.Parameters.AddWithValue("$x", note.X);
        command.Parameters.AddWithValue("$y", note.Y);
        command.Parameters.AddWithValue("$width", note.Width);
        command.Parameters.AddWithValue("$height", note.Height);
        command.Parameters.AddWithValue("$updated", note.UpdatedAt);
        command.Parameters.AddWithValue("$shape", note.Shape);
        command.Parameters.AddWithValue("$favorite", note.IsFavorite);
        command.Parameters.AddWithValue("$created", note.CreatedAt);
        command.Parameters.AddWithValue("$deleted", (object?)note.DeletedAt ?? DBNull.Value);
        command.ExecuteNonQuery();
    }

    public void Delete(string id)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM Notes WHERE Id = $id";
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }
}
