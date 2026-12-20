using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Graphics;
using Windows.System;
using Windows.UI.ViewManagement;
using Color = Windows.UI.Color;

namespace iStick;

internal sealed class NoteWindow : Window
{
    private const int MinWidth = 180;
    private const int MinHeight = 160;
    private const int DefaultWidth = 300;
    private const int DefaultHeight = 320;
    private const int TitleBarHeight = 32;
    private const int CaptionButtonWidth = 46;

    private static readonly Color Ink = NoteStyles.Ink;
    private static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    private readonly AppHost host;
    private readonly NoteStore store;
    private readonly Note note;
    private readonly IntPtr hwnd;
    private readonly Grid root = new() { RequestedTheme = ElementTheme.Light };
    private readonly Grid titleBar = new() { Height = TitleBarHeight };
    private readonly Grid gripLayer = new() { };
    private readonly Grid bottomBar = new() { MinHeight = 30 };
    private readonly StackPanel formatBar = new() { Orientation = Orientation.Horizontal, Spacing = 2 };
    private readonly RichEditBox editor = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
    private readonly Polygon flap = new() { IsHitTestVisible = false, Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = new SolidColorBrush(NoteStyles.Rgb(0xA00000)), VerticalAlignment = VerticalAlignment.Center };
    private readonly Button retry = new() { Content = "Retry save", Visibility = Visibility.Collapsed };
    private readonly Dictionary<string, FontIcon> swatchChecks = new();
    private readonly Dictionary<string, FontIcon> shapeChecks = new();
    private readonly ToggleButton pin = new();
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer saveTimer;
    private bool ready;
    private bool dirty;
    private bool contentChanged;
    private bool skipClosingSave;
    private bool pointerInside;
    private bool windowActive;
    private bool styleFlyoutOpen;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer hoverTimer;

    public NoteWindow(AppHost host, NoteStore store, Note note, int cascade = 0)
    {
        this.host = host;
        this.store = store;
        this.note = note;
        bool isNew = note.X == int.MinValue || note.Y == int.MinValue;
        note.Color = NoteStyles.Normalize(note.Color);
        note.Shape = NoteShapes.Normalize(note.Shape);
        Title = "iStick note";
        hwnd = Win32Interop.GetWindowFromWindowId(AppWindow.Id);
        AppWindow.IsShownInSwitchers = false;
        ExtendsContentIntoTitleBar = true;
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.PreferredMinimumWidth = MinWidth;
            presenter.PreferredMinimumHeight = MinHeight;
        }
        saveTimer = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
        saveTimer.Interval = TimeSpan.FromMilliseconds(500);
        saveTimer.IsRepeating = false;
        saveTimer.Tick += (_, _) => SaveNow();
        hoverTimer = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
        hoverTimer.Interval = TimeSpan.FromMilliseconds(80);
        hoverTimer.Tick += (_, _) => UpdateHover();

        ConfigureResources();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        BuildTitleBar();
        root.Children.Add(titleBar);

        ConfigureEditor();
        Grid.SetRow(editor, 1);
        root.Children.Add(editor);

        BuildBottomBar();
        Grid.SetRow(bottomBar, 2);
        root.Children.Add(bottomBar);

        flap.Points = [new Windows.Foundation.Point(0, NoteShapes.FoldSize), new Windows.Foundation.Point(NoteShapes.FoldSize, 0), new Windows.Foundation.Point(0, 0)];
        flap.Width = flap.Height = NoteShapes.FoldSize;
        Grid.SetRowSpan(flap, 3);
        root.Children.Add(flap);

        BuildGrips();
        root.Children.Add(gripLayer);

