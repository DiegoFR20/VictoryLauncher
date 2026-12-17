using System.Runtime.InteropServices;

namespace VictoryLauncher.Infrastructure.Services;

// PDH translates English counter names. Missing providers remain unavailable.
internal sealed class WindowsCounters : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Item
    {
        public IntPtr Name;
        public uint Status;
        public double Value;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQueryW(string? source, UIntPtr user, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounterW(IntPtr query, string path, UIntPtr user, out IntPtr handle);
    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint bytes, out uint count, IntPtr data);
    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(IntPtr query);

    private readonly IntPtr _query, _processors, _engines, _memory;
    private readonly string _prefix;

    public WindowsCounters(int pid)
    {
        _prefix = $"pid_{pid}_";
        if (PdhOpenQueryW(null, 0, out _query) != 0) return;
        _processors = Add(@"\Processor Information(*)\% Processor Time");
        _engines = Add(@"\GPU Engine(*)\Utilization Percentage");
        _memory = Add(@"\GPU Process Memory(*)\Dedicated Usage");
        PdhCollectQueryData(_query);
    }

    private IntPtr Add(string path) => PdhAddEnglishCounterW(_query, path, 0, out var h) == 0 ? h : 0;

    private static IEnumerable<(string Name, double Value)> Values(IntPtr counter)
    {
        if (counter == 0) yield break;
        uint bytes = 0;
        const uint number = 0x200;
        PdhGetFormattedCounterArrayW(counter, number, ref bytes, out _, 0);
        if (bytes is 0 or > 16777216) yield break;
        var memory = Marshal.AllocHGlobal((int)bytes);
        try
        {
            if (PdhGetFormattedCounterArrayW(counter, number, ref bytes, out var count, memory) != 0) yield break;
            var stride = Marshal.SizeOf<Item>();
            for (var i = 0; i < count && (i + 1L) * stride <= bytes; i++)
            {
                var item = Marshal.PtrToStructure<Item>(memory + i * stride);
                if (item.Status > 1 || !double.IsFinite(item.Value) || item.Value < 0) continue;
                yield return (Marshal.PtrToStringUni(item.Name) ?? "", item.Value);
            }
        }
        finally { Marshal.FreeHGlobal(memory); }
    }

    public (double[] Cores, double? Gpu, long? Vram) Read()
    {
        if (_query == 0 || PdhCollectQueryData(_query) != 0) return ([], null, null);
        var cores = Values(_processors).Where(v => v.Name.Length > 0 && v.Name.All(c => char.IsAsciiDigit(c) || c == ','))
            .OrderBy(v => v.Name, NaturalOrder)
            .Select(v => Math.Round(Math.Min(v.Value, 100), 1)).ToArray();
        var gpu = Values(_engines).Where(v => v.Name.StartsWith(_prefix, StringComparison.OrdinalIgnoreCase))
            .Select(v => (double?)Math.Min(100, v.Value)).Max();
        var memory = Values(_memory).Where(v => v.Name.StartsWith(_prefix, StringComparison.OrdinalIgnoreCase)).ToArray();
        return (cores, gpu, memory.Length == 0 ? null : (long)(memory.Sum(v => v.Value) / 1048576));
    }

    private static readonly StringComparer NaturalOrder = StringComparer.Create(
        System.Globalization.CultureInfo.InvariantCulture, System.Globalization.CompareOptions.NumericOrdering);

    public void Dispose() { if (_query != 0) PdhCloseQuery(_query); }
}
