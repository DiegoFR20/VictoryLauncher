using System.Security.Cryptography;
using System.Text;
using VictoryLauncher.Application.Interfaces;
using VictoryLauncher.Domain.Models;
using VictoryLauncher.Infrastructure.Engine;

namespace VictoryLauncher.Infrastructure.Services;

public sealed class GameGraphics : IGameGraphics
{
    private static readonly UTF8Encoding Encoding = new(false, true);
    private static readonly string[] Toggle = ["default", "off", "on"];
    private static readonly string[] Quality = ["default", "low", "medium", "high", "ultra"];
    private const string Lighting = "Lighting & shadows  ·  untested";
    private const string Surface = "Materials & effects  ·  untested";
    private const string Post = "Post-processing";
    private static readonly Dictionary<string, (string Group, string Label, string[] Values)> Fields = new()
    {
        ["directional_shadow_quality"] = (Lighting, "Sun shadows", Quality),
        ["local_shadow_quality"] = (Lighting, "Local light shadows", Quality),
        ["shadow_soft_shadows"] = (Lighting, "Soft shadows", Quality),
        ["shadow_grass_shadows"] = (Lighting, "Grass shadows", Quality),
        ["shadow_long_shadows"] = (Lighting, "Long shadows", Toggle),
        ["lighting_quality"] = (Lighting, "Lighting", Quality),
        ["global_illumination_quality"] = (Lighting, "Global illumination", Quality),
        ["volumetrics_lighting_quality"] = (Lighting, "Volumetric lighting", Quality),
        ["reflection_quality"] = (Surface, "Reflections", Quality),
        ["mirror_quality"] = (Surface, "Mirrors", Quality),
        ["particle_quality"] = (Surface, "Particles", Quality),
        ["texture_quality"] = (Surface, "Textures", Quality),
        ["volumetrics_quality"] = (Surface, "Fog and light shafts", Quality),
        ["water_quality"] = (Surface, "Water", Quality),
        ["motion_blur"] = (Post, "Motion blur", Toggle),
        ["depth_of_field"] = (Post, "Depth of field", Toggle),
        ["vignette"] = (Post, "Vignette", Toggle),
        ["dark_edges"] = (Post, "Dark screen edges", Toggle),
        ["heat_haze"] = (Post, "Heat haze", Toggle)
    };

    private sealed record Field(GameOption Option, int Offset);

    private static Dictionary<string, Field> Parse(string text)
    {
        var result = new Dictionary<string, Field>();
        var section = "";
        var offset = 0;
        foreach (var line in text.Split('\n'))
        {
            var content = line.Split(';', 2)[0].Trim().TrimStart('\uFEFF');
            if (content.StartsWith('[')) section = content;
            var assignment = content.Split('=', 2, StringSplitOptions.TrimEntries);
            var key = assignment[0];
            if (assignment.Length == 2 && Fields.TryGetValue(key, out var field) &&
                section == (field.Group == Post ? "[picture]" : "[untested]"))
            {
                var value = assignment[1];
                if (!field.Values.Contains(value) || result.ContainsKey(key))
                    throw new InvalidDataException($"Unexpected or duplicate setting: {key}");
                var start = line.IndexOf(value, line.IndexOf('=') + 1, StringComparison.Ordinal);
                result.Add(key, new(new(key, field.Label, field.Group, field.Values, value), offset + start));
            }
            offset += line.Length + 1;
        }
        if (result.Count == 0) throw new InvalidDataException("No supported graphics keys found.");
        return result;
    }

    private static (string Path, string Text, string Revision) Read(GameSettings settings)
    {
        settings.Validate();
        var path = Path.GetFullPath(Path.Combine(settings.EngineDirectory, "runtime", "data", "7952987A", "settings.ini"));
        LocalPath.RejectLinks(path);
        var text = Encoding.GetString(File.ReadAllBytes(path));
        return (path, text, Convert.ToHexString(SHA256.HashData(Encoding.GetBytes(text))));
    }

    internal static string? DefaultFor(string key, string build) =>
        build == "E1D68F76CAA5A56AF31EA7D83C397016ECC397D05855A3F8009ABA0FA95278D5" &&
        key is "depth_of_field" or "vignette" or "dark_edges" or "heat_haze" ? "on" : null;

    private static string IdentifyBuild(string engine)
    {
        try
        {
            var path = Path.Combine(engine, "bin", "vodka.exe");
            LocalPath.RejectLinks(path);
            using var stream = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(stream));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { return ""; }
    }

    public Task<GraphicsDocument> LoadAsync(GameSettings settings) => Task.Run(() =>
    {
        var (path, text, revision) = Read(settings);
        var fields = Parse(text);
        var build = IdentifyBuild(settings.EngineDirectory);
        return new GraphicsDocument(path, revision,
            Fields.Keys.Where(fields.ContainsKey).Select(k => fields[k].Option with { KnownDefault = DefaultFor(k, build) }).ToArray());
    });

    public Task<string> ApplyAsync(GameSettings settings, string revision, IReadOnlyDictionary<string, string> changes)
        => Task.Run(() =>
    {
        using var lease = EngineProcessManager.AcquireOperation();
        EngineUpdates.RequireIdle(settings.EngineDirectory);
        var (path, text, actual) = Read(settings);
        if (revision != actual) throw new IOException("Settings changed on disk. Reload before editing.");
        var fields = Parse(text);
        var edits = new List<(Field Field, string Value)>();
        foreach (var (key, value) in changes)
        {
            if (!fields.TryGetValue(key, out var field) || !field.Option.Choices.Contains(value))
                throw new InvalidDataException("Unsupported setting: " + key);
            if (field.Option.Value != value) edits.Add((field, value));
        }
        if (edits.Count == 0) throw new InvalidOperationException("No changes to apply.");
        var updated = new StringBuilder(text);
        foreach (var (field, value) in edits.OrderByDescending(x => x.Field.Offset))
            updated.Remove(field.Offset, field.Option.Value.Length).Insert(field.Offset, value);

        var suffix = Guid.NewGuid().ToString("N");
        var temp = path + "." + suffix + ".tmp";
        var backup = path + "." + suffix + ".bak";
        using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            stream.Write(Encoding.GetBytes(updated.ToString()));
            stream.Flush(true);
        }
        try
        {
            EngineProcessManager.EnsureEngineIsNotRunning();
            if (Read(settings).Revision != revision) throw new IOException("Settings changed. Reload first.");
            File.Replace(temp, path, backup);
            return backup;
        }
        finally { File.Delete(temp); }
    });
}
