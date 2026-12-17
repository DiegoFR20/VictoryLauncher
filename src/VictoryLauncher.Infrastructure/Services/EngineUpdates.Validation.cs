using System.IO.Compression;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using VictoryLauncher.Application.Interfaces;
using VictoryLauncher.Domain.Models;
using static VictoryLauncher.Infrastructure.Services.LocalPath;

namespace VictoryLauncher.Infrastructure.Services;

// Trusted release data must be supplied independently of the downloaded archive.
internal sealed record ReleaseProfile(string Tag, IReadOnlyDictionary<string, string> Binaries,
    IReadOnlyDictionary<string, string> LocalDependencies);

public sealed partial class EngineUpdates
{
    private readonly ReleaseProfile? _profile;

    private ReleaseProfile RequireProfile(EngineRelease release)
    {
        if (_profile == null || _profile.Tag != release.Tag || _profile.LocalDependencies.Count == 0)
            throw new InvalidDataException("No reviewed dependency profile for this release.");
        return _profile;
    }

    private void ValidateProfile(string engine, EngineRelease release, Change[] files)
    {
        var profile = RequireProfile(release);
        if (files.Length != profile.Binaries.Count || files.Any(file =>
            !profile.Binaries.TryGetValue(file.Name, out var expected) || file.After != expected))
            throw new InvalidDataException("Mixed or unknown binary versions.");
        var bin = Path.GetFullPath(Path.Combine(engine, "bin")) + Path.DirectorySeparatorChar;
        foreach (var (name, expected) in profile.LocalDependencies)
        {
            var path = Path.GetFullPath(Path.Combine(bin, name));
            if (!path.StartsWith(bin, StringComparison.OrdinalIgnoreCase) || Path.IsPathRooted(name))
                throw new InvalidDataException("Invalid dependency path.");
            Check(path, expected);
        }
    }

    private static void ValidateImage(Stream stream, string name)
    {
        try
        {
            using var reader = new PEReader(stream, PEStreamOptions.LeaveOpen);
            var headers = reader.PEHeaders;
            var coff = headers.CoffHeader;
            var dll = name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
            if (coff.Machine != Machine.Amd64 || headers.PEHeader?.Magic != PEMagic.PE32Plus ||
                !coff.Characteristics.HasFlag(Characteristics.ExecutableImage) ||
                coff.Characteristics.HasFlag(Characteristics.Dll) != dll ||
                headers.CorHeader != null || headers.SectionHeaders.IsEmpty ||
                headers.SectionHeaders.Any(s => s.PointerToRawData < 0 || s.SizeOfRawData < 0 ||
                    (long)s.PointerToRawData + s.SizeOfRawData > stream.Length))
                throw new InvalidDataException("Expected a complete native Windows x64 image: " + name);
        }
        catch (BadImageFormatException ex)
        {
            throw new InvalidDataException("Invalid PE image: " + name, ex);
        }
    }

    // Read the selected archive without loading executable code or writing to the installation.
    public Task<PackageInspection> InspectAsync(GameSettings settings, EngineRelease release, string archive,
        CancellationToken token) => Task.Run(async () =>
    {
        settings.Validate();
        ReleaseCatalog.Validate(release);
        RejectLinks(Path.GetFullPath(archive));
        using var input = File.OpenRead(archive);
        return await InspectStreamAsync(settings, release, input, token);
    }, token);

    private async Task<PackageInspection> InspectStreamAsync(GameSettings settings, EngineRelease release, Stream input, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (input.Length != release.Length ||
            !Convert.ToHexString(await SHA256.HashDataAsync(input, token)).Equals(release.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Release size or SHA-256 mismatch.");
        token.ThrowIfCancellationRequested();
        input.Position = 0;
        using var zip = new ZipArchive(input, ZipArchiveMode.Read);
        var published = IsPublishedPackage(release, zip);
        var installed = published ? null : Inventory(settings.EngineDirectory);
        if (!published && !SupportedLayout(zip, installed!)) return new PackageInspection(PackageStatus.IncompatibleLayout, 0);
        var files = new List<Change>();
        foreach (var entry in zip.Entries)
        {
            token.ThrowIfCancellationRequested();
            if (published && !BinaryName(entry.FullName)) continue;
            using var original = entry.Open();
            using var data = new MemoryStream((int)entry.Length);
            var buffer = new byte[81920];
            while (data.Length < entry.Length)
            {
                token.ThrowIfCancellationRequested();
                var count = original.Read(buffer, 0, (int)Math.Min(buffer.Length, entry.Length - data.Length));
                if (count == 0) throw new InvalidDataException("Incomplete image.");
                data.Write(buffer, 0, count);
            }
            if (original.ReadByte() != -1) throw new InvalidDataException("Unexpected data.");
            data.Position = 0;
            ValidateImage(data, entry.FullName);
            data.Position = 0;
            files.Add(new(entry.FullName, installed?[entry.FullName] ?? "", Convert.ToHexString(SHA256.HashData(data))));
        }
        if (published || _profile?.Tag != release.Tag)
            return new PackageInspection(PackageStatus.UnverifiedDependencies, files.Count);
        ValidateProfile(settings.EngineDirectory, release, files.ToArray());
        return new PackageInspection(PackageStatus.Verified, files.Count);
    }

    // Recognition only. Never use the publisher's own ZIP as a dependency approval profile.
    private static bool IsPublishedPackage(EngineRelease release, ZipArchive zip)
    {
        if (release.Tag != "v1.4.1" || release.Length != 12778765 ||
            !release.Sha256.Equals("C3E189D847B7343B54243DB480B13E946F72A5FD5FD2C24F9510C5457277E9F1", StringComparison.OrdinalIgnoreCase))
            return false;
        var expected = new Dictionary<string, long>(StringComparer.Ordinal)
        {
            ["vodka.exe"] = 27846144, ["vodka-launcher.exe"] = 15324672,
            ["LICENSE"] = 35823, ["README.md"] = 32848, ["README.zh-CN.md"] = 8442,
            ["play.ps1"] = 5428, ["CHANGELOG.md"] = 101539, ["scripts/get-runtimes.ps1"] = 23203,
            ["scripts/shader-pack.sha256"] = 15896, ["licenses/D3D12MA-LICENSE.txt"] = 1118,
            ["licenses/D3D12MA-NOTICES.txt"] = 2839, ["licenses/VI-Ultrawide-CREDITS.txt"] = 289
        };
        foreach (var entry in zip.Entries)
            if (!expected.Remove(entry.FullName, out var length) || entry.Length != length)
                throw new InvalidDataException("Unexpected release layout.");
        return expected.Count == 0;
    }

    private static bool SupportedLayout(ZipArchive zip, Dictionary<string, string> installed)
    {
        if (zip.Entries.Count != installed.Count || zip.Entries.Count > 128) return false;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long remaining = 2L * 1024 * 1024 * 1024;
        foreach (var entry in zip.Entries)
        {
            if (!installed.ContainsKey(entry.FullName) || !seen.Add(entry.FullName) ||
                entry.Length is <= 0 or > 268435456 || entry.Length > remaining ||
                ((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000 ||
                (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0)
                return false;
            remaining -= entry.Length;
        }
        return true;
    }
}
