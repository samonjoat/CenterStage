using System.Runtime.InteropServices;
using CenterStage.Core.Services;
using CenterStage.WPF.Services;

namespace CenterStage.WPF;

internal static class Program
{
    internal static bool IsBackgroundLaunch(IEnumerable<string> args) =>
        args.Any(arg => arg is "--startup" or "--background");

    [STAThread]
    public static int Main(string[] args)
    {
        // WPF's generated entry point does not call the WinForms DPI bootstrap.
        // This must precede App construction, tray controls, hooks, and any HWND.
        System.Windows.Forms.Application.SetHighDpiMode(System.Windows.Forms.HighDpiMode.PerMonitorV2);

        // Read-only startup diagnostic: no application services or hooks are created.
        if (args is ["--check-dpi"])
            return AreDpiAwarenessContextsEqual(GetThreadDpiAwarenessContext(), new IntPtr(-4)) ? 0 : 1;

        if (args.Length > 0 && args[0] == "--check-instance")
        {
            // Isolated regression probe; an invalid probe must never start normal hooks.
            if (args is not [_, var testName] || !testName.StartsWith(@"Local\CenterStage.Tests.", StringComparison.Ordinal))
                return 64;
            using var probe = new SingleInstanceGuard(testName);
            return probe.IsOwner ? 0 : 2;
        }

        // Isolated activation probe: never starts production services or changes user data.
        if (args.Length > 0 && args[0] == "--check-activation")
        {
            if (args is not [_, var name] || !name.StartsWith(@"Local\CenterStage.Tests.", StringComparison.Ordinal)) return 64;
            using var probe = new InstanceActivation(name);
            probe.RequestOpen();
            return 0;
        }

        if (args.Length > 1 || (args.Length == 1 && !IsBackgroundLaunch(args))) return 64;

        using var activation = new InstanceActivation();
        using var instance = new SingleInstanceGuard(SingleInstanceGuard.DefaultName);
        if (!instance.IsOwner)
        {
            if (!IsBackgroundLaunch(args)) activation.RequestOpen();
            return 0;
        }

        var application = new App { Activation = activation };
        application.InitializeComponent();
        return application.Run();
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetThreadDpiAwarenessContext();
    [DllImport("user32.dll")]
    private static extern bool AreDpiAwarenessContextsEqual(IntPtr first, IntPtr second);
}
