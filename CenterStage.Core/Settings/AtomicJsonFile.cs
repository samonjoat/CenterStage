using System.IO;
using System.Text;

namespace CenterStage.Core.Settings;

internal static class AtomicJsonFile
{
    /// <summary>Flushes a sibling temporary file before replacing the destination and retaining its previous contents.</summary>
    public static void Write(string path, string json, bool preserveBackup = false)
    {
        path = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(Encoding.UTF8.GetBytes(json));
                stream.Flush(flushToDisk: true);
            }
            if (File.Exists(path)) File.Replace(temporaryPath, path, preserveBackup ? null : path + ".bak");
            else File.Move(temporaryPath, path);
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }
}
