using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace iStick;

internal sealed record AppMessage(string Text, bool IsError, string? ActionLabel = null, Action? Action = null);

/// <summary>Owns notes, note windows, the Notes Manager, the tray icon, the global shortcut and settings.</summary>
internal sealed class AppHost
{
    private static readonly TimeSpan TrashRetention = TimeSpan.FromDays(30);

    private readonly NoteStore store;
    private readonly List<Note> notes;
    private readonly Dictionary<string, NoteWindow> windows = new();
    private readonly NativeHost native;
    private readonly DispatcherQueue dispatcher = DispatcherQueue.GetForCurrentThread();
    private ManagerWindow? manager;
    private bool managerVisible;
    private bool efficiencyOn;
    private AppMessage? pendingMessage;

    public AppHost(NoteStore store)
    {
        this.store = store;
        notes = store.LoadAll();
        Settings = AppSettings.Load(store);
        native = new NativeHost();
        native.CommandInvoked += OnTrayCommand;
        native.HotkeyPressed += () => CreateNote();
        native.ShowManagerRequested += ShowManager;
        native.Error += ex => RaiseMessage($"A background action failed: {ex.Message}", isError: true);
    }

    public AppSettings Settings { get; private set; }
    public bool IsExiting { get; private set; }
    public IReadOnlyList<Note> Notes => notes;
    public bool CanHideToTray => Settings.KeepRunningInTray && native.TrayVisible;
    public bool TrayAvailable => native.TrayVisible;
    public event Action? NotesChanged;
    public event Action<AppMessage>? MessageRaised;

    public bool IsOpen(Note note) => windows.ContainsKey(note.Id);

    public AppMessage? TakePendingMessage()
    {
        var message = pendingMessage;
        pendingMessage = null;
        return message;
    }

    public void RaiseMessage(string text, bool isError, string? actionLabel = null, Action? action = null)
    {
        var message = new AppMessage(text, isError, actionLabel, action);
        if (MessageRaised is null || !managerVisible)
        {
            pendingMessage = message;
            if (isError) native.ShowNotification("iStick", text);
        }
        MessageRaised?.Invoke(message);
    }

    public void Start(bool background)
    {
        PurgeOldTrash();
        manager = new ManagerWindow(this);
        if (Settings.HotkeyEnabled && !native.TryRegisterHotkey(Settings.Hotkey, out int error))
        {
            RaiseMessage(error == NativeMethods.ERROR_HOTKEY_ALREADY_REGISTERED
                ? $"The shortcut {Settings.Hotkey} is used by another app, so quick notes are unavailable. Choose a different shortcut in Settings."
                : $"The shortcut {Settings.Hotkey} could not be registered (error {error}). Choose a different shortcut in Settings.",
                isError: true);
        }

        foreach (var note in notes.Where(n => n.IsOpen && !n.IsTrashed).ToArray())
            OpenNote(note, restoring: true);

        // Without a tray icon there would be no way back to a hidden manager, so show it.
        if (!background || !native.TrayVisible) ShowManager();
        UpdatePowerMode();
    }

    private void OnTrayCommand(NativeHost.TrayCommand command)
    {
        switch (command)
        {
            case NativeHost.TrayCommand.NewNote: CreateNote(); break;
            case NativeHost.TrayCommand.ShowAll: ShowAllNotes(); break;
            case NativeHost.TrayCommand.HideAll: HideAllNotes(); break;
            case NativeHost.TrayCommand.Manager: ShowManager(); break;
            case NativeHost.TrayCommand.Settings: ShowManager(); manager?.ShowSettings(); break;
            case NativeHost.TrayCommand.Exit: Exit(); break;
        }
    }

    // ----- Windows -----

    public void ShowManager()
    {
        if (manager is null || IsExiting) return;
        Wake();
        manager.ShowAndActivate();
        managerVisible = true;
        UpdatePowerMode();
    }

    /// <summary>Called when the user closes the Notes Manager window.</summary>
    public void ManagerCloseRequested()
    {
        if (IsExiting) return;
        if (CanHideToTray)
        {
            manager?.HideWindow();
            managerVisible = false;
            UpdatePowerMode();
        }
        else
        {
            Exit();
        }
    }

    public void CreateNote()
    {
        Wake();
        var note = new Note { IsOpen = true, Color = Settings.DefaultColor, Shape = Settings.DefaultShape };
        try
        {
            store.Save(note);
        }
        catch (Exception ex)
        {
            RaiseMessage($"Could not create the note: {ex.Message}", isError: true);
            return;
        }
        notes.Insert(0, note);
        OpenNote(note, restoring: true);
        NotesChanged?.Invoke();
        UpdatePowerMode();
    }

    public void OpenNote(Note note, bool restoring = false)
    {
        if (note.IsTrashed || IsExiting) return;
        Wake();
        if (windows.TryGetValue(note.Id, out var existing))
        {
            existing.BringToFront();
            UpdatePowerMode();
            return;
        }

        try
        {
            var window = new NoteWindow(this, store, note, windows.Count);
            windows.Add(note.Id, window);
            if (!restoring)
            {
                note.IsOpen = true;
                window.MarkChanged();
            }
            window.BringToFront();
            NotesChanged?.Invoke();
        }
        catch (Exception ex)
        {
            RaiseMessage($"Could not open the note. Its saved data was not changed: {ex.Message}", isError: true);
        }
        UpdatePowerMode();
    }

    public void NoteWindowClosed(Note note)
    {
        windows.Remove(note.Id);
        if (IsExiting) return;
        NotesChanged?.Invoke();
        UpdatePowerMode();
    }

