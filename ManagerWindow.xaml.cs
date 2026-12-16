using System.Collections.ObjectModel;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.System;

namespace iStick;

internal sealed partial class ManagerWindow : Window
{
    private enum Filter { All, Open, Closed, Favorites, Trash }

    private readonly AppHost host;
    private readonly Dictionary<string, NoteItem> cache = new();
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer refreshTimer;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer bannerTimer;
    private Filter filter = Filter.All;
    private bool dialogOpen;

    public ObservableCollection<NoteItem> Items { get; } = new();

    public ManagerWindow(AppHost host)
    {
        this.host = host;
        InitializeComponent();
        Title = "iStick";
        AppWindow.Resize(new SizeInt32(1040, 720));
        string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "iStick.ico");
        if (File.Exists(iconPath)) AppWindow.SetIcon(iconPath);
        string logoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "iStick.png");
        if (File.Exists(logoPath)) AppIcon.Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(logoPath));
        if (MicaController.IsSupported()) SystemBackdrop = new MicaBackdrop();
        AppWindow.Closing += OnClosing;

        refreshTimer = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
        refreshTimer.Interval = TimeSpan.FromMilliseconds(150);
        refreshTimer.IsRepeating = false;
        refreshTimer.Tick += (_, _) => Refresh();
        bannerTimer = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
        bannerTimer.Interval = TimeSpan.FromSeconds(8);
        bannerTimer.IsRepeating = false;
        bannerTimer.Tick += (_, _) => { bannerTimer.Stop(); Banner.IsOpen = false; };

        host.NotesChanged += () => refreshTimer.Start();
        host.MessageRaised += ShowMessage;
        initialized = true;
        Refresh();
    }

    public void ShowAndActivate()
    {
        AppWindow.Show();
        Activate();
        NativeMethods.SetForegroundWindow(Win32Interop.GetWindowFromWindowId(AppWindow.Id));
        Refresh();
        if (host.TakePendingMessage() is { } pending) ShowMessage(pending);
    }

    public void HideWindow() => AppWindow.Hide();

    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (host.IsExiting) return;
        args.Cancel = true;
        host.ManagerCloseRequested();
    }

    // ----- List -----

    private void Refresh()
    {
        refreshTimer.Stop();
        var all = host.Notes;
        int live = all.Count(n => !n.IsTrashed);
        int open = all.Count(n => !n.IsTrashed && host.IsOpen(n));
        int favorites = all.Count(n => !n.IsTrashed && n.IsFavorite);
        int trashed = all.Count(n => n.IsTrashed);
        AllItem.Text = $"All ({live})";
        OpenItem.Text = $"Open ({open})";
        ClosedItem.Text = $"Closed ({live - open})";
        FavoritesItem.Text = $"Favorites ({favorites})";
        TrashItem.Text = $"Trash ({trashed})";
        Subtitle.Text = open == 0 ? "No notes open" : open == 1 ? "1 note open" : $"{open} notes open";

        IEnumerable<Note> query = filter switch
        {
            Filter.Open => all.Where(n => !n.IsTrashed && host.IsOpen(n)),
            Filter.Closed => all.Where(n => !n.IsTrashed && !host.IsOpen(n)),
            Filter.Favorites => all.Where(n => !n.IsTrashed && n.IsFavorite),
            Filter.Trash => all.Where(n => n.IsTrashed),
            _ => all.Where(n => !n.IsTrashed)
        };
        int inView = query.Count();

        var words = SearchBox.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length > 0)
            query = query.Where(n => words.All(w => n.Text.Contains(w, StringComparison.CurrentCultureIgnoreCase)));

        var ordered = query.OrderByDescending(n => filter != Filter.Trash && n.IsFavorite);
        ordered = SortBox.SelectedIndex switch
        {
            1 => ordered.ThenByDescending(n => n.CreatedAt),
            2 => ordered.ThenBy(n => n.Text.Trim(), StringComparer.CurrentCultureIgnoreCase),
            3 => ordered.ThenBy(n => n.Color).ThenByDescending(n => n.UpdatedAt),
            _ => ordered.ThenByDescending(n => n.UpdatedAt)
        };
        var visible = ordered.ToList();

        foreach (string stale in cache.Keys.Where(id => all.All(n => n.Id != id)).ToArray()) cache.Remove(stale);
        NoteItem ItemFor(Note note)
        {
            if (!cache.TryGetValue(note.Id, out var item)) cache[note.Id] = item = new NoteItem(note);
            return item;
        }

        bool sameOrder = visible.Count == Items.Count && visible.Select((n, i) => Items[i].Note == n).All(same => same);
        if (!sameOrder)
        {
            Items.Clear();
            foreach (var note in visible) Items.Add(ItemFor(note));
        }
        foreach (var item in Items) item.Refresh(host.IsOpen(item.Note));

        EmptyTrashButton.Visibility = filter == Filter.Trash && trashed > 0 ? Visibility.Visible : Visibility.Collapsed;
        CountText.Text = filter == Filter.Trash
            ? "Notes in the trash are deleted automatically after 30 days."
            : words.Length > 0 ? $"{visible.Count} of {inView} notes match" : $"{visible.Count} note{(visible.Count == 1 ? "" : "s")}";
        UpdateEmptyState(visible.Count, words.Length > 0, live);
    }

    private void UpdateEmptyState(int shown, bool searching, int liveNotes)
    {
        EmptyState.Visibility = shown == 0 ? Visibility.Visible : Visibility.Collapsed;
        NoteGrid.Visibility = shown == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (shown != 0) return;
        EmptyAction.Visibility = Visibility.Collapsed;
        if (searching)
        {
            EmptyTitle.Text = "No notes match your search";
            EmptyDetail.Text = "Try different words, or switch to another tab.";
            return;
        }
        switch (filter)
        {
            case Filter.Open:
                EmptyTitle.Text = "No notes are open";
                EmptyDetail.Text = "Open a note from the All or Closed tab.";
                break;
            case Filter.Closed:
                EmptyTitle.Text = "No closed notes";
                EmptyDetail.Text = "Notes you close show up here so you can reopen them.";
                break;
            case Filter.Favorites:
                EmptyTitle.Text = "No favorites yet";
                EmptyDetail.Text = "Star a note to keep it at the top of your list.";
                break;
            case Filter.Trash:
                EmptyTitle.Text = "The trash is empty";
                EmptyDetail.Text = "Deleted notes stay here for 30 days so you can restore them.";
                break;
            default:
                EmptyTitle.Text = liveNotes == 0 ? "No notes yet" : "Nothing to show";
                EmptyDetail.Text = "Create a note to get started. Press Ctrl+N, or use the shortcut from anywhere.";
                EmptyAction.Visibility = Visibility.Visible;
                break;
        }
    }

    private void OnFilterChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        filter = (sender.SelectedItem?.Tag as string) switch
        {
            "Open" => Filter.Open,
            "Closed" => Filter.Closed,
            "Favorites" => Filter.Favorites,
            "Trash" => Filter.Trash,
            _ => Filter.All
        };
        if (initialized) Refresh();
    }

    private bool initialized;

    private void OnSearchChanged(object sender, TextChangedEventArgs e) { if (initialized) Refresh(); }

    private void OnSortChanged(object sender, SelectionChangedEventArgs e) { if (initialized) Refresh(); }

    // ----- Commands -----

    private void OnNewNoteClick(object sender, RoutedEventArgs e) => host.CreateNote();

    private void OnShowAllClick(object sender, RoutedEventArgs e) => host.ShowAllNotes();

    private void OnHideAllClick(object sender, RoutedEventArgs e) => host.HideAllNotes();

    private void OnSettingsClick(object sender, RoutedEventArgs e) => ShowSettings();

    private void OnNewAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        host.CreateNote();
        args.Handled = true;
    }

    private void OnFindAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        SearchBox.Focus(FocusState.Keyboard);
        SearchBox.SelectAll();
        args.Handled = true;
    }

    private void OnItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not NoteItem item) return;
        if (item.Note.IsTrashed)
            ShowMessage(new AppMessage("Restore this note to open it.", false, "Restore", () => host.Restore(item.Note)));
        else
            host.OpenNote(item.Note);
    }

    private void OnGridKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (NoteGrid.SelectedItem is not NoteItem item) return;
        if (e.Key == VirtualKey.Enter && !item.Note.IsTrashed)
        {
            host.OpenNote(item.Note);
            e.Handled = true;
        }
        else if (e.Key == VirtualKey.Delete)
        {
            if (item.Note.IsTrashed) _ = ConfirmDeleteAsync(item.Note);
            else host.MoveToTrash(item.Note);
            e.Handled = true;
        }
    }

    private void OnFavoriteClick(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is NoteItem item) host.ToggleFavorite(item.Note);
    }

    private void OnMoreClick(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is NoteItem item)
            BuildMenu(item).ShowAt((FrameworkElement)sender);
    }

    private void OnGridRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is NoteItem item)
        {
            NoteGrid.SelectedItem = item;
            BuildMenu(item).ShowAt((FrameworkElement)sender, e.GetPosition((UIElement)sender));
            e.Handled = true;
        }
    }

    private MenuFlyout BuildMenu(NoteItem item)
    {
        var note = item.Note;
        var menu = new MenuFlyout();
        MenuFlyoutItem Entry(string text, string glyph, Action action)
        {
            var entry = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets") } };
            entry.Click += (_, _) => action();
            return entry;
        }

        if (note.IsTrashed)
        {
            menu.Items.Add(Entry("Restore", "\uE777", () => host.Restore(note)));
            menu.Items.Add(Entry("Delete permanently", "\uE74D", () => _ = ConfirmDeleteAsync(note)));
            return menu;
        }
        menu.Items.Add(Entry(item.IsOpen ? "Show note" : "Open note", "\uE8A7", () => host.OpenNote(note)));
        menu.Items.Add(Entry(note.IsFavorite ? "Remove from favorites" : "Add to favorites", note.IsFavorite ? "\uE734" : "\uE735", () => host.ToggleFavorite(note)));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Entry("Duplicate", "\uE8C8", () => host.Duplicate(note)));
        menu.Items.Add(Entry("Copy text", "\uE8C8", () => CopyText(note)));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Entry("Move to trash", "\uE74D", () => host.MoveToTrash(note)));
        return menu;
    }

    private void CopyText(Note note)
    {
        var package = new DataPackage();
        package.SetText(note.Text);
        Clipboard.SetContent(package);
        ShowMessage(new AppMessage("Note text copied.", false));
    }

    // ----- Dialogs and messages -----

    private async Task ConfirmDeleteAsync(Note note)
    {
        if (!await ConfirmAsync("Delete this note permanently?", "This can't be undone.", "Delete")) return;
        host.DeletePermanently(note);
    }

    private async void OnEmptyTrashClick(object sender, RoutedEventArgs e)
    {
        if (await ConfirmAsync("Empty the trash?", "All notes in the trash will be deleted permanently. This can't be undone.", "Empty trash"))
            host.EmptyTrash();
    }

    private async Task<bool> ConfirmAsync(string title, string detail, string primary)
    {
        if (dialogOpen) return false;
        dialogOpen = true;
        try
        {
            var dialog = new ContentDialog
            {
                XamlRoot = Root.XamlRoot, Title = title, Content = detail,
                PrimaryButtonText = primary, CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close
            };
            return await dialog.ShowAsync() == ContentDialogResult.Primary;
        }
        finally
        {
            dialogOpen = false;
        }
    }

    public async void ShowSettings()
    {
        if (dialogOpen) return;
        dialogOpen = true;
        try
        {
            await new SettingsDialog(host, Root.XamlRoot).ShowAsync();
        }
        finally
        {
            dialogOpen = false;
        }
    }

    private void ShowMessage(AppMessage message)
    {
        bannerTimer.Stop();
        Banner.Severity = message.IsError ? InfoBarSeverity.Error : InfoBarSeverity.Success;
        Banner.Message = message.Text;
        if (message.ActionLabel is not null && message.Action is not null)
        {
            var button = new Button { Content = message.ActionLabel };
            button.Click += (_, _) => { Banner.IsOpen = false; message.Action(); };
            Banner.ActionButton = button;
        }
        else
        {
            Banner.ActionButton = null;
        }
        Banner.IsOpen = true;
        if (!message.IsError) bannerTimer.Start();
    }
}
