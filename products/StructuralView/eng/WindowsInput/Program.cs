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
        if (args is ["contrast"])
        {
            WithHighContrast();
            return;
        }
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        if (args is ["invoke"]) { CheckHeaderInput(InvokeHeader); return; }
        bool contrast = args is ["check-colors"];
        if (contrast) CheckSystemContrast();
        else if (args is not ["touch"]) throw new ArgumentException("Expected touch, invoke or contrast.");
        RunTouch(contrast);
    }

    private static void RunTouch(bool enlarged)
    {
        Console.WriteLine($"Display {Screen.PrimaryScreen!.Bounds}, virtual {SystemInformation.VirtualScreen}, " +
            $"interactive {Environment.UserInteractive}, pointer sizes {Marshal.SizeOf<PointerInfo>()}/{Marshal.SizeOf<TouchInfo>()}");
        device = CreateSyntheticPointerDevice(2, 1, 3);
        if (device == 0) throw new Win32Exception();
        try { CheckHeaderInput(TapHeader, enlarged); }
        finally { DestroySyntheticPointerDevice(device); }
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
            using var child = System.Diagnostics.Process.Start(Environment.ProcessPath!, "check-colors")!;
            if (!child.WaitForExit(45000))
            {
                // Stop outstanding input before restoring the session's settings.
                child.Kill(entireProcessTree: true);
                child.WaitForExit();
                throw new TimeoutException("Windows contrast test timed out");
            }
            Assert(child.ExitCode == 0, "Windows contrast test failed");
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
        Console.WriteLine($"Inject tap at {point}, owner {owner}");
        var frame = new SyntheticPointer { Type = 2, Touch = touch };
        if (!InjectSyntheticPointerInput(device, ref frame, 1)) throw new Win32Exception();
        Thread.Sleep(60);
        frame.Touch.Pointer.Flags = 0x40000; // UP
        if (!InjectSyntheticPointerInput(device, ref frame, 1)) throw new Win32Exception();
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

    [StructLayout(LayoutKind.Sequential)]
    private struct SyntheticPointer { public uint Type; public TouchInfo Touch; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SystemParametersInfo(uint action, uint size, ref HighContrast settings, uint flags);

    private static nint device;
    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint CreateSyntheticPointerDevice(uint type, uint contacts, uint feedback);
    [DllImport("user32.dll")]
    private static extern void DestroySyntheticPointerDevice(nint device);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool InjectSyntheticPointerInput(nint device, ref SyntheticPointer input, uint count);
    [DllImport("user32.dll")]
    private static extern nint WindowFromPoint(Point point);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
}
