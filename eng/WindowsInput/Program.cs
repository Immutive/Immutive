using System.ComponentModel;
using System.Runtime.InteropServices;

internal static partial class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        try { Run(args); return 0; }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static void Run(string[] args)
    {
        // Never change the session or send input on a developer machine or shared runner.
        // OS 設定とタッチ入力を扱う検査は使い捨ての Windows ランナー専用。
        Assert(Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" &&
            Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT") == "github-hosted",
            "This check requires a disposable GitHub-hosted runner.");
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        if (args is ["touch"])
        {
            if (!InitializeTouchInjection(1, 3)) throw new Win32Exception();
            CheckHeaderInput();
        }
        else if (args is ["contrast"]) WithHighContrast();
        else throw new ArgumentException("Expected touch or contrast.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void WithHighContrast()
    {
        const uint get = 0x42, set = 0x43, highContrastOn = 1, notify = 2;
        uint size = (uint)Marshal.SizeOf<HighContrast>();
        var original = new HighContrast { Size = size };
        if (!SystemParametersInfo(get, size, ref original, 0)) throw new Win32Exception();
        // The OS owns the returned scheme string. Keep our own copy across calls.
        string? scheme = Marshal.PtrToStringUni(original.Scheme);
        var enabled = new HighContrast { Size = size, Flags = original.Flags | highContrastOn };
        try
        {
            if (!SystemParametersInfo(set, size, ref enabled, notify)) throw new Win32Exception();
            CheckSystemContrast();
        }
        finally
        {
            original.Scheme = Marshal.StringToHGlobalUni(scheme);
            try
            {
                if (!SystemParametersInfo(set, size, ref original, notify)) throw new Win32Exception();
            }
            finally { Marshal.FreeHGlobal(original.Scheme); }
        }
    }

    private static void TapHeader(Point point)
    {
        GetWindowThreadProcessId(WindowFromPoint(point), out uint owner);
        Assert(owner == Environment.ProcessId, $"Target {point} is not in our window");
        var touch = new TouchInfo
        {
            Pointer = new PointerInfo { Type = 2, Id = 1, Pixel = point, Flags = 0x10000 | 2 | 4 }, // DOWN, INRANGE, INCONTACT
            Mask = 1, Contact = new Rect(point.X - 2, point.Y - 2, point.X + 2, point.Y + 2)
        };
        if (!InjectTouchInput(1, ref touch)) throw new Win32Exception();
        Thread.Sleep(45);
        touch.Pointer.Flags = 0x40000; // UP
        if (!InjectTouchInput(1, ref touch)) throw new Win32Exception();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HighContrast { public uint Size, Flags; public nint Scheme; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PointerInfo
    {
        public uint Type, Id, Frame, Flags;
        public nint Source, Target;
        public Point Pixel, Himetric, PixelRaw, HimetricRaw;
        public uint Time, History, InputData, KeyStates;
        public ulong PerformanceCount;
        public uint ButtonChange;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Rect(int Left, int Top, int Right, int Bottom);

    [StructLayout(LayoutKind.Sequential)]
    private struct TouchInfo
    {
        public PointerInfo Pointer;
        public uint Flags, Mask;
        public Rect Contact, ContactRaw;
        public uint Orientation, Pressure;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SystemParametersInfo(uint action, uint size, ref HighContrast settings, uint flags);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool InitializeTouchInjection(uint contacts, uint feedback);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool InjectTouchInput(uint count, ref TouchInfo contacts);
    [DllImport("user32.dll")]
    private static extern nint WindowFromPoint(Point point);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
}
