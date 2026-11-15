using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using Microsoft.Win32;

namespace CenterStage.Core.Services;

internal interface IStartupRegistrationBackend
{
    string? ReadRunCommand();
    void WriteRunCommand(string? command);
    string? ReadLegacyShortcutTarget();
    void RemoveLegacyShortcut(string expectedTarget);
}

internal sealed class WindowsStartupRegistrationBackend : IStartupRegistrationBackend
{
    private readonly string _shortcutPath;

    internal WindowsStartupRegistrationBackend(string? shortcutPath = null) =>
        _shortcutPath = shortcutPath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Startup), "CenterStage.lnk");

    public string? ReadRunCommand()
    {
        using var key = Registry.CurrentUser.OpenSubKey(StartupManager.RunKey);
        return key?.GetValue(StartupManager.ApplicationName) as string;
    }

    public void WriteRunCommand(string? command)
    {
        if (command == null)
        {
            using var key = Registry.CurrentUser.OpenSubKey(StartupManager.RunKey, writable: true);
            key?.DeleteValue(StartupManager.ApplicationName, throwOnMissingValue: false);
        }
        else
        {
            using var key = Registry.CurrentUser.CreateSubKey(StartupManager.RunKey, writable: true);
            key.SetValue(StartupManager.ApplicationName, command, RegistryValueKind.String);
        }
    }

    public string? ReadLegacyShortcutTarget()
    {
        if (!File.Exists(_shortcutPath)) return null;
        object link = new ShellLink();
        try
        {
            ((IPersistFile)link).Load(_shortcutPath, 0); // STGM_READ; never resolve or execute a shortcut.
            var target = new StringBuilder(32768);
            ((IShellLinkW)link).GetPath(target, target.Capacity, IntPtr.Zero, 4); // SLGP_RAWPATH
            return target.ToString();
        }
        finally { Marshal.FinalReleaseComObject(link); }
    }

    public void RemoveLegacyShortcut(string expectedTarget)
    {
        if (!File.Exists(_shortcutPath)) return;
        if (!string.Equals(ReadLegacyShortcutTarget(), expectedTarget, StringComparison.OrdinalIgnoreCase))
            throw new IOException("The legacy startup shortcut changed during migration.");
        File.Delete(_shortcutPath);
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private sealed class ShellLink { }

    // Read-only projection of the first method following IUnknown in IShellLinkW.
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int capacity,
            IntPtr findData, uint flags);
    }
}
