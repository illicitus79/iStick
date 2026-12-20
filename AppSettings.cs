namespace iStick;

/// <summary>A global shortcut: Win32 modifier flags plus a virtual-key code.</summary>
public readonly record struct HotkeyGesture(uint Modifiers, uint Key)
{
    public const uint Alt = 0x1, Control = 0x2, Shift = 0x4, Win = 0x8;

    public static HotkeyGesture Default => new(Control | Alt, 'N');

    public bool HasModifier => (Modifiers & (Alt | Control | Shift | Win)) != 0;

    public override string ToString()
    {
        var parts = new List<string>();
        if ((Modifiers & Control) != 0) parts.Add("Ctrl");
        if ((Modifiers & Alt) != 0) parts.Add("Alt");
        if ((Modifiers & Shift) != 0) parts.Add("Shift");
        if ((Modifiers & Win) != 0) parts.Add("Win");
        parts.Add(KeyName(Key));
        return string.Join("+", parts);
    }

    public static string KeyName(uint key) =>
        key >= 0x70 && key <= 0x87 ? $"F{key - 0x70 + 1}" : ((char)key).ToString();

    /// <summary>Keys offered in settings: A-Z, 0-9 and F1-F12.</summary>
    public static IEnumerable<uint> AvailableKeys =>
        Enumerable.Range('A', 26).Concat(Enumerable.Range('0', 10)).Concat(Enumerable.Range(0x70, 12)).Select(k => (uint)k);
}

public sealed class AppSettings
{
    public bool KeepRunningInTray { get; set; } = true;
    public bool EfficiencyMode { get; set; } = true;
    public bool HotkeyEnabled { get; set; } = true;
    public HotkeyGesture Hotkey { get; set; } = HotkeyGesture.Default;
    public string DefaultColor { get; set; } = "Yellow";
    public string DefaultShape { get; set; } = "Classic";
    public bool FadeIdleNotes { get; set; }
    public int IdleOpacityPercent { get; set; } = DefaultIdleOpacityPercent;

    public const int MinIdleOpacityPercent = 20, MaxIdleOpacityPercent = 90, DefaultIdleOpacityPercent = 50;

    /// <summary>The opacity (0-255) a note window should have when the pointer is not over it.</summary>
    public byte IdleAlpha => FadeIdleNotes
        ? (byte)Math.Round(Math.Clamp(IdleOpacityPercent, MinIdleOpacityPercent, MaxIdleOpacityPercent) * 255 / 100.0)
        : (byte)255;

    public AppSettings Clone() => (AppSettings)MemberwiseClone();

    public static AppSettings Load(NoteStore store)
    {
        var settings = new AppSettings();
        settings.KeepRunningInTray = ReadBool(store, nameof(KeepRunningInTray), settings.KeepRunningInTray);
        settings.EfficiencyMode = ReadBool(store, nameof(EfficiencyMode), settings.EfficiencyMode);
        settings.HotkeyEnabled = ReadBool(store, nameof(HotkeyEnabled), settings.HotkeyEnabled);
        settings.DefaultColor = store.GetSetting(nameof(DefaultColor)) ?? settings.DefaultColor;
        settings.DefaultShape = store.GetSetting(nameof(DefaultShape)) ?? settings.DefaultShape;
        settings.FadeIdleNotes = ReadBool(store, nameof(FadeIdleNotes), settings.FadeIdleNotes);
        if (int.TryParse(store.GetSetting(nameof(IdleOpacityPercent)), out int percent))
            settings.IdleOpacityPercent = Math.Clamp(percent, MinIdleOpacityPercent, MaxIdleOpacityPercent);
        if (uint.TryParse(store.GetSetting("HotkeyModifiers"), out uint modifiers) &&
            uint.TryParse(store.GetSetting("HotkeyKey"), out uint key) &&
            new HotkeyGesture(modifiers, key) is { HasModifier: true } gesture &&
            HotkeyGesture.AvailableKeys.Contains(key))
            settings.Hotkey = gesture;
        return settings;
    }

    public void Save(NoteStore store)
    {
        store.SetSetting(nameof(KeepRunningInTray), KeepRunningInTray.ToString());
        store.SetSetting(nameof(EfficiencyMode), EfficiencyMode.ToString());
        store.SetSetting(nameof(HotkeyEnabled), HotkeyEnabled.ToString());
        store.SetSetting(nameof(DefaultColor), DefaultColor);
        store.SetSetting(nameof(DefaultShape), DefaultShape);
        store.SetSetting(nameof(FadeIdleNotes), FadeIdleNotes.ToString());
        store.SetSetting(nameof(IdleOpacityPercent), IdleOpacityPercent.ToString());
        store.SetSetting("HotkeyModifiers", Hotkey.Modifiers.ToString());
        store.SetSetting("HotkeyKey", Hotkey.Key.ToString());
    }

    private static bool ReadBool(NoteStore store, string key, bool fallback) =>
        bool.TryParse(store.GetSetting(key), out bool value) ? value : fallback;
}
