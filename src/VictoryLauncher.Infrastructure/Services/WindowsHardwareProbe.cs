using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;
using VictoryLauncher.Application.Interfaces;
using VictoryLauncher.Domain.Models;

namespace VictoryLauncher.Infrastructure.Services;

[SupportedOSPlatform("windows")]
public sealed class WindowsHardwareProbe : IHardwareProbe
{
    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetPhysicallyInstalledSystemMemory(out ulong kibibytes);

    public Task<HardwareSnapshot> InspectAsync() => Task.Run(() =>
    {
        var cpu = Read(() => Registry.GetValue(
            @"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0",
            "ProcessorNameString", null) as string);
        long? ram = GetPhysicallyInstalledSystemMemory(out var kib)
            && kib is > 0 and <= long.MaxValue / 1024 ? (long)kib * 1024 : null;
        return new HardwareSnapshot(cpu?.Trim(), ram, Read(Adapters) ?? []);
    });

    private static T? Read<T>(Func<T?> read) where T : class
    {
        try { return read(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    private static GraphicsAdapter[] Adapters()
    {
        using var map = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DEVICEMAP\VIDEO");
        if (map is null) return [];
        const string prefix = @"\Registry\Machine\System\CurrentControlSet\Control\Video\";
        var adapters = new Dictionary<Guid, GraphicsAdapter>();
        foreach (var name in map.GetValueNames().Order(StringComparer.OrdinalIgnoreCase))
        {
            var path = Read(() => map.GetValue(name) as string);
            if (path is null || !path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            var parts = path[prefix.Length..].Split('\\');
            if (parts.Length != 2 || !Guid.TryParse(parts[0], out var id) || !int.TryParse(parts[1], out _))
                continue;

            // One adapter can expose several display outputs under the same video GUID.
            var adapter = Read(() =>
            {
                using var key = Registry.LocalMachine.OpenSubKey(path[@"\Registry\Machine\".Length..]);
                if (key?.GetValue("DriverDesc") is not string label || string.IsNullOrWhiteSpace(label))
                    return null;
                var bytes = key.GetValue("HardwareInformation.qwMemorySize") as long?;
                var version = key.GetValue("DriverVersion") as string;
                return new GraphicsAdapter(label.Trim(), bytes > 0 ? bytes : null, version?.Trim());
            });
            if (adapter is null) continue;
            if (adapters.TryGetValue(id, out var prior))
                adapter = prior with
                {
                    VideoMemoryBytes = prior.VideoMemoryBytes ?? adapter.VideoMemoryBytes,
                    DriverVersion = prior.DriverVersion ?? adapter.DriverVersion
                };
            adapters[id] = adapter;
        }
        return adapters.Values.ToArray();
    }
}
