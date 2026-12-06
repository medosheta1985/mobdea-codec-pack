using Microsoft.Win32;
using Mobdea.Core.Infrastructure;

namespace Mobdea.App.Services;

public sealed class StartupRegistrationService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "MobdeaCodecPack";
    private readonly AppPaths _paths;
    private readonly Log _log;

    public StartupRegistrationService(AppPaths paths, Log log)
    {
        _paths = paths;
        _log = log;
    }

    public bool IsEnabled
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue(ValueName) is string value &&
                       value.Contains(_paths.PlayerExecutable, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }
    }

    public void SetEnabled(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
            if (enabled)
            {
                key.SetValue(ValueName, $"\"{_paths.PlayerExecutable}\" --minimized", RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }
            _log.Info("Startup", enabled ? "Run-at-login enabled." : "Run-at-login disabled.");
        }
        catch (Exception ex)
        {
            _log.Error("Startup", ex);
            throw;
        }
    }
}
