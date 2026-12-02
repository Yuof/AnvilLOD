using System.Collections.Concurrent;
using PenguLOD.Core.Pipeline;

namespace PenguLOD.Core.Lod;

/// <summary>
/// Object LOD shapes without an alpha property are still alpha-tested by the engine's LOD shader, so a diffuse texture whose alpha
/// channel holds something other than opacity (ship hulls: gloss) comes out full of holes. Vanilla and DynDOLOD LOD textures are
/// atlases with opaque alpha and never show it. A shape without an alpha property that points at such a texture is sent to an opaque
/// copy under <see cref="OutputRoot"/>; the original is never touched. The pipeline writes the copies.
/// </summary>
public sealed class OpaqueLodTextures(IAssetSource assets, Func<byte[], bool> isTranslucent)
{
    public const string OutputRoot = "textures\\pengulod\\opaque\\";

    private readonly ConcurrentDictionary<string, Lazy<string?>> _mapped = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string> _conversions = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Opaque copies to write: output path (relative to the LOD output) → the texture it comes from.</summary>
    public IReadOnlyDictionary<string, string> Conversions => _conversions;

    /// <summary>The opaque copy's path for a diffuse texture of a shape without an alpha property, or null to leave the texture alone.</summary>
    public string? MapDiffuse(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        return _mapped.GetOrAdd(PbrLodTextures.Normalize(path), key => new(() => Compute(key))).Value;
    }

    private string? Compute(string p)
    {
        if (!p.EndsWith(".dds", StringComparison.OrdinalIgnoreCase) || !p.StartsWith("textures\\", StringComparison.OrdinalIgnoreCase)) return null;
        // Atlases and textures PenguLOD or TexGen made are opaque already (or alpha-tested on purpose through their own alpha property).
        if (p.StartsWith("textures\\pengulod\\", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("textures\\terrain\\", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("textures\\dyndolod\\", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("textures\\lod\\", StringComparison.OrdinalIgnoreCase)
            || p.EndsWith("lod.dds", StringComparison.OrdinalIgnoreCase)) return null;

        try
        {
            if (!assets.TryOpen(p, out var s)) return null;
            byte[] bytes;
            using (s)
            {
                if (s.CanSeek)
                {
                    bytes = new byte[checked((int)(s.Length - s.Position))];
                    s.ReadExactly(bytes);
                }
                else
                {
                    using var buffer = new MemoryStream();
                    s.CopyTo(buffer);
                    bytes = buffer.ToArray();
                }
            }
            if (!isTranslucent(bytes)) return null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException) { return null; }

        var output = OutputRoot + p["textures\\".Length..];
        _conversions[output] = p;
        return output;
    }
}
