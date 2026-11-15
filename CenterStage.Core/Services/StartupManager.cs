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
                return IsApplicationCommand(_backend.ReadRunCommand()) ||
                    IsApplicationPath(_backend.ReadLegacyShortcutTarget());
            }
            catch (Exception ex) when (IsStartupError(ex))
            {
                _logger?.LogWarning(ex, "Could not inspect startup registration");
                return false;
            }
        }
    }

    public bool SetStartupEnabled(bool enabled)
    {
        lock (_gate)
        {
            string? previous = null;
            var registryWritten = false;
            try
            {
                previous = _backend.ReadRunCommand();
                if (!string.IsNullOrWhiteSpace(previous) && !IsApplicationCommand(previous))
                    throw new InvalidOperationException("The CenterStage startup value points to a different application.");
                var legacyTarget = _backend.ReadLegacyShortcutTarget();
                _backend.WriteRunCommand(enabled ? $"\"{_applicationPath}\" --startup" : null);
                registryWritten = true;
                if (IsApplicationPath(legacyTarget)) _backend.RemoveLegacyShortcut(legacyTarget!);
                return true;
            }
            catch (Exception ex) when (IsStartupError(ex))
            {
                if (registryWritten)
                {
                    try { _backend.WriteRunCommand(previous); }
                    catch (Exception rollback) when (IsStartupError(rollback))
                    { _logger?.LogError(rollback, "Could not restore the previous startup registration"); }
                }
                _logger?.LogWarning(ex, "Startup registration change failed");
                return false;
            }
        }
    }

    private bool IsApplicationCommand(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return false;
        command = command.Trim();
        if (command.StartsWith('"'))
        {
            var closingQuote = command.IndexOf('"', 1);
            return closingQuote > 1 && IsApplicationPath(command[1..closingQuote]);
        }
        // Previous versions wrote an entire unquoted path, including spaces.
        return IsApplicationPath(command);
    }

    private bool IsApplicationPath(string? path) => !string.IsNullOrWhiteSpace(path) &&
        (string.Equals(path, _applicationPath, StringComparison.OrdinalIgnoreCase) ||
         string.Equals(Path.GetFileName(path), "CenterStage.exe", StringComparison.OrdinalIgnoreCase));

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
