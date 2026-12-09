using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CenterStage.Core.Native;
using CenterStage.Core.Settings;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using System.Text;

namespace CenterStage.WPF.Services;

internal static class NativeApplicationIcon
{
    public static ImageSource? Load(string name)
    {
        if (!ApplicationName.IsValid(name)) return null;
        name = ApplicationName.Normalize(name);
        var processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(name));
        try
        {
            foreach (var process in processes)
            {
                try
                {
                    var path = NativeMethods.GetProcessImagePath((uint)process.Id);
                    if (path != null && ExtractLocal(path) is { } icon) return icon;
                }
                catch (Exception) { /* A process may exit or deny metadata access. */ }
            }
        }
        finally { foreach (var process in processes) process.Dispose(); }

        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var key = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\" + name);
                if (key?.GetValue(null) is string path && ExtractLocal(Environment.ExpandEnvironmentVariables(path).Trim('"')) is { } icon)
                    return icon;
            }
            catch (Exception) { /* Missing/inaccessible registration is a normal fallback. */ }
        }

        var folders = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
        }.Concat((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'));
        foreach (var folder in folders.Where(folder => !string.IsNullOrWhiteSpace(folder)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try { if (ExtractLocal(Path.Combine(folder.Trim().Trim('"'), name)) is { } icon) return icon; }
            catch (Exception) { /* Invalid/removed local locations use the fallback. */ }
        }
        return null;
    }

    internal static bool IsLocalPath(string path, Func<string, DriveType>? driveType = null)
    {
        if (!Path.IsPathFullyQualified(path)) return false;
        var root = Path.GetPathRoot(path);
        if (root is not { Length: 3 } || root[1] != ':') return false; // Reject UNC, device, and relative paths before file I/O.
        var type = driveType?.Invoke(root) ?? new DriveInfo(root).DriveType;
        return type is DriveType.Fixed or DriveType.Removable or DriveType.CDRom or DriveType.Ram;
    }

    internal static ImageSource? ExtractLocal(string path)
    {
        if (!IsLocalPath(path)) return null;
        path = Path.GetFullPath(path);
        var root = Path.GetPathRoot(path)!;
        var volume = new StringBuilder(64);
        if (!GetVolumeNameForVolumeMountPointW(root, volume, volume.Capacity)) return null;
        var current = volume.ToString();
        if (!current.StartsWith(@"\\?\Volume{", StringComparison.OrdinalIgnoreCase)) return null;

        // Open each component without following redirects. Keep the chain pinned through shell extraction.
        var handles = new List<SafeFileHandle>();
        try
        {
            foreach (var part in path[root.Length..].Split(Path.DirectorySeparatorChar))
            {
                if (part.Length == 0 || part.Contains(':')) return null;
                current = Path.Combine(current, part);
                const uint readAttributes = 0x80, openExisting = 3;
                const uint noFollow = 0x00200000, directorySupport = 0x02000000;
                var file = CreateFileW(current, readAttributes, FileShare.Read, IntPtr.Zero, openExisting,
                    noFollow | directorySupport, IntPtr.Zero);
                handles.Add(file);
                if (file.IsInvalid || !GetFileInformationByHandleEx(file, 9, out var attributes, 8) ||
                    (attributes.Attributes & FileAttributes.ReparsePoint) != 0) return null;
            }
            var handle = ExtractIconW(IntPtr.Zero, current, 0);
            if (handle == IntPtr.Zero || handle == new IntPtr(1)) return null;
            using var owned = new OwnedIconHandle(handle);
            var bitmap = Imaging.CreateBitmapSourceFromHIcon(owned.DangerousGetHandle(), Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            bitmap.Freeze();
            return bitmap;
        }
        finally { foreach (var file in handles) file.Dispose(); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AttributeTag { public FileAttributes Attributes; public uint ReparseTag; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool GetVolumeNameForVolumeMountPointW(string root, StringBuilder volume, int length);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, FileShare share, IntPtr security,
        uint creation, uint flags, IntPtr template);
    [DllImport("kernel32.dll")]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int kind, out AttributeTag info, uint size);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr ExtractIconW(IntPtr instance, string file, uint index);
}
