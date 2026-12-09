using System;
using System.IO;
using CenterStage.Core.Services;

namespace CenterStage.WPF.Services;

internal static class FileLoggingChange
{
    public static Task ApplyAsync(IDebugFileLogger logger, bool enabled, IServiceProvider? services = null) => Task.Run(() =>
    {
        if (!enabled) logger.DisableDebugLogging();
        else if (logger.EnableDebugLogging() == null)
            throw new IOException(logger.LastError ?? "File logging could not be enabled.");
        else
            DiagnosticSnapshotLogger.LogSessionSnapshot(services);
    });
}
