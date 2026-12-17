using System.Text;
using VictoryLauncher.Application;

namespace VictoryLauncher.Infrastructure.Services;

// Sample only appended bytes. Persist categories, never raw lines or local paths.
internal sealed class SessionLogObserver(string file)
{
    private long _offset = Length(file);

    private static long Length(string file)
    {
        try { return new FileInfo(file).Length; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }

    public string[] Poll()
    {
        try
        {
            var size = Length(file);
            if (size < _offset) _offset = 0;
            if (size == _offset) return [];
            LocalPath.RejectLinks(file);
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            stream.Position = Math.Max(_offset, size - 65536);
            var buffer = new byte[size - stream.Position];
            var n = stream.Read(buffer, 0, buffer.Length);
            _offset = stream.Position;
            var markers = new HashSet<string>();
            foreach (var line in Encoding.UTF8.GetString(buffer, 0, n).Split('\n'))
            {
                var level = DiagnosticText.Level(line);
                if (level is "Error" or "Warning") markers.Add(level);
                if (line.Contains("shader", StringComparison.OrdinalIgnoreCase)) markers.Add("Shader");
                if (line.Contains("pipeline", StringComparison.OrdinalIgnoreCase)) markers.Add("Pipeline");
                if (line.Contains("cache", StringComparison.OrdinalIgnoreCase)) markers.Add("Cache");
            }
            return markers.ToArray();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return []; }
    }
}
