namespace iStick;

internal sealed record NoteShape(string Id, string Label);

/// <summary>Note outlines. Non-classic shapes clip the window itself with a GDI region.</summary>
internal static class NoteShapes
{
    public const string Classic = "Classic", Rounded = "Rounded", Folded = "Folded", Scroll = "Scroll", Torn = "Torn";

    public static readonly NoteShape[] All =
    [
        new(Classic, "Classic"),
        new(Rounded, "Rounded"),
        new(Folded, "Folded corner"),
        new(Scroll, "Scroll"),
        new(Torn, "Torn edge")
    ];

    // Sizes in DIPs, shared with the XAML decorations.
    public const double RoundedRadius = 22, FoldSize = 30, TornDepth = 6, TornStep = 14;
    public const double ScrollTopHeight = 32, ScrollBottomHeight = 34, ScrollInset = 9, ScrollCap = 12;

    public static string Normalize(string? id) => All.Any(s => s.Id == id) ? id! : Classic;

    public static string Label(string? id) => All.First(s => s.Id == Normalize(id)).Label;

    public static void Apply(IntPtr hwnd, string shape, double scale)
    {
        shape = Normalize(shape);
        if (shape == Classic)
        {
            NativeMethods.SetWindowRgn(hwnd, IntPtr.Zero, true);
            return;
        }

        if (!NativeMethods.GetWindowRect(hwnd, out RECT window)) return;
        // Windows keeps an invisible resize border around the visible frame; clip to the visible frame only.
        if (NativeMethods.DwmGetWindowAttribute(hwnd, NativeMethods.DWMWA_EXTENDED_FRAME_BOUNDS, out RECT frame, System.Runtime.InteropServices.Marshal.SizeOf<RECT>()) != 0)
            frame = window;
        int l = frame.Left - window.Left, t = frame.Top - window.Top, w = frame.Width, h = frame.Height;
        if (w <= 0 || h <= 0) return;

        IntPtr region = Build(shape, l, t, w, h, scale);
        // The system owns the region after a successful call.
        if (NativeMethods.SetWindowRgn(hwnd, region, true) == 0)
            NativeMethods.DeleteObject(region);
    }

    private static IntPtr Build(string shape, int l, int t, int w, int h, double s)
    {
        int D(double dip) => (int)Math.Round(dip * s);
        int r = l + w, b = t + h;
        switch (shape)
        {
            case Rounded:
                return NativeMethods.CreateRoundRectRgn(l, t, r + 1, b + 1, D(RoundedRadius) * 2, D(RoundedRadius) * 2);
            case Folded:
            {
                int f = D(FoldSize);
                return Polygon([new(l, t), new(r, t), new(r, b - f), new(r - f, b), new(l, b)]);
            }
            case Torn:
            {
                int depth = D(TornDepth), step = Math.Max(2, D(TornStep));
                var points = new List<POINT> { new(l, t), new(r, t), new(r, b - depth) };
                int i = 1;
                for (int x = r - step; x > l; x -= step, i++)
                    points.Add(new POINT(x, i % 2 == 1 ? b : b - depth));
                points.Add(new POINT(l, b - depth));
                return Polygon([.. points]);
            }
            default: // Scroll: two rolls wider than the paper between them.
            {
                int cap = D(ScrollCap) * 2, inset = D(ScrollInset), top = D(ScrollTopHeight), bottom = D(ScrollBottomHeight);
                IntPtr region = NativeMethods.CreateRoundRectRgn(l, t, r + 1, t + top + 1, cap, cap);
                IntPtr roll = NativeMethods.CreateRoundRectRgn(l, b - bottom, r + 1, b + 1, cap, cap);
                IntPtr paper = NativeMethods.CreateRectRgn(l + inset, t + top / 2, r - inset, b - bottom / 2);
                NativeMethods.CombineRgn(region, region, roll, NativeMethods.RGN_OR);
                NativeMethods.CombineRgn(region, region, paper, NativeMethods.RGN_OR);
                NativeMethods.DeleteObject(roll);
                NativeMethods.DeleteObject(paper);
                return region;
            }
        }
    }

    private static IntPtr Polygon(POINT[] points) =>
        NativeMethods.CreatePolygonRgn(points, points.Length, NativeMethods.ALTERNATE);
}
