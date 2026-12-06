using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Mobdea.Core.Infrastructure;
using Mobdea.Core.Models;

namespace Mobdea.Core.Services;

/// <summary>
/// Detects display adapters from the Windows display class registry and derives
/// the LAV decoder modes that are safe to offer. Registry values are treated as
/// untrusted display metadata; no vendor SDK is required.
/// </summary>
public sealed class GpuDetectionService
{
    private const string DisplayClassKey =
        @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

    private readonly Log _log;

    public GpuDetectionService(Log log) => _log = log;

    public GpuReport Detect()
    {
        var adapters = new List<GpuAdapter>();
        try
        {
            using var classKey = Registry.LocalMachine.OpenSubKey(DisplayClassKey);
            if (classKey is not null)
            {
                foreach (var subName in classKey.GetSubKeyNames().Where(n => n.Length == 4 && n.All(char.IsAsciiDigit)))
                {
                    using var sub = classKey.OpenSubKey(subName);
                    if (sub is null) continue;

                    var name = FirstNonEmpty(
                        sub.GetValue("DriverDesc") as string,
                        sub.GetValue("Device Description") as string,
                        sub.GetValue("HardwareInformation.AdapterString") as string);

                    if (string.IsNullOrWhiteSpace(name) || IsSoftwareAdapter(name))
                    {
                        continue;
                    }

                    var provider = sub.GetValue("ProviderName") as string ?? "";
                    var hardwareId = FirstNonEmpty(
                        sub.GetValue("MatchingDeviceId") as string,
                        sub.GetValue("HardwareID") as string,
                        "") ?? "";
                    var vendor = DetectVendor(name, provider, hardwareId);
                    var memory = ReadQword(sub.GetValue("HardwareInformation.qwMemorySize"));
                    var driverVersion = FirstNonEmpty(
                        sub.GetValue("DriverVersion") as string,
                        sub.GetValue("DriverDate") as string,
                        "Unknown") ?? "Unknown";

                    var (supported, recommended) = DescribeCapabilities(vendor, Environment.OSVersion.Version);
                    adapters.Add(new GpuAdapter(name.Trim(), vendor, driverVersion, memory,
                        supported, recommended, $"HKLM\\...\\{subName}"));
                }
            }
        }
        catch (Exception ex)
        {
            _log.Error("Gpu", ex);
        }

        var unique = adapters
            .GroupBy(a => $"{a.Name}|{a.Vendor}", StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderByDescending(a => a.Vendor is not GpuVendor.Microsoft and not GpuVendor.Unknown)
            .ThenByDescending(a => a.DedicatedMemoryBytes ?? 0)
            .ToArray();

        var preferred = unique.FirstOrDefault(a => a.Vendor is GpuVendor.Nvidia or GpuVendor.Amd or GpuVendor.Intel)
                        ?? unique.FirstOrDefault();

        var summary = preferred is null
            ? "No hardware display adapter was detected. Software decoding will be used."
            : $"{preferred.Name} · {preferred.VendorDisplay} · {FormatBytes(preferred.DedicatedMemoryBytes)} video memory";

        if (unique.Length == 0)
        {
            var fallback = new GpuAdapter(
                "Microsoft Basic Display Adapter", GpuVendor.Microsoft, "Unknown", null,
                [HardwareDecoder.None], HardwareDecoder.None, "fallback");
            unique = [fallback];
            preferred = fallback;
        }

        var report = new GpuReport(unique, preferred, DateTimeOffset.Now, summary);
        _log.Info("Gpu", summary);
        return report;
    }

    public HardwareDecoder GetRecommendedDecoder(GpuReport report, VideoCodecMask mask = VideoCodecMask.All)
    {
        _ = mask;
        return report.Preferred?.RecommendedDecoder ?? HardwareDecoder.D3D11CopyBack;
    }

    private static (IReadOnlyList<HardwareDecoder>, HardwareDecoder) DescribeCapabilities(GpuVendor vendor, Version os)
    {
        if (vendor == GpuVendor.Microsoft || vendor == GpuVendor.Unknown)
        {
            return ([HardwareDecoder.None], HardwareDecoder.None);
        }

        var modern = os.Build >= 10240;
        var modes = new List<HardwareDecoder>();
        if (modern)
        {
            modes.Add(HardwareDecoder.D3D11Native);
            modes.Add(HardwareDecoder.D3D11CopyBack);
        }

        modes.Add(HardwareDecoder.Dxva2Native);
        modes.Add(HardwareDecoder.Dxva2CopyBack);

        if (vendor == GpuVendor.Nvidia)
        {
            modes.Add(HardwareDecoder.NvidiaCuda);
            return (modes, HardwareDecoder.D3D11Native);
        }

        if (vendor == GpuVendor.Intel)
        {
            modes.Add(HardwareDecoder.IntelQuickSync);
            return (modes, HardwareDecoder.D3D11Native);
        }

        return (modes, HardwareDecoder.D3D11Native);
    }

    private static GpuVendor DetectVendor(string name, string provider, string hardwareId)
    {
        var text = $"{name} {provider} {hardwareId}";
        if (text.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) || text.Contains("VEN_10DE", StringComparison.OrdinalIgnoreCase))
            return GpuVendor.Nvidia;
        if (text.Contains("AMD", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Advanced Micro Devices", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Radeon", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("VEN_1002", StringComparison.OrdinalIgnoreCase))
            return GpuVendor.Amd;
        if (text.Contains("Intel", StringComparison.OrdinalIgnoreCase) || text.Contains("VEN_8086", StringComparison.OrdinalIgnoreCase))
            return GpuVendor.Intel;
        if (text.Contains("Microsoft", StringComparison.OrdinalIgnoreCase))
            return GpuVendor.Microsoft;
        return GpuVendor.Unknown;
    }

    private static bool IsSoftwareAdapter(string name) =>
        name.Contains("Remote", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Parsec", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Virtual", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Mirror Driver", StringComparison.OrdinalIgnoreCase);

    private static string? FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

    private static long? ReadQword(object? value) => value switch
    {
        long l when l > 0 => l,
        int i when i > 0 => i,
        byte[] { Length: >= 8 } bytes => BitConverter.ToInt64(bytes, 0) is var q && q > 0 ? q : null,
        _ => null
    };

    public static string FormatBytes(long? bytes)
    {
        if (bytes is null or <= 0) return "—";
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var value = (double)bytes.Value;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return $"{value:0.#} {units[unit]}";
    }
}
