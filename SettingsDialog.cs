using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace iStick;

internal sealed class SettingsDialog : ContentDialog
{
    private readonly AppHost host;
    private readonly ToggleSwitch tray = new() { Header = "Keep running in the system tray", OnContent = "Closing the Notes Manager hides it; use the tray icon to bring it back", OffContent = "Closing the Notes Manager exits iStick" };
    private readonly ToggleSwitch startup = new() { Header = "Start when I sign in", OnContent = "iStick starts quietly in the tray", OffContent = "Off" };
    private readonly ToggleSwitch efficiency = new() { Header = "Efficiency mode while idle", OnContent = "Use less CPU and power while every window is hidden", OffContent = "Off" };
    private readonly ToggleSwitch hotkeyEnabled = new() { Header = "Quick note shortcut", OnContent = "On", OffContent = "Off" };
    private readonly CheckBox control = new() { Content = "Ctrl", MinWidth = 0 };
    private readonly CheckBox alt = new() { Content = "Alt", MinWidth = 0 };
    private readonly CheckBox shift = new() { Content = "Shift", MinWidth = 0 };
    private readonly CheckBox win = new() { Content = "Win", MinWidth = 0 };
    private readonly ComboBox key = new() { MinWidth = 90 };
    private readonly TextBlock preview = new() { Opacity = 0.7 };
    private readonly ComboBox color = new() { MinWidth = 150, Header = "Default color" };
    private readonly ComboBox shape = new() { MinWidth = 150, Header = "Default shape" };
    private readonly ToggleSwitch fade = new() { Header = "Fade notes when not hovered", OnContent = "Notes turn see-through until the pointer is over them", OffContent = "Notes stay fully opaque" };
    private readonly Slider opacity = new() { Header = "Opacity when not hovered", Minimum = AppSettings.MinIdleOpacityPercent, Maximum = AppSettings.MaxIdleOpacityPercent, StepFrequency = 5, TickFrequency = 10, TickPlacement = Microsoft.UI.Xaml.Controls.Primitives.TickPlacement.BottomRight };
    private readonly TextBlock opacityValue = new() { Opacity = 0.7 };
    private readonly StackPanel fadePanel = new() { Spacing = 4 };
    private readonly InfoBar error = new() { Severity = InfoBarSeverity.Error, IsOpen = false, IsClosable = false };
    private readonly StackPanel shortcutPanel = new() { Spacing = 8 };