        Content = root;
        SetTitleBar(titleBar);
        root.PointerEntered += (_, _) => { pointerInside = true; UpdateChrome(); };
        root.PointerExited += (_, _) => { pointerInside = false; UpdateChrome(); };
        RestoreBounds(isNew, cascade);
        ApplyAppearance();
        AppWindow.Changed += OnWindowChanged;
        AppWindow.Closing += OnClosing;
        Activated += (_, args) =>
        {
            windowActive = args.WindowActivationState != WindowActivationState.Deactivated;
            if (AppWindow.Presenter is OverlappedPresenter p) p.IsAlwaysOnTop = note.IsPinned;
            UpdateChrome();
        };
        if (isNew) root.Loaded += (_, _) => editor.Focus(FocusState.Programmatic);
        ready = true;
        if (isNew) MarkChanged();
        UpdateChrome();
        if (AppWindow.Presenter is OverlappedPresenter windowPresenter)
            windowPresenter.IsAlwaysOnTop = note.IsPinned;
        ApplyTransparency();
    }

    public bool IsWindowVisible => AppWindow.IsVisible;

    public void BringToFront()
    {
        if (AppWindow.Presenter is OverlappedPresenter presenter && presenter.State == OverlappedPresenterState.Minimized)
            presenter.Restore();
        AppWindow.Show();
        Activate();
        NativeMethods.SetForegroundWindow(hwnd);
        ApplyTransparency();
    }

    public void HideWindow()
    {
        AppWindow.Hide();
        ApplyTransparency();
    }

    /// <summary>
    /// Applies the "fade notes when not hovered" setting. The pointer is polled rather than tracked with
    /// XAML events because the title bar is a non-client area that does not raise pointer events.
    /// </summary>
    public void ApplyTransparency()
    {
        bool fading = host.Settings.IdleAlpha < 255;
        if (fading && AppWindow.IsVisible)
        {
            hoverTimer.Start();
            UpdateHover();
            return;
        }
        hoverTimer.Stop();
        SetWindowAlpha(255);
    }

    private void UpdateHover()
    {
        bool over = styleFlyoutOpen;
        if (!over && NativeMethods.GetCursorPos(out POINT cursor))
        {
            IntPtr under = NativeMethods.WindowFromPoint(cursor);
            over = under != IntPtr.Zero && NativeMethods.GetAncestor(under, NativeMethods.GA_ROOT) == hwnd;
        }
        SetWindowAlpha(over ? (byte)255 : host.Settings.IdleAlpha);
    }

    private byte appliedAlpha = 255;

    private void SetWindowAlpha(byte alpha)
    {
        if (alpha == appliedAlpha) return;
        appliedAlpha = alpha;
        long style = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        if (alpha == 255)
        {
            NativeMethods.SetLayeredWindowAttributes(hwnd, 0, 255, NativeMethods.LWA_ALPHA);
            NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, (IntPtr)(style & ~NativeMethods.WS_EX_LAYERED));
            return;
        }
        if ((style & NativeMethods.WS_EX_LAYERED) == 0)
            NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, (IntPtr)(style | NativeMethods.WS_EX_LAYERED));
        NativeMethods.SetLayeredWindowAttributes(hwnd, 0, alpha, NativeMethods.LWA_ALPHA);
    }

    private static SolidColorBrush Brush(Color color) => NoteStyles.Brush(color);

    private void ConfigureResources()
    {
        var hover = Brush(ColorHelper.FromArgb(0x22, 0, 0, 0));
        var pressed = Brush(ColorHelper.FromArgb(0x33, 0, 0, 0));
        var checkedBrush = Brush(ColorHelper.FromArgb(0x2A, 0, 0, 0));
        var checkedHover = Brush(ColorHelper.FromArgb(0x38, 0, 0, 0));
        var clear = Brush(Colors.Transparent);
        var ink = Brush(Ink);
        foreach (var kind in new[] { "Button", "ToggleButton" })
        {
            root.Resources[$"{kind}BackgroundPointerOver"] = hover;
            root.Resources[$"{kind}BackgroundPressed"] = pressed;
            root.Resources[$"{kind}BorderBrushPointerOver"] = clear;
            root.Resources[$"{kind}BorderBrushPressed"] = clear;
            root.Resources[$"{kind}ForegroundPointerOver"] = ink;
            root.Resources[$"{kind}ForegroundPressed"] = ink;
        }
        root.Resources["ToggleButtonBackgroundChecked"] = checkedBrush;
        root.Resources["ToggleButtonBackgroundCheckedPointerOver"] = checkedHover;
        root.Resources["ToggleButtonBackgroundCheckedPressed"] = pressed;
        root.Resources["ToggleButtonBorderBrushChecked"] = clear;
        root.Resources["ToggleButtonBorderBrushCheckedPointerOver"] = clear;
        root.Resources["ToggleButtonBorderBrushCheckedPressed"] = clear;
        root.Resources["ToggleButtonForegroundChecked"] = ink;
        root.Resources["ToggleButtonForegroundCheckedPointerOver"] = ink;
        root.Resources["ToggleButtonForegroundCheckedPressed"] = ink;
    }

    private void BuildTitleBar()
    {
        titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(CaptionButtonWidth) });

        var left = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(IconButton(new Button(), "\uE710", "New note", () => host.CreateNote()));
        left.Children.Add(IconButton(new Button(), "\uE71D", "Open notes manager", () => host.ShowManager()));
        titleBar.Children.Add(left);

        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(BuildStylePicker());
        IconButton(pin, "\uE718", "Keep note on top", null);
        pin.IsChecked = note.IsPinned;
        pin.Click += (_, _) =>
        {
            note.IsPinned = pin.IsChecked == true;
            if (AppWindow.Presenter is OverlappedPresenter p) p.IsAlwaysOnTop = note.IsPinned;
            UpdatePinGlyph();
            MarkChanged();
        };
        UpdatePinGlyph();
        right.Children.Add(pin);
        Grid.SetColumn(right, 2);
        titleBar.Children.Add(right);
    }

    private void UpdatePinGlyph()
    {
        bool pinned = pin.IsChecked == true;
        ((FontIcon)pin.Content).Glyph = pinned ? "\uE77A" : "\uE718";
        string name = pinned ? "Stop keeping note on top" : "Keep note on top";
        AutomationProperties.SetName(pin, name);
        ToolTipService.SetToolTip(pin, name);
    }

    private Button BuildStylePicker()
    {
        var panel = new StackPanel { Spacing = 8, MinWidth = 190 };
        var flyout = new Flyout { Content = panel, ShouldConstrainToRootBounds = false };
        flyout.Opened += (_, _) => { styleFlyoutOpen = true; UpdateHover(); };
        flyout.Closed += (_, _) => styleFlyoutOpen = false;
        var presenterStyle = new Style(typeof(FlyoutPresenter));
        presenterStyle.Setters.Add(new Setter(FrameworkElement.RequestedThemeProperty, ElementTheme.Light));
        flyout.FlyoutPresenterStyle = presenterStyle;

        panel.Children.Add(SectionLabel("Color"));
        var swatches = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var (name, body, header) in NoteStyles.Palette)
        {
            var check = new FontIcon { Glyph = "\uE73E", FontFamily = IconFont, FontSize = 14, Foreground = Brush(Ink), Visibility = Visibility.Collapsed };
            swatchChecks[name] = check;
            var swatch = new Button
            {
                Width = 30, Height = 30, MinWidth = 0, MinHeight = 0, Padding = new Thickness(0),
                CornerRadius = new CornerRadius(15), Background = Brush(body),
                BorderBrush = Brush(header), BorderThickness = new Thickness(2), Content = check
            };
            foreach (var state in new[] { "PointerOver", "Pressed" })
            {
                swatch.Resources[$"ButtonBackground{state}"] = Brush(body);
                swatch.Resources[$"ButtonBorderBrush{state}"] = Brush(header);
                swatch.Resources[$"ButtonForeground{state}"] = Brush(Ink);
            }
            AutomationProperties.SetName(swatch, $"{name} note");
            ToolTipService.SetToolTip(swatch, name);
            swatch.Click += (_, _) =>
            {
                note.Color = name;
                ApplyAppearance();
                MarkChanged();
            };
            swatches.Children.Add(swatch);
        }
        panel.Children.Add(swatches);

        panel.Children.Add(SectionLabel("Shape"));
        foreach (var shape in NoteShapes.All)
        {
            var check = new FontIcon { Glyph = "\uE73E", FontFamily = IconFont, FontSize = 14, Visibility = Visibility.Collapsed };
            shapeChecks[shape.Id] = check;
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new TextBlock { Text = shape.Label, VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(check, 1);
            row.Children.Add(check);
            var button = new Button
            {
                Content = row, HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, Background = Brush(Colors.Transparent),
                BorderThickness = new Thickness(0), Padding = new Thickness(10, 6, 10, 6)
            };
            AutomationProperties.SetName(button, $"{shape.Label} shape");
            button.Click += (_, _) =>
            {
                note.Shape = shape.Id;
                ApplyAppearance();
                MarkChanged();
            };
            panel.Children.Add(button);
        }

        var picker = IconButton(new Button(), "\uE790", "Note color and shape", null);
        picker.Flyout = flyout;
        return picker;
    }

    private static TextBlock SectionLabel(string text) =>
        new() { Text = text, FontSize = 12, Opacity = 0.7, Margin = new Thickness(2, 2, 0, 0) };

    private static T IconButton<T>(T button, string glyph, string name, Action? action) where T : ButtonBase
    {
        button.Content = new FontIcon { Glyph = glyph, FontFamily = IconFont, FontSize = 14 };
        button.Width = 32;
        button.Height = 28;
        button.MinWidth = 0;
        button.MinHeight = 0;
        button.Padding = new Thickness(0);
        button.Background = Brush(Colors.Transparent);
        button.BorderThickness = new Thickness(0);
        button.CornerRadius = new CornerRadius(4);
        AutomationProperties.SetName(button, name);
        ToolTipService.SetToolTip(button, name);
        if (action is not null) button.Click += (_, _) => action();
        return button;
    }

    private void ConfigureEditor()
    {
        var clear = Brush(Colors.Transparent);
        foreach (var key in new[]
        {
            "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused",
            "TextControlBorderBrush", "TextControlBorderBrushPointerOver", "TextControlBorderBrushFocused"
        })
            editor.Resources[key] = clear;
        editor.Resources["TextControlBorderThemeThickness"] = new Thickness(0);
        editor.Resources["TextControlBorderThemeThicknessFocused"] = new Thickness(0);
        editor.Background = clear;
        editor.BorderThickness = new Thickness(0);
        editor.CornerRadius = new CornerRadius(0);
        editor.Padding = new Thickness(14, 10, 14, 6);
        editor.FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        editor.FontSize = 16;
        editor.PlaceholderText = "Take a note…";
        editor.IsSpellCheckEnabled = true;
        AutomationProperties.SetName(editor, "Note text");
        if (!string.IsNullOrEmpty(note.Rtf))
        {
            editor.Document.SetText(TextSetOptions.FormatRtf, note.Rtf);
            // Notes saved while the app used the system theme can carry a white default text color.
            if (!new AccessibilitySettings().HighContrast)
                editor.Document.GetRange(0, TextConstants.MaxUnitCount).CharacterFormat.ForegroundColor = Ink;
        }
        editor.TextChanged += (_, _) =>
        {
            if (!ready) return;
            if (CaptureContent()) contentChanged = true;
            MarkChanged();
            host.NoteChanged();
        };
        AddShortcut(VirtualKey.B, ToggleBold);
        AddShortcut(VirtualKey.I, ToggleItalic);
        AddShortcut(VirtualKey.U, ToggleUnderline);
    }

    private void BuildBottomBar()
    {
        bottomBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bottomBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bottomBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        formatBar.Children.Add(IconButton(new Button(), "\uE8DD", "Bold (Ctrl+B)", ToggleBold));
        formatBar.Children.Add(IconButton(new Button(), "\uE8DB", "Italic (Ctrl+I)", ToggleItalic));
        formatBar.Children.Add(IconButton(new Button(), "\uE8DC", "Underline (Ctrl+U)", ToggleUnderline));
        formatBar.Children.Add(IconButton(new Button(), "\uEDE0", "Strikethrough", ToggleStrike));
        formatBar.Children.Add(IconButton(new Button(), "\uE8FD", "Toggle bullet list", ToggleBullets));
        formatBar.OpacityTransition = new ScalarTransition();
        bottomBar.Children.Add(formatBar);

        status.Margin = new Thickness(8, 0, 8, 0);
        Grid.SetColumn(status, 1);
        bottomBar.Children.Add(status);
        retry.Click += (_, _) => SaveNow();
        Grid.SetColumn(retry, 2);
        bottomBar.Children.Add(retry);
    }

    // The formatting bar stays out of the way until the note is hovered, active, or reporting a save problem.
    private void UpdateChrome()
    {
        bool show = pointerInside || windowActive || retry.Visibility == Visibility.Visible;
        formatBar.Opacity = show ? 1 : 0;
    }

    private void AddShortcut(VirtualKey key, Action action)
    {
        var shortcut = new KeyboardAccelerator { Key = key, Modifiers = VirtualKeyModifiers.Control };
        shortcut.Invoked += (_, args) => { action(); args.Handled = true; };
        editor.KeyboardAccelerators.Add(shortcut);
    }

    private void ToggleBold() { var f = editor.Document.Selection.CharacterFormat; f.Bold = f.Bold == FormatEffect.On ? FormatEffect.Off : FormatEffect.On; FormattingChanged(); }
    private void ToggleItalic() { var f = editor.Document.Selection.CharacterFormat; f.Italic = f.Italic == FormatEffect.On ? FormatEffect.Off : FormatEffect.On; FormattingChanged(); }
    private void ToggleStrike() { var f = editor.Document.Selection.CharacterFormat; f.Strikethrough = f.Strikethrough == FormatEffect.On ? FormatEffect.Off : FormatEffect.On; FormattingChanged(); }
    private void ToggleUnderline() { var f = editor.Document.Selection.CharacterFormat; f.Underline = f.Underline == UnderlineType.Single ? UnderlineType.None : UnderlineType.Single; FormattingChanged(); }
    private void ToggleBullets() { var f = editor.Document.Selection.ParagraphFormat; f.ListType = f.ListType == MarkerType.Bullet ? MarkerType.None : MarkerType.Bullet; FormattingChanged(); }
    private void FormattingChanged() { CaptureContent(); contentChanged = true; MarkChanged(); editor.Focus(FocusState.Programmatic); }

    private void ApplyAppearance()
    {
        bool highContrast = new AccessibilitySettings().HighContrast;
        string shape = NoteShapes.Normalize(note.Shape);
        bool scroll = shape == NoteShapes.Scroll;
        var titleBarSettings = AppWindow.TitleBar;

        if (highContrast)
        {
            root.RequestedTheme = ElementTheme.Default;
            root.Background = ThemeBrush("ApplicationPageBackgroundThemeBrush");
            titleBar.Background = root.Background;
            bottomBar.Background = null;
            editor.ClearValue(Control.ForegroundProperty);
            titleBarSettings.ButtonBackgroundColor = null;
            titleBarSettings.ButtonInactiveBackgroundColor = null;
            titleBarSettings.ButtonForegroundColor = null;
            titleBarSettings.ButtonInactiveForegroundColor = null;
            titleBarSettings.ButtonHoverBackgroundColor = null;
            titleBarSettings.ButtonHoverForegroundColor = null;
            titleBarSettings.ButtonPressedBackgroundColor = null;
            titleBarSettings.ButtonPressedForegroundColor = null;
            flap.Fill = ThemeBrush("ApplicationPageBackgroundThemeBrush");
            flap.Stroke = ThemeBrush("SystemControlForegroundBaseHighBrush");
        }
        else
        {
            var (body, header) = NoteStyles.Colors(note.Color);
            Brush headerBrush = scroll ? RollBrush(header) : Brush(header);
            root.RequestedTheme = ElementTheme.Light;
            root.Background = Brush(body);
            titleBar.Background = headerBrush;
            bottomBar.Background = scroll ? RollBrush(header) : null;
            editor.Foreground = Brush(Ink);
            flap.Fill = Brush(NoteStyles.Shade(header, 0.9));
            flap.Stroke = Brush(NoteStyles.Shade(header, 0.72));
            flap.StrokeThickness = 1;
            titleBarSettings.ButtonBackgroundColor = Colors.Transparent;
            titleBarSettings.ButtonInactiveBackgroundColor = Colors.Transparent;
            titleBarSettings.ButtonForegroundColor = Ink;
            titleBarSettings.ButtonInactiveForegroundColor = NoteStyles.Rgb(0x5A5A5A);
            titleBarSettings.ButtonHoverBackgroundColor = NoteStyles.Rgb(0xC42B1C);
            titleBarSettings.ButtonHoverForegroundColor = Colors.White;
            titleBarSettings.ButtonPressedBackgroundColor = NoteStyles.Rgb(0xA0221A);
            titleBarSettings.ButtonPressedForegroundColor = Colors.White;
        }

        flap.Visibility = shape == NoteShapes.Folded ? Visibility.Visible : Visibility.Collapsed;
        editor.Margin = scroll ? new Thickness(NoteShapes.ScrollInset, 0, NoteShapes.ScrollInset, 0) : new Thickness(0);
        bottomBar.Padding = scroll ? new Thickness(14, 0, 14, 0) : new Thickness(0);
        bottomBar.Height = scroll ? NoteShapes.ScrollBottomHeight : double.NaN;
        bottomBar.Margin = shape switch
        {
            NoteShapes.Scroll => new Thickness(0),
            NoteShapes.Rounded => new Thickness(14, 0, 14, 8),
            NoteShapes.Folded => new Thickness(6, 0, 8 + NoteShapes.FoldSize, 6),
            NoteShapes.Torn => new Thickness(6, 0, 8, 6 + NoteShapes.TornDepth),
            _ => new Thickness(6, 0, 8, 6)
        };

        foreach (var (name, check) in swatchChecks)
            check.Visibility = name == note.Color ? Visibility.Visible : Visibility.Collapsed;
        foreach (var (id, check) in shapeChecks)
            check.Visibility = id == shape ? Visibility.Visible : Visibility.Collapsed;
        ApplyRegion();
    }

    // A cylinder-like gradient used for the rolled ends of the scroll shape.
    private static LinearGradientBrush RollBrush(Color header) => new()
    {
        StartPoint = new Windows.Foundation.Point(0, 0),
        EndPoint = new Windows.Foundation.Point(0, 1),
        GradientStops =
        {
            new GradientStop { Color = NoteStyles.Shade(header, 1.08), Offset = 0 },
            new GradientStop { Color = header, Offset = 0.4 },
            new GradientStop { Color = NoteStyles.Shade(header, 0.8), Offset = 1 }
        }
    };

    private static Brush? ThemeBrush(string key) =>
        Application.Current.Resources.TryGetValue(key, out var value) ? value as Brush : null;

    private double Scale => Math.Max(96, NativeMethods.GetDpiForWindow(hwnd)) / 96.0;

    private void ApplyRegion()
    {
        NoteShapes.Apply(hwnd, note.Shape, Scale);
        gripLayer.Visibility = NoteShapes.Normalize(note.Shape) == NoteShapes.Classic ? Visibility.Collapsed : Visibility.Visible;
    }

    // Shaped notes are clipped to their visible frame, which removes Windows' invisible resize border,
    // so they get their own resize grips along the left, right and bottom edges.
    private void BuildGrips()
    {
        Grid.SetRow(gripLayer, 1);
        Grid.SetRowSpan(gripLayer, 2);
        gripLayer.Visibility = Visibility.Collapsed;
        const double edge = 6, corner = 14;
        void Add(ResizeEdges edges, HorizontalAlignment h, VerticalAlignment v, double width, double height, Thickness margin, InputSystemCursorShape cursor)
        {
            var grip = new ResizeGrip(edges, cursor)
            {
                HorizontalAlignment = h, VerticalAlignment = v, Margin = margin,
                Width = width, Height = height
            };
            grip.PointerPressed += OnGripPressed;
            grip.PointerMoved += OnGripMoved;
            grip.PointerReleased += OnGripReleased;
            grip.PointerCanceled += OnGripReleased;
            gripLayer.Children.Add(grip);
        }
        Add(ResizeEdges.Left, HorizontalAlignment.Left, VerticalAlignment.Stretch, edge, double.NaN, new Thickness(0, 0, 0, corner), InputSystemCursorShape.SizeWestEast);
        Add(ResizeEdges.Right, HorizontalAlignment.Right, VerticalAlignment.Stretch, edge, double.NaN, new Thickness(0, 0, 0, corner), InputSystemCursorShape.SizeWestEast);
        Add(ResizeEdges.Bottom, HorizontalAlignment.Stretch, VerticalAlignment.Bottom, double.NaN, edge, new Thickness(corner, 0, corner, 0), InputSystemCursorShape.SizeNorthSouth);
        Add(ResizeEdges.Left | ResizeEdges.Bottom, HorizontalAlignment.Left, VerticalAlignment.Bottom, corner, corner, new Thickness(0), InputSystemCursorShape.SizeNortheastSouthwest);
        Add(ResizeEdges.Right | ResizeEdges.Bottom, HorizontalAlignment.Right, VerticalAlignment.Bottom, corner, corner, new Thickness(0), InputSystemCursorShape.SizeNorthwestSoutheast);
    }

    [Flags]
    private enum ResizeEdges { None = 0, Left = 1, Right = 2, Bottom = 4 }

    private sealed class ResizeGrip : Grid
    {
        public ResizeGrip(ResizeEdges edges, InputSystemCursorShape cursor)
        {
            Edges = edges;
            Background = new SolidColorBrush(Colors.Transparent);
            ProtectedCursor = InputSystemCursor.Create(cursor);
        }

        public ResizeEdges Edges { get; }
    }

    private ResizeEdges activeEdges;
    private POINT dragOrigin;
    private RectInt32 dragStart;

    private void OnGripPressed(object sender, PointerRoutedEventArgs e)
    {
        var grip = (ResizeGrip)sender;
        if (!grip.CapturePointer(e.Pointer)) return;
        NativeMethods.GetCursorPos(out dragOrigin);
        dragStart = new RectInt32(AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height);
        activeEdges = grip.Edges;
        e.Handled = true;
    }

    private void OnGripMoved(object sender, PointerRoutedEventArgs e)
    {
        if (activeEdges == ResizeEdges.None) return;
        NativeMethods.GetCursorPos(out POINT now);
        int dx = now.X - dragOrigin.X, dy = now.Y - dragOrigin.Y;
        int minWidth = (int)(MinWidth * Scale), minHeight = (int)(MinHeight * Scale);
        int x = dragStart.X, width = dragStart.Width, height = dragStart.Height;
        if (activeEdges.HasFlag(ResizeEdges.Right)) width = Math.Max(minWidth, dragStart.Width + dx);
        if (activeEdges.HasFlag(ResizeEdges.Left))
        {
            width = Math.Max(minWidth, dragStart.Width - dx);
            x = dragStart.X + dragStart.Width - width;
        }
        if (activeEdges.HasFlag(ResizeEdges.Bottom)) height = Math.Max(minHeight, dragStart.Height + dy);
        AppWindow.MoveAndResize(new RectInt32(x, dragStart.Y, width, height));
        e.Handled = true;
    }

    private void OnGripReleased(object sender, PointerRoutedEventArgs e)
    {
        if (activeEdges == ResizeEdges.None) return;
        activeEdges = ResizeEdges.None;
        ((UIElement)sender).ReleasePointerCapture(e.Pointer);
        MarkChanged();
    }

    private void RestoreBounds(bool isNew, int cascade)
    {
        double scale = Scale;
        int width = isNew ? (int)(DefaultWidth * scale) : note.Width;
        int height = isNew ? (int)(DefaultHeight * scale) : note.Height;
        width = Math.Max((int)(MinWidth * scale), width);
        height = Math.Max((int)(MinHeight * scale), height);
        var desired = new RectInt32(note.X, note.Y, width, height);
        var work = (isNew ? DisplayArea.Primary : DisplayArea.GetFromRect(desired, DisplayAreaFallback.Nearest)).WorkArea;
        width = Math.Min(width, work.Width);
        height = Math.Min(height, work.Height);
        int offset = (int)(cascade % 8 * 32 * scale);
        int x = isNew ? work.X + (work.Width - width) / 2 + offset : note.X;
        int y = isNew ? work.Y + (work.Height - height) / 2 + offset : note.Y;
        x = Math.Clamp(x, work.X, work.X + work.Width - width);
        y = Math.Clamp(y, work.Y, work.Y + work.Height - height);
        AppWindow.MoveAndResize(new RectInt32(x, y, width, height));
        (note.X, note.Y, note.Width, note.Height) = (x, y, width, height);
    }

    private void OnWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (!ready || (!args.DidPositionChange && !args.DidSizeChange)) return;
        if (args.DidSizeChange) ApplyRegion();
        if (sender.Presenter is OverlappedPresenter presenter && presenter.State != OverlappedPresenterState.Restored) return;
        note.X = sender.Position.X;
        note.Y = sender.Position.Y;
        note.Width = sender.Size.Width;
        note.Height = sender.Size.Height;
        MarkChanged();
    }

    /// <summary>Copies editor content into the note and returns whether the plain text changed.</summary>
    private bool CaptureContent()
    {
        editor.Document.GetText(TextGetOptions.FormatRtf, out string rtf);
        editor.Document.GetText(TextGetOptions.None, out string text);
        text = text.TrimEnd('\r', '\n');
        bool textChanged = text != note.Text;
        note.Rtf = rtf;
        note.Text = text;
        return textChanged;
    }

    internal void MarkChanged()
    {
        if (!ready) return;
        dirty = true;
        saveTimer.Stop();
        saveTimer.Start();
    }

    internal bool SaveNow()
    {
        saveTimer.Stop();
        if (!dirty) return true;
        try
        {
            // Moving, pinning or recoloring a note should not change its "last edited" time.
            if (contentChanged) note.UpdatedAt = DateTimeOffset.UtcNow.ToString("O");
            store.Save(note);
            dirty = false;
            contentChanged = false;
            status.Text = "";
            retry.Visibility = Visibility.Collapsed;
            UpdateChrome();
            host.NoteChanged();
            return true;
        }
        catch (Exception ex)
        {
            status.Text = $"Changes are not saved: {ex.Message}";
            retry.Visibility = Visibility.Visible;
            UpdateChrome();
            return false;
        }
    }

    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (!skipClosingSave)
        {
            note.IsOpen = false;
            dirty = true;
            if (!SaveNow())
            {
                note.IsOpen = true;
                args.Cancel = true;
                return;
            }
        }
        saveTimer.Stop();
        hoverTimer.Stop();
        host.NoteWindowClosed(note);
    }

    internal void CloseWithoutSaving()
    {
        skipClosingSave = true;
        Close();
    }
}
