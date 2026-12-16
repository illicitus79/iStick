# iStick: Refined Feature List

## Product idea

iStick is a lightweight Windows sticky-note app for quickly capturing and
returning to small pieces of information. WinUI 3 is a good fit for a native
Windows interface, but the app should prioritize reliable saving and quick
access over visual effects or background features.

## Core experience

### Notes and windows

- Create multiple notes, each displayed in its own movable, resizable window.
- Provide a compact toolbar for creating a note, changing its color, pinning
  it above other windows, and closing it.
- Closing a note window saves and closes that note; it does not delete it.
  Reopen closed notes from the notes manager.
- Restore open notes, their content, colors, pin state, and window positions
  when the app starts. If a saved window is off-screen, move it into a visible
  monitor work area. Handle display scaling and monitor changes.
- Keep the taskbar manageable when many notes are open, while ensuring the
  notes manager remains easy to find and open.

### Editing and formatting

- Support plain text, bold, italic, underline, strikethrough, and bullet lists.
- Provide familiar keyboard shortcuts for common formatting, including
  Ctrl+B, Ctrl+I, and Ctrl+U. Make formatting accessible without shortcuts.
- Save formatting with the note and preserve it when reopening the app.

### Saving and data safety

- Store notes locally in a SQLite database; no account or internet connection
  is required.
- Auto-save edits and window changes after a short pause. Flush pending changes
  when closing a note and when exiting the app.
- If a save fails, notify the user and retain unsaved changes for retry rather
  than implying that the note was saved. Avoid losing newer edits when saves
  overlap.
- Delete notes only through an explicit action. Deleting moves a note to the
  trash (with undo); permanent deletion asks for confirmation. Closing or
  hiding a note is never a delete action.

### Notes manager

- Show all notes, including closed ones, as color-coded cards with a content
  preview, an open/closed label, the note shape, and when it was last edited.
- Filter by All, Open, Closed, Favorites and Trash, with live counts. Search
  note text case-insensitively and sort by recently edited, recently created,
  alphabetical, or color. Favorites stay at the top.
- Opening an existing note brings its window forward instead of creating a
  duplicate. Offer open, favorite, duplicate, copy text, and move to trash from
  each card's menu, and Ctrl+N, Ctrl+F, Enter and Delete from the keyboard.
- Deleting moves a note to the trash with an undo prompt. Trashed notes can be
  restored, deleted permanently, or emptied in one step, and are purged after
  30 days. Provide an obvious empty state for every tab.
- Show all open notes or hide them without closing them, and open Settings.

### Note shapes

- Each note has a shape: classic, rounded, folded corner, scroll, or torn
  edge. Non-classic shapes clip the window itself rather than only painting a
  decoration, and stay resizable. The shape and color are chosen from one
  flyout in the note header, with a default for new notes in Settings.

### Appearance and accessibility

- Offer a small set of note colors that remain readable in light and dark
  Windows themes.
- Support keyboard navigation, accessible labels, high contrast, and text
  scaling. Do not rely on color alone to convey state.
- Consider translucent acrylic as an optional enhancement; fall back to an
  opaque background when transparency is unavailable or disabled.

## System tray, background behavior and shortcuts

These were originally planned as later enhancements and are now implemented.

### System tray and background behavior

- The tray menu offers New note, Show all notes, Hide all notes, Notes
  manager, Settings, and Exit. Selecting the tray icon opens the manager.
- Closing a note saves and closes just that note. Hide all notes hides windows
  without closing them. Closing the Notes Manager hides it to the tray when
  tray operation is enabled and the tray icon is available; otherwise it exits.
  Exit flushes pending changes and ends the process, and the next launch
  restores the notes that were open. If a note cannot be saved, iStick does not
  exit and reports why.
- Starting iStick again opens the running instance's manager rather than a
  second copy. If Explorer restarts, the tray icon is added back.
- Launch at sign-in is opt-in. It starts iStick with `--background`, which
  restores notes quietly and leaves the manager hidden in the tray (it is shown
  anyway if the tray icon is unavailable).
- While every window is hidden, efficiency mode lowers priority and opts into
  Windows power throttling. It is on by default and can be turned off.

### Global quick note

- The default shortcut is Ctrl+Alt+N, creates a note and focuses it, and works
  from any app. It can be changed or disabled in Settings.
- A shortcut needs at least one modifier. If another app already owns it, or
  registration fails at startup, iStick says so, keeps the previous shortcut,
  and points to Settings.

## Implementation direction

- `AppHost` owns notes, note windows, the manager, settings, the tray icon and
  the shortcut, keyed by note ID so a note never opens twice. Note windows use
  a custom title bar as the drag region, separate from interactive controls.
- Use `RichEditBox` and RTF for formatted content. Keep a plain-text
  representation synchronized with the RTF for search; both are written in the
  same save.
- The SQLite schema is versioned with `PRAGMA user_version`. Version 2 added
  shape, favorite, created time, recoverable deletion and a settings table;
  databases from a newer version are refused rather than modified.
- Debounce edits and window changes, saving each note from its own window.
  Closing and exit wait for pending writes or clearly report failure. Moving or
  recoloring a note does not change its last-edited time.
- The tray icon, hotkey, single-instance signal and sign-in entry use direct
  Win32 calls (a hidden message window, `Shell_NotifyIcon`, `RegisterHotKey`,
  `SetWindowRgn`) with no extra packages.

## Build order used

1. **Reliable single note:** note window, editor, formatting, local storage,
   auto-save, error reporting, and reopen after restart.
2. **Multiple notes:** window manager, notes manager, search, delete
   confirmation, pinning, and window restoration across monitors.
3. **Polish:** sticky-note look, colors, compact sizing, and manageable
   taskbar behavior.
4. **Convenience:** tray lifecycle, global shortcut, launch at sign-in, power
   saving, shapes, trash, and the richer manager.

## Decisions made

- Tray operation is on by default, because without it the manager would have
  nowhere to go; it can be turned off in Settings. Launch at sign-in is off
  until the user enables it.
- Deleting is recoverable: notes go to the trash for 30 days first.
- Still open: supported Windows versions and the packaging and distribution
  approach. The app is currently unpackaged and self-contained.
