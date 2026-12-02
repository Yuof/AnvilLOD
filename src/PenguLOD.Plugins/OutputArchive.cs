using System.IO.Compression;
using System.Security.Cryptography;
using PenguLOD.Core.Pipeline;

namespace PenguLOD.Plugins;

internal static class OutputArchive
{
    private const string Marker = "PenguLOD generated output ZIP";

    internal static string Write(PipelineStageState stage, IProgress<string>? progress, CancellationToken ct)
    {
        var snapshot = stage.Output ?? throw new InvalidDataException("Missing output inventory for " + stage.Plan.Title);
        string root = stage.Plan.OutputFolder;
        string destination = Path.TrimEndingDirectorySeparator(root) + ".zip";
        if (new FileInfo(destination).LinkTarget is not null || Directory.Exists(destination))
            throw new IOException("ZIP destination is a directory or symbolic link: " + destination);
        bool replace = File.Exists(destination);
        if (replace)
        {
            bool generated;
            try
            {
                using var previous = ZipFile.OpenRead(destination);
                generated = previous.Comment == Marker;
            }
            catch (InvalidDataException) { generated = false; }
            if (!generated)
                throw new IOException("Choose another output name or move the existing ZIP: " + destination);
        }

        string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        progress?.Report($"Compressing {stage.Plan.Title} to {destination}...");
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var zip = new ZipArchive(file, ZipArchiveMode.Create) { Comment = Marker })
            {
                var buffer = new byte[128 * 1024];
                foreach (var (relative, expected) in snapshot.Files.OrderBy(k => k.Key, StringComparer.Ordinal))
                    if (!UserOwnedFiles.Contains(relative)) Add(relative, expected);
                // The SKSE INI is user-editable and is deliberately outside the generation receipt.
                foreach (string relative in UserOwnedFiles.Existing(root))
                    if (!relative.Equals("meta.ini", StringComparison.OrdinalIgnoreCase)) Add(relative, null);

                void Add(string relative, string? expected)
                {
                    ct.ThrowIfCancellationRequested();
                    using var source = File.OpenRead(OutputSnapshot.Resolve(root, relative));
                    using var entry = zip.CreateEntry(relative, CompressionLevel.Optimal).Open();
                    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    int read;
                    while ((read = source.Read(buffer)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        entry.Write(buffer, 0, read);
                        if (expected is not null) hash.AppendData(buffer, 0, read);
                    }
                    if (expected is not null && !Convert.ToHexString(hash.GetHashAndReset()).Equals(expected, StringComparison.OrdinalIgnoreCase))
                        throw new IOException("Published output changed during compression: " + relative);
                }
            }
            ct.ThrowIfCancellationRequested();
            File.Move(temporary, destination, overwrite: replace);
        }
        finally { File.Delete(temporary); }
        return destination;
    }
}
