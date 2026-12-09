using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using Microsoft.Extensions.Logging;

namespace CenterStage.Core.Services;

/// <summary>Uses one quoted HKCU Run registration and migrates app-owned legacy Startup shortcuts.</summary>
public sealed class StartupManager : IStartupManager
{
    internal const string RunKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    internal const string ApplicationName = "CenterStage";
    private readonly object _gate = new();
    private readonly ILogger<StartupManager>? _logger;
    private readonly IStartupRegistrationBackend _backend;
    private readonly string _applicationPath;

    public StartupManager(ILogger<StartupManager>? logger = null)
        : this(new WindowsStartupRegistrationBackend(), GetApplicationPath(), logger) { }

    internal StartupManager(IStartupRegistrationBackend backend, string applicationPath,
        ILogger<StartupManager>? logger = null)
    {
        _backend = backend;
        _applicationPath = Path.GetFullPath(applicationPath);
        _logger = logger;
    }

    public string RegistryPath => $@"HKEY_CURRENT_USER\{RunKey}";

    public bool IsStartupEnabled()
    {
        lock (_gate)
        {
            try
            {
                return IsCurrentBackgroundCommand(_backend.ReadRunCommand());
            }
            catch (Exception ex) when (IsStartupError(ex))
            {
                _logger?.LogWarning(ex, "Could not inspect startup registration");
                return false;
            }
        }
    }

    public StartupRepair? GetRepair()
    {
        lock (_gate)
        {
            try { return DescribeRepair(_backend.ReadRunCommand(), _backend.ReadLegacyShortcutTarget()); }
            catch (Exception ex) when (IsStartupError(ex))
            { _logger?.LogWarning(ex, "Could not inspect startup registration"); return null; }
        }
    }

    public bool SetStartupEnabled(bool enabled)
    {
        try { ApplyChange(enabled, null); return true; }
        catch (Exception ex) when (IsStartupError(ex))
        { _logger?.LogWarning(ex, "Startup registration change failed"); return false; }
    }

    public Action ApplyChange(bool enabled, StartupRepair? approved)
    {
        try { return ApplyRegistrationChange(enabled, approved); }
        catch (Exception ex) when (ex is COMException or SecurityException)
        { throw new IOException("Windows could not update the sign-in entry.", ex); }
    }

    private Action ApplyRegistrationChange(bool enabled, StartupRepair? approved)
    {
        lock (_gate)
        {
            var previous = _backend.ReadRunCommand();
            var legacy = _backend.ReadLegacyShortcutTarget();
            var repair = DescribeRepair(previous, legacy);
            if (approved != repair)
                throw new InvalidOperationException("Review the current sign-in entry in General before replacing it.");
            if (!string.IsNullOrWhiteSpace(previous) && !IsProductPath(CommandParts(previous).Path))
                throw new InvalidOperationException("Another application uses this startup entry.");
            var restoreShortcut = IsProductPath(legacy) ? _backend.CaptureShortcutRestore(legacy!) : null;
            var replacement = enabled ? $"\"{_applicationPath}\" --startup" : null;
            _backend.WriteRunCommand(replacement);
            try
            {
                if (restoreShortcut != null) _backend.RemoveLegacyShortcut(legacy!);
            }
            catch
            {
                RestoreCommand(replacement, previous);
                throw;
            }
            return () =>
            {
                lock (_gate)
                {
                    RestoreCommand(replacement, previous);
                    restoreShortcut?.Invoke();
                }
            };
        }
    }

    private void RestoreCommand(string? expected, string? original)
    {
        if (!string.Equals(_backend.ReadRunCommand(), expected, StringComparison.Ordinal))
            throw new IOException("The sign-in entry changed again and could not be restored.");
        _backend.WriteRunCommand(original);
    }

    private StartupRepair? DescribeRepair(string? command, string? shortcut)
    {
        if (!string.IsNullOrWhiteSpace(command) && !IsProductPath(CommandParts(command).Path)) return null;
        return (!IsCurrentBackgroundCommand(command) && !string.IsNullOrWhiteSpace(command)) || IsProductPath(shortcut)
            ? new StartupRepair(_applicationPath, command, IsProductPath(shortcut) ? shortcut : null) : null;
    }

    private bool IsCurrentBackgroundCommand(string? command)
    {
        var parts = CommandParts(command);
        return string.Equals(parts.Path, _applicationPath, StringComparison.OrdinalIgnoreCase) &&
            parts.Arguments is "--startup" or "--background";
    }

    private static (string Path, string Arguments) CommandParts(string? value)
    {
        var command = value?.Trim() ?? "";
        if (!command.StartsWith('"'))
        {
            var space = command.IndexOfAny([' ', '\t']);
            if (space > 0 && command[..space].EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                return (command[..space], command[space..].Trim());
            return (command, ""); // A bare legacy path may itself contain spaces.
        }
        var closing = command.IndexOf('"', 1);
        return closing > 1 ? (command[1..closing], command[(closing + 1)..].Trim()) : ("", "");
    }

    private static bool IsProductPath(string? path) => !string.IsNullOrWhiteSpace(path) &&
        Path.IsPathFullyQualified(path) && string.Equals(Path.GetFileName(path), "CenterStage.exe", StringComparison.OrdinalIgnoreCase);

    private static bool IsStartupError(Exception ex) => ex is IOException or UnauthorizedAccessException or
        SecurityException or COMException or ArgumentException or InvalidOperationException;

    private static string GetApplicationPath()
    {
        var appHost = Path.Combine(AppContext.BaseDirectory, "CenterStage.exe");
        if (File.Exists(appHost)) return appHost;
        var processPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(processPath) &&
            !string.Equals(Path.GetFileName(processPath), "dotnet.exe", StringComparison.OrdinalIgnoreCase))
            return processPath;
        throw new InvalidOperationException("Launch CenterStage.exe before configuring launch-at-startup.");
    }
}
