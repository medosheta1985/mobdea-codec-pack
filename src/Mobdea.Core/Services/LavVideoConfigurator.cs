using Microsoft.Win32;
using Mobdea.Core.Infrastructure;
using Mobdea.Core.Models;

namespace Mobdea.Core.Services;

/// <summary>
/// Applies LAV Video decoder policy in the per-user registry location that LAV
/// reads first. Only the documented HWAccel DWORD is written; codec enablement
/// is left to LAV defaults to avoid corrupting LAV's private bitmasks.
/// </summary>
public sealed class LavVideoConfigurator
{
    public const string LavVideoKey = @"Software\LAV\Video";
    private readonly Log _log;

    public LavVideoConfigurator(Log log) => _log = log;

    public HardwareDecoder ReadCurrent()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(LavVideoKey);
            var raw = key?.GetValue("HWAccel");
            return raw switch
            {
                int i when Enum.IsDefined(typeof(HardwareDecoder), i) => (HardwareDecoder)i,
                long l when l is >= 0 and <= 6 => (HardwareDecoder)l,
                _ => HardwareDecoder.None
            };
        }
        catch
        {
            return HardwareDecoder.None;
        }
    }

    public bool Apply(HardwareDecoder decoder)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(LavVideoKey, writable: true);
            key.SetValue("HWAccel", (int)decoder, RegistryValueKind.DWord);
            _log.Info("LAV", $"HWAccel set to {(int)decoder} ({decoder}).");
            return true;
        }
        catch (Exception ex)
        {
            _log.Error("LAV", ex);
            return false;
        }
    }

    public bool Clear()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(LavVideoKey, writable: true);
            key?.DeleteValue("HWAccel", throwOnMissingValue: false);
            return true;
        }
        catch (Exception ex)
        {
            _log.Error("LAV", ex);
            return false;
        }
    }

    public static string Describe(HardwareDecoder decoder) => decoder switch
    {
        HardwareDecoder.None => "Software decoding",
        HardwareDecoder.NvidiaCuda => "NVIDIA CUDA (NVDEC)",
        HardwareDecoder.IntelQuickSync => "Intel QuickSync",
        HardwareDecoder.Dxva2Native => "DXVA2 Native",
        HardwareDecoder.Dxva2CopyBack => "DXVA2 Copy-Back",
        HardwareDecoder.D3D11Native => "D3D11 Native",
        HardwareDecoder.D3D11CopyBack => "D3D11 Copy-Back",
        _ => decoder.ToString()
    };
}