    public SettingsDialog(AppHost host, XamlRoot xamlRoot)
    {
        this.host = host;
        XamlRoot = xamlRoot;
        Title = "Settings";
        PrimaryButtonText = "Save";
        CloseButtonText = "Cancel";
        DefaultButton = ContentDialogButton.Primary;

        var settings = host.Settings;
        tray.IsOn = settings.KeepRunningInTray;
        tray.IsEnabled = host.TrayAvailable;
        if (!host.TrayAvailable) tray.OffContent = "The tray icon isn't available right now, so closing the manager exits iStick";
        startup.IsOn = StartupRegistration.IsEnabled();
        efficiency.IsOn = settings.EfficiencyMode;
        hotkeyEnabled.IsOn = settings.HotkeyEnabled;
        control.IsChecked = (settings.Hotkey.Modifiers & HotkeyGesture.Control) != 0;
        alt.IsChecked = (settings.Hotkey.Modifiers & HotkeyGesture.Alt) != 0;
        shift.IsChecked = (settings.Hotkey.Modifiers & HotkeyGesture.Shift) != 0;
        win.IsChecked = (settings.Hotkey.Modifiers & HotkeyGesture.Win) != 0;
        foreach (uint code in HotkeyGesture.AvailableKeys) key.Items.Add(new ComboBoxItem { Content = HotkeyGesture.KeyName(code), Tag = code });
        key.SelectedIndex = Math.Max(0, HotkeyGesture.AvailableKeys.ToList().IndexOf(settings.Hotkey.Key));
        foreach (var (name, _, _) in NoteStyles.Palette) color.Items.Add(name);
        color.SelectedItem = NoteStyles.Normalize(settings.DefaultColor);
        foreach (var option in NoteShapes.All) shape.Items.Add(option.Label);
        shape.SelectedItem = NoteShapes.Label(settings.DefaultShape);

        fade.IsOn = settings.FadeIdleNotes;
        opacity.Value = settings.IdleOpacityPercent;
        opacity.ThumbToolTipValueConverter = new PercentConverter();
        opacity.ValueChanged += (_, _) => UpdateOpacityLabel();
        fade.Toggled += (_, _) => UpdateOpacityLabel();
        fadePanel.Children.Add(opacity);
        fadePanel.Children.Add(opacityValue);
        UpdateOpacityLabel();

        var modifiers = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        foreach (var box in new[] { control, alt, shift, win })
        {
            box.Checked += (_, _) => UpdatePreview();
            box.Unchecked += (_, _) => UpdatePreview();
            modifiers.Children.Add(box);
        }
        key.SelectionChanged += (_, _) => UpdatePreview();
        var gesture = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        gesture.Children.Add(modifiers);
        gesture.Children.Add(new TextBlock { Text = "+", VerticalAlignment = VerticalAlignment.Center });
        gesture.Children.Add(key);
        shortcutPanel.Children.Add(gesture);
        shortcutPanel.Children.Add(preview);
        hotkeyEnabled.Toggled += (_, _) => shortcutPanel.Visibility = hotkeyEnabled.IsOn ? Visibility.Visible : Visibility.Collapsed;
        shortcutPanel.Visibility = hotkeyEnabled.IsOn ? Visibility.Visible : Visibility.Collapsed;
        UpdatePreview();

        var defaults = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        defaults.Children.Add(color);
        defaults.Children.Add(shape);

        var content = new StackPanel { Spacing = 14, MinWidth = 440 };
        content.Children.Add(tray);
        content.Children.Add(startup);
        content.Children.Add(efficiency);
        content.Children.Add(hotkeyEnabled);
        content.Children.Add(shortcutPanel);
        content.Children.Add(defaults);
        content.Children.Add(fade);
        content.Children.Add(fadePanel);
        content.Children.Add(error);
        Content = new ScrollViewer { Content = content, MaxHeight = 560, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        PrimaryButtonClick += OnSave;
    }

    private void UpdateOpacityLabel()
    {
        fadePanel.Visibility = fade.IsOn ? Visibility.Visible : Visibility.Collapsed;
        opacityValue.Text = $"Idle notes are {opacity.Value:0}% opaque; 100% when you hover over them.";
    }

    private sealed class PercentConverter : Microsoft.UI.Xaml.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language) => $"{(double)value:0}%";
        public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotSupportedException();
    }

    private HotkeyGesture CurrentGesture()
    {
        uint modifiers = 0;
        if (control.IsChecked == true) modifiers |= HotkeyGesture.Control;
        if (alt.IsChecked == true) modifiers |= HotkeyGesture.Alt;
        if (shift.IsChecked == true) modifiers |= HotkeyGesture.Shift;
        if (win.IsChecked == true) modifiers |= HotkeyGesture.Win;
        uint code = (key.SelectedItem as ComboBoxItem)?.Tag is uint value ? value : 'N';
        return new HotkeyGesture(modifiers, code);
    }

    private void UpdatePreview()
    {
        var gesture = CurrentGesture();
        preview.Text = gesture.HasModifier
            ? $"Press {gesture} anywhere to create a note."
            : "Choose at least one modifier key.";
    }

    private void OnSave(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var updated = host.Settings.Clone();
        updated.KeepRunningInTray = tray.IsOn;
        updated.EfficiencyMode = efficiency.IsOn;
        updated.HotkeyEnabled = hotkeyEnabled.IsOn;
        updated.Hotkey = CurrentGesture();
        updated.DefaultColor = color.SelectedItem as string ?? "Yellow";
        updated.DefaultShape = NoteShapes.All.FirstOrDefault(s => s.Label == shape.SelectedItem as string)?.Id ?? NoteShapes.Classic;

        updated.FadeIdleNotes = fade.IsOn;
        updated.IdleOpacityPercent = (int)Math.Round(opacity.Value);

        string? problem = host.ApplySettings(updated, startup.IsOn);
        if (problem is null) return;
        args.Cancel = true;
        error.Message = problem;
        error.IsOpen = true;
    }
}
