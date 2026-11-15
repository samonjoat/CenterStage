using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using CenterStage.Core.Services;

namespace CenterStage.Core.Tests;

public sealed class StartupShortcutTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "CenterStage.Tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void Backend_ReadsAndRemovesOnlyTheExpectedTemporaryShortcut()
    {
        Directory.CreateDirectory(_directory);
        var target = Path.Combine(_directory, "CenterStage.exe");
        var shortcut = Path.Combine(_directory, "CenterStage.lnk");
        File.WriteAllText(target, "synthetic target; never executed");
        SaveShortcut(shortcut, target);
        var backend = new WindowsStartupRegistrationBackend(shortcut);
        Assert.Equal(target, backend.ReadLegacyShortcutTarget(), ignoreCase: true);
        Assert.Throws<IOException>(() => backend.RemoveLegacyShortcut(Path.Combine(_directory, "Other.exe")));
        Assert.True(File.Exists(shortcut));
        backend.RemoveLegacyShortcut(target);
        Assert.False(File.Exists(shortcut));
        Assert.True(File.Exists(target));
        Assert.Null(backend.ReadLegacyShortcutTarget());
    }

    private static void SaveShortcut(string path, string target)
    {
        var type = Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046"), throwOnError: true)!;
        var link = Activator.CreateInstance(type)!;
        try
        {
            ((IShellLinkW)link).SetPath(target);
            ((IPersistFile)link).Save(path, true);
        }
        finally { Marshal.FinalReleaseComObject(link); }
    }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int count, IntPtr data, uint flags);
        void GetIDList(out IntPtr list);
        void SetIDList(IntPtr list);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder value, int count);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string value);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder value, int count);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string value);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder value, int count);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string value);
        void GetHotkey(out short value);
        void SetHotkey(short value);
        void GetShowCmd(out int value);
        void SetShowCmd(int value);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder value, int count, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string value, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string value, uint reserved);
        void Resolve(IntPtr window, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string value);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
    }
}
