# iStick

A local-first WinUI 3 sticky-note app. Notes are saved in
`%LocalAppData%\iStick\notes.db`.

## Getting started

On 64-bit Windows 10 version 1809 or later, install the .NET 10 SDK and the
Windows SDK, then run:

```powershell
dotnet restore .\iStick.csproj
dotnet run --project .\iStick.csproj
```

The app is currently an unpackaged, self-contained Windows App SDK application.
To build without launching it, run `dotnet build .\iStick.csproj`.

**Notes.** Each note is a small, colored paper window. A darker header strip
holds new note, notes manager, color and shape, and keep-on-top buttons and is
the drag handle; the formatting bar at the bottom appears when the note is
active or hovered. Pick from five colors and five shapes (classic, rounded,
folded corner, scroll, torn edge). Closing a note saves it and keeps it in the
manager.

**Notes Manager.** Browse notes as cards, filter by All / Open / Closed /
Favorites / Trash, search, sort, favorite, duplicate, copy, and move to trash
(with undo). Trashed notes are kept for 30 days. Shortcuts: Ctrl+N new note,
Ctrl+F search, Enter open, Delete trash.

**Background.** iStick lives in the system tray (right-click the icon for New
note, Show/Hide all notes, Notes manager, Settings, Exit). Closing the manager
hides it to the tray; Exit saves and quits, and the next launch restores open
notes. Press **Ctrl+Alt+N** anywhere to create a note. In Settings you can
change or disable that shortcut, start iStick when you sign in (off by
default, starts quietly with `--background`), keep it running in the tray, turn
efficiency mode on or off, and set the default color and shape for new notes.
Launching iStick again opens the running instance's manager.

**Transparency.** In Settings, turn on **Fade notes when not hovered** and use
the slider to choose how opaque idle notes are (20–90%, 50% by default). A
faded note becomes fully opaque while the pointer is over it, including its
header, and fades again when the pointer leaves. The setting is off by default
and applies to all open notes as soon as you save.

## Development

For isolated testing, set `ISTICK_DATABASE_PATH` to an absolute database file
path before starting the app. Run persistence tests with
`dotnet test .\tests\iStick.Tests\iStick.Tests.csproj`.

The database contains your personal notes and is excluded from Git along with
build output. Back up `%LocalAppData%\iStick\notes.db` separately if needed;
exit iStick before copying it.

The app icon lives in `Assets\`; regenerate it with
`python tools\make-icon.py` (requires Pillow).
