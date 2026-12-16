using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.Win32;

namespace iStick;

/// <summary>
/// Owns a hidden top-level window that receives tray icon callbacks, the global hotkey,
/// the Explorer "TaskbarCreated" broadcast and show-manager requests from a second launch.
/// </summary>
internal sealed class NativeHost : IDisposable
{
    public enum TrayCommand { NewNote = 1, ShowAll, HideAll, Manager, Settings, Exit }

    public const string ClassName = "iStick.NativeHost";
    private const uint ShowManagerMessage = NativeMethods.WM_APP + 1;
    private const uint TrayMessage = NativeMethods.WM_APP + 2;
    private const int HotkeyId = 1;
    private const int NinSelect = 0x400, NinKeySelect = 0x401;

    private readonly NativeMethods.WndProc wndProc;
    private readonly DispatcherQueue dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly uint taskbarCreated = NativeMethods.RegisterWindowMessage("TaskbarCreated");
    private IntPtr hwnd;
    private IntPtr icon;
    private bool hotkeyRegistered;
    private bool disposed;

    public bool TrayVisible { get; private set; }

    public event Action<TrayCommand>? CommandInvoked;
    public event Action? HotkeyPressed;
    public event Action? ShowManagerRequested;
    public event Action<Exception>? Error;

    public NativeHost()
    {
        wndProc = HandleMessage;
        IntPtr instance = NativeMethods.GetModuleHandle(null);
        var windowClass = new WNDCLASSEX
        {
            cbSize = Marshal.SizeOf<WNDCLASSEX>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(wndProc),
            hInstance = instance,
            lpszClassName = ClassName
        };
        NativeMethods.RegisterClassEx(ref windowClass);
        hwnd = NativeMethods.CreateWindowEx(0x80 /* WS_EX_TOOLWINDOW */, ClassName, "iStick", 0x80000000 /* WS_POPUP */,
            0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
        if (hwnd == IntPtr.Zero) throw new InvalidOperationException("Could not create the iStick background window.");

        string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "iStick.ico");
        if (File.Exists(iconPath))
            icon = NativeMethods.LoadImage(IntPtr.Zero, iconPath, NativeMethods.IMAGE_ICON,
                NativeMethods.GetSystemMetrics(NativeMethods.SM_CXSMICON), NativeMethods.GetSystemMetrics(NativeMethods.SM_CYSMICON), NativeMethods.LR_LOADFROMFILE);
        AddTrayIcon();
    }

    /// <summary>Asks an already running instance to show its Notes Manager.</summary>
    public static bool SignalRunningInstance()
    {
        for (int attempt = 0; attempt < 20; attempt++)
        {
            IntPtr existing = NativeMethods.FindWindow(ClassName, null);
            if (existing != IntPtr.Zero)
                return NativeMethods.PostMessage(existing, ShowManagerMessage, IntPtr.Zero, IntPtr.Zero);
            Thread.Sleep(100);
        }
        return false;
    }

    private static NOTIFYICONDATA NewData(IntPtr hwnd) => new()
    {
        cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
        hWnd = hwnd,
        uID = 1,
        szTip = "",
        szInfo = "",
        szInfoTitle = ""
    };

