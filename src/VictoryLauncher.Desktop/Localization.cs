using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Data;
using System.Windows.Markup;

namespace VictoryLauncher.Desktop;

public sealed record UiLanguage(string Tag, string Name);

public static class Localization
{
    public static UiLanguage[] Languages { get; } =
    [
        new("en-US", "English"), new("pt-BR", "Português (Brasil)"), new("es-ES", "Español")
    ];

    private static readonly Dictionary<string, string[]> Rows = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> Keys = new(StringComparer.Ordinal);
    private static readonly List<(string Prefix, string Suffix, string[] Formats)> NumericMessages = [];

    static Localization()
    {
        using var reader = new StreamReader(typeof(Localization).Assembly
            .GetManifestResourceStream("VictoryLauncher.Desktop.Languages.txt")!);
        while (reader.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var columns = line.Split('|');
            if (columns.Length != Languages.Length + 1 || columns.Any(string.IsNullOrWhiteSpace))
                throw new InvalidDataException("Invalid translation: " + columns[0]);
            Keys.Add(columns[0], columns[1]);
            Rows.Add(columns[1], columns[1..]);
            var parts = columns[1].Split("{0}");
            if (parts.Length == 2 && !columns[1].Contains("{1}"))
                NumericMessages.Add((parts[0], parts[1], Rows[columns[1]]));
        }
    }

    public static UiLanguage Resolve(string? tag) => Languages.FirstOrDefault(x =>
        string.Equals(x.Tag, tag, StringComparison.OrdinalIgnoreCase)) ?? Languages[0];

    internal static string Key(string key) => Keys[key];

    public static string Translate(string value, string tag)
    {
        var index = Array.IndexOf(Languages, Resolve(tag));
        if (index <= 0) return value == "default" ? "Automatic (game)" : value;
        if (Rows.TryGetValue(value, out var row)) return row[index];
        var colon = value.IndexOf(": ", StringComparison.Ordinal);
        if (colon > 0 && Rows.TryGetValue(value[..(colon + 1)], out var prefixRow))
            return prefixRow[index] + " " + Translate(value[(colon + 2)..], tag);
        foreach (var start in new[] { "Log exported to", "Check config/settings.json and restart. File preserved.",
            "Could not start", "Rollback failed. Original saves preserved at" })
            if (value.StartsWith(start + " ", StringComparison.Ordinal))
                return Rows[start][index] + value[start.Length..];
        foreach (var suffix in new[] { " Log incomplete: ", " Could not save history: " })
        {
            var at = value.IndexOf(suffix, StringComparison.Ordinal);
            if (at > 0) return Translate(value[..at], tag) + " " + Translate(value[(at + 1)..], tag);
        }
        foreach (var (prefix, suffix, formats) in NumericMessages)
        {
            if (value.Length <= prefix.Length + suffix.Length ||
                !value.StartsWith(prefix, StringComparison.Ordinal) || !value.EndsWith(suffix, StringComparison.Ordinal)) continue;
            var number = value[prefix.Length..^suffix.Length];
            if (int.TryParse(number, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _))
                return string.Format(CultureInfo.InvariantCulture, formats[index], number);
        }
        // The text after the separator is a user-supplied backup name.
        foreach (var action in new[] { "Restored", "SHA-256 verified" })
            if (value.StartsWith(action + " • ", StringComparison.Ordinal))
                return Rows[action][index] + value[action.Length..];
        if (value.Contains(@":\") || value.StartsWith(@"\\")) return value;
        value = value.Replace(" exited with code ", " " + Rows["exited with code"][index] + " ", StringComparison.Ordinal);
        var lineCount = System.Text.RegularExpressions.Regex.Match(value, @"^(\d+) of (\d+) lines");
        if (lineCount.Success)
            value = string.Format(Rows["{0} of {1} lines"][index], lineCount.Groups[1].Value, lineCount.Groups[2].Value)
                + value[lineCount.Length..];
        foreach (var fragment in new[] { "Version unavailable", "SDL3, FSR loader and D3D12 core found",
            "MiB cached", "GiB free", "Cache directory not found", "Render scale", "Last session",
            "Last modified", " files", "Applied. Previous settings saved as",
            "SHA-256 verified", "Backup verified", "Restored", "Recent excerpt only", "Completed", "Failed", "Cancelled",
            "Incomplete log", " jobs", " remaining", "Missing:" })
            value = value.Replace(fragment, (fragment.StartsWith(' ') ? " " : "") + Rows[fragment.Trim()][index], StringComparison.Ordinal);
        return value;
    }
}

// Bind to the window's language so templates and currently visible pages update in place.
public sealed class TrExtension : MarkupExtension, IMultiValueConverter
{
    public string? Id { get; set; }
    public string? Path { get; set; }

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        var binding = new MultiBinding { Converter = this, Mode = BindingMode.OneWay };
        binding.Bindings.Add(new Binding("Language") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Window), 1) });
        binding.Bindings.Add(Id == null ? new Binding(Path ?? ".") : new Binding { Source = Localization.Key(Id) });
        return binding.ProvideValue(serviceProvider);
    }

    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
        values[0] is XmlLanguage language && values[1] is string text ? Localization.Translate(text, language.IetfLanguageTag) : "";

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