    public void NoteChanged() { if (!IsExiting) NotesChanged?.Invoke(); }

    public void ShowAllNotes()
    {
        Wake();
        foreach (var window in windows.Values.ToArray()) window.BringToFront();
        if (windows.Count == 0) RaiseMessage("No notes are open. Open one from the Notes Manager.", isError: false);
        UpdatePowerMode();
    }

    public void HideAllNotes()
    {
        foreach (var window in windows.Values.ToArray()) window.HideWindow();
        UpdatePowerMode();
    }

    // ----- Note operations used by the Notes Manager -----

    public bool Persist(Note note)
    {
        try
        {
            store.Save(note);
            return true;
        }
        catch (Exception ex)
        {
            RaiseMessage($"Could not save the note: {ex.Message}", isError: true);
            return false;
        }
    }

    public void ToggleFavorite(Note note)
    {
        note.IsFavorite = !note.IsFavorite;
        if (!Persist(note)) note.IsFavorite = !note.IsFavorite;
        NotesChanged?.Invoke();
    }

    public void Duplicate(Note source)
    {
        var copy = new Note
        {
            Rtf = source.Rtf, Text = source.Text, Color = source.Color, Shape = source.Shape,
            Width = source.Width, Height = source.Height
        };
        if (!Persist(copy)) return;
        notes.Insert(0, copy);
        NotesChanged?.Invoke();
        RaiseMessage("Note duplicated.", isError: false);
    }

    public void MoveToTrash(Note note)
    {
        if (windows.TryGetValue(note.Id, out var window))
        {
            if (!window.SaveNow()) return;
            window.CloseWithoutSaving();
        }
        note.IsOpen = false;
        note.DeletedAt = DateTimeOffset.UtcNow.ToString("O");
        if (!Persist(note))
        {
            note.DeletedAt = null;
            return;
        }
        NotesChanged?.Invoke();
        RaiseMessage("Note moved to the trash.", isError: false, "Undo", () => Restore(note));
    }

    public void Restore(Note note)
    {
        note.DeletedAt = null;
        Persist(note);
        NotesChanged?.Invoke();
    }

    public void DeletePermanently(Note note)
    {
        try
        {
            store.Delete(note.Id);
        }
        catch (Exception ex)
        {
            RaiseMessage($"Could not delete the note: {ex.Message}", isError: true);
            return;
        }
        notes.Remove(note);
        NotesChanged?.Invoke();
    }

    public void EmptyTrash()
    {
        foreach (var note in notes.Where(n => n.IsTrashed).ToArray()) DeletePermanently(note);
    }

    private void PurgeOldTrash()
    {
        var cutoff = DateTimeOffset.UtcNow - TrashRetention;
        foreach (var note in notes.Where(n => n.DeletedAt is not null &&
                     DateTimeOffset.TryParse(n.DeletedAt, out var when) && when < cutoff).ToArray())
        {
            try { store.Delete(note.Id); notes.Remove(note); }
            catch { /* Keep the note; it will be retried on the next launch. */ }
        }
    }

    // ----- Settings -----

    /// <summary>Applies new settings, returning an error message (and changing nothing) if they cannot be applied.</summary>
    public string? ApplySettings(AppSettings updated, bool launchAtSignIn)
    {
        bool hadHotkey = Settings.HotkeyEnabled;
        if (updated.HotkeyEnabled)
        {
            if (!updated.Hotkey.HasModifier)
                return "Choose at least one modifier key (Ctrl, Alt, Shift or Win) so the shortcut doesn't interfere with typing.";
            if (!native.TryRegisterHotkey(updated.Hotkey, out int error))
            {
                RestoreHotkey(hadHotkey);
                return error == NativeMethods.ERROR_HOTKEY_ALREADY_REGISTERED
                    ? $"{updated.Hotkey} is already used by another app. Choose a different shortcut."
                    : $"{updated.Hotkey} could not be registered (error {error}). Choose a different shortcut.";
            }
        }
        else
        {
            native.UnregisterHotkey();
        }

        try
        {
            StartupRegistration.Set(launchAtSignIn);
            updated.Save(store);
        }
        catch (Exception ex)
        {
            RestoreHotkey(hadHotkey);
            return $"Settings could not be saved: {ex.Message}";
        }

        Settings = updated;
        foreach (var window in windows.Values) window.ApplyTransparency();
        UpdatePowerMode();
        return null;
    }

    private void RestoreHotkey(bool wasEnabled)
    {
        if (wasEnabled) native.TryRegisterHotkey(Settings.Hotkey, out _);
        else native.UnregisterHotkey();
    }

    // ----- Power and lifetime -----

    private void Wake()
    {
        if (!efficiencyOn) return;
        NativeHost.SetEfficiencyMode(false);
        efficiencyOn = false;
    }

    private void UpdatePowerMode()
    {
        bool idle = Settings.EfficiencyMode && !managerVisible && windows.Values.All(w => !w.IsWindowVisible);
        if (idle == efficiencyOn) return;
        NativeHost.SetEfficiencyMode(idle);
        efficiencyOn = idle;
    }

    public void Exit()
    {
        if (IsExiting) return;
        foreach (var window in windows.Values.ToArray())
        {
            if (window.SaveNow()) continue;
            window.BringToFront();
            ShowManager();
            RaiseMessage("Some changes could not be saved, so iStick did not exit. Fix the problem and try again.", isError: true);
            return;
        }

        IsExiting = true;
        Wake();
        native.Dispose();
        foreach (var window in windows.Values.ToArray()) window.CloseWithoutSaving();
        dispatcher.TryEnqueue(() =>
        {
            manager?.Close();
            Application.Current.Exit();
        });
    }
}
