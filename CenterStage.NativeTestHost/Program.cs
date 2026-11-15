using System.Runtime.InteropServices;

namespace CenterStage.NativeTestHost;

/// <summary>Isolated native fixture only. No application services, keyboard hooks, persistence, or shell registration.</summary>
internal static class Program
{
    private static readonly ManualResetEventSlim Release = new(false);
    private static readonly WndProc Procedure = WindowProcedure;
    private static string _mode = "responsive";
    private static uint _owner;

    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--abandon-mutex", var mutexName] && mutexName.StartsWith(@"Local\CenterStage.Tests.", StringComparison.Ordinal))
        {
            // Deliberately exit without ReleaseMutex. This fixture never creates a window or app services.
            var mutex = new Mutex(false, mutexName);
            if (!mutex.WaitOne(0)) return 3;
            Emit($"owned|{Environment.ProcessId}|{GetCurrentThreadId()}");
            if (Console.ReadLine() != "abandon") return 4;
            GC.KeepAlive(mutex);
            Environment.Exit(0);
        }
        if (args is not [var name, var mode] || !name.StartsWith("CenterStage.Tests.", StringComparison.Ordinal) ||
            mode is not ("responsive" or "probe" or "move" or "reject")) return 64;
        SetProcessDpiAwarenessContext(new IntPtr(-4));
        _owner = GetCurrentThreadId();
        var module = GetModuleHandleW(null);
        var type = new WindowClass { Size = (uint)Marshal.SizeOf<WindowClass>(), Name = name, Instance = module,
            Procedure = Marshal.GetFunctionPointerForDelegate(Procedure) };
        if (RegisterClassExW(ref type) == 0) return 1;
        var window = CreateWindowExW(0x08000080, name, "CenterStage isolated process fixture", 0x00CF0000,
            100, 100, 500, 400, IntPtr.Zero, IntPtr.Zero, module, IntPtr.Zero);
        if (window == IntPtr.Zero) return 2;
        try
        {
            ShowWindow(window, 4);
            Volatile.Write(ref _mode, mode);
            _ = Task.Run(Control);
            Emit($"ready|{window.ToInt64()}|{Environment.ProcessId}");
            while (GetMessageW(out var message, IntPtr.Zero, 0, 0) > 0)
            { TranslateMessage(ref message); DispatchMessageW(ref message); }
            return 0;
        }
        finally { Release.Set(); DestroyWindow(window); UnregisterClassW(name, module); }
    }

    private static void Control()
    {
        try
        {
            while (Console.ReadLine() is { } line)
            {
                if (line == "release") { Volatile.Write(ref _mode, "responsive"); Release.Set(); Emit("released"); }
                else if (line == "quit") break;
            }
        }
        finally
        {
            Volatile.Write(ref _mode, "responsive"); Release.Set();
            PostThreadMessageW(_owner, 0x12, IntPtr.Zero, IntPtr.Zero);
        }
    }

    private static IntPtr WindowProcedure(IntPtr window, uint message, IntPtr wParam, IntPtr lParam)
    {
        var mode = Volatile.Read(ref _mode);
        if ((message == 0 && mode == "probe") || (message == 0x46 && mode == "move"))
        { Emit(message == 0 ? "probe" : "move"); Release.Wait(); }
        if (message == 0x46 && mode == "reject")
        {
            var position = Marshal.PtrToStructure<Position>(lParam);
            position.Flags |= 2;
            Marshal.StructureToPtr(position, lParam, false);
        }
        return DefWindowProcW(window, message, wParam, lParam);
    }
    private static void Emit(string value) { try { Console.WriteLine(value); } catch (IOException) { } }
    private delegate IntPtr WndProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WindowClass
    {
        public uint Size, Style; public IntPtr Procedure; public int ClassExtra, WindowExtra;
        public IntPtr Instance, Icon, Cursor, Background; public string? Menu, Name; public IntPtr SmallIcon;
    }
    [StructLayout(LayoutKind.Sequential)] private struct Position { public IntPtr Window, After; public int X, Y, Width, Height; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct Message { public IntPtr Window; public uint Id; public IntPtr WParam, LParam; public uint Time; public int X, Y; public uint Private; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern ushort RegisterClassExW(ref WindowClass type);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool UnregisterClassW(string name, IntPtr instance);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateWindowExW(uint exStyle,
        string type, string title, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr data);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string? name);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern IntPtr DefWindowProcW(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool PostThreadMessageW(uint thread, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern int GetMessageW(out Message message, IntPtr window, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref Message message);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessageW(ref Message message);
    [DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(IntPtr context);
}