    private bool AddTrayIcon()
    {
        var data = NewData(hwnd);
        data.uFlags = NativeMethods.NIF_MESSAGE | NativeMethods.NIF_ICON | NativeMethods.NIF_TIP | NativeMethods.NIF_SHOWTIP;
        data.uCallbackMessage = TrayMessage;
        data.hIcon = icon;
        data.szTip = "iStick";
        NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_DELETE, ref data);
        bool added = NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_ADD, ref data);
        if (added)
        {
            data.uVersion = 4;
            NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_SETVERSION, ref data);
        }
        TrayVisible = added;
        return added;
    }

    public void ShowNotification(string title, string text)
    {
        if (!TrayVisible) return;
        var data = NewData(hwnd);
        data.uFlags = NativeMethods.NIF_INFO;
        data.szInfoTitle = title;
        data.szInfo = text;
        data.dwInfoFlags = NativeMethods.NIIF_INFO;
        NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_MODIFY, ref data);
    }

    /// <summary>Registers the global shortcut. On failure returns the Win32 error (1409 means another app owns it).</summary>
    public bool TryRegisterHotkey(HotkeyGesture gesture, out int error)
    {
        UnregisterHotkey();
        hotkeyRegistered = NativeMethods.RegisterHotKey(hwnd, HotkeyId, gesture.Modifiers | NativeMethods.MOD_NOREPEAT, gesture.Key);
        error = hotkeyRegistered ? 0 : Marshal.GetLastWin32Error();
        return hotkeyRegistered;
    }

    public void UnregisterHotkey()
    {
        if (!hotkeyRegistered) return;
        NativeMethods.UnregisterHotKey(hwnd, HotkeyId);
        hotkeyRegistered = false;
    }

    private IntPtr HandleMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (message == TrayMessage)
        {
            uint trayEvent = (uint)((long)lParam & 0xFFFF);
            if (trayEvent is NinSelect or NinKeySelect) Post(() => ShowManagerRequested?.Invoke());
            else if (trayEvent == NativeMethods.WM_CONTEXTMENU) ShowMenu();
            return IntPtr.Zero;
        }
        if (message == NativeMethods.WM_HOTKEY && (int)wParam == HotkeyId)
        {
            Post(() => HotkeyPressed?.Invoke());
            return IntPtr.Zero;
        }
        if (message == ShowManagerMessage)
        {
            Post(() => ShowManagerRequested?.Invoke());
            return IntPtr.Zero;
        }
        if (taskbarCreated != 0 && message == taskbarCreated)
        {
            AddTrayIcon();
            return IntPtr.Zero;
        }
        return NativeMethods.DefWindowProc(window, message, wParam, lParam);
    }

    private void ShowMenu()
    {
        IntPtr menu = NativeMethods.CreatePopupMenu();
        try
        {
            Append(menu, TrayCommand.NewNote, "New note");
            NativeMethods.AppendMenu(menu, NativeMethods.MF_SEPARATOR, UIntPtr.Zero, null);
            Append(menu, TrayCommand.ShowAll, "Show all notes");
            Append(menu, TrayCommand.HideAll, "Hide all notes");
            Append(menu, TrayCommand.Manager, "Notes manager");
            Append(menu, TrayCommand.Settings, "Settings…");
            NativeMethods.AppendMenu(menu, NativeMethods.MF_SEPARATOR, UIntPtr.Zero, null);
            Append(menu, TrayCommand.Exit, "Exit iStick");
            NativeMethods.GetCursorPos(out POINT point);
            NativeMethods.SetForegroundWindow(hwnd);
            uint command = NativeMethods.TrackPopupMenu(menu,
                NativeMethods.TPM_RIGHTBUTTON | NativeMethods.TPM_RETURNCMD | NativeMethods.TPM_BOTTOMALIGN,
                point.X, point.Y, 0, hwnd, IntPtr.Zero);
            NativeMethods.PostMessage(hwnd, NativeMethods.WM_NULL, IntPtr.Zero, IntPtr.Zero);
            if (command != 0) Post(() => CommandInvoked?.Invoke((TrayCommand)command));
        }
        finally
        {
            NativeMethods.DestroyMenu(menu);
        }
    }

    private static void Append(IntPtr menu, TrayCommand command, string text) =>
        NativeMethods.AppendMenu(menu, NativeMethods.MF_STRING, (UIntPtr)(uint)command, text);

    // Handlers run after the native callback returns, and failures are reported instead of crossing into native code.
    private void Post(Action action) => dispatcher.TryEnqueue(() =>
    {
        try { action(); }
        catch (Exception ex) { Error?.Invoke(ex); }
    });

    /// <summary>Lowers CPU priority and opts into Windows 11 Efficiency mode (EcoQoS) while nothing is visible.</summary>
    public static void SetEfficiencyMode(bool enabled)
    {
        var state = new PROCESS_POWER_THROTTLING_STATE { Version = 1, ControlMask = 1, StateMask = enabled ? 1u : 0u };
        IntPtr process = NativeMethods.GetCurrentProcess();
        NativeMethods.SetProcessInformation(process, 4, ref state, Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>());
        NativeMethods.SetPriorityClass(process, enabled ? 0x40u : 0x20u);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        UnregisterHotkey();
        var data = NewData(hwnd);
        NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_DELETE, ref data);
        TrayVisible = false;
        NativeMethods.DestroyWindow(hwnd);
        hwnd = IntPtr.Zero;
        if (icon != IntPtr.Zero) NativeMethods.DestroyIcon(icon);
        GC.KeepAlive(wndProc);
    }
}

/// <summary>Opt-in launch at sign-in through the current user's Run key.</summary>
internal static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "iStick";

    public static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(ValueName) is string;
    }

    public static void Set(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled)
        {
            string path = Environment.ProcessPath ?? throw new InvalidOperationException("Could not find the iStick executable.");
            key.SetValue(ValueName, $"\"{path}\" --background");
        }
        else
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }
}
