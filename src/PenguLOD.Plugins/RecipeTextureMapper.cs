using System.Collections.Concurrent;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PenguLOD.Core.Lod;
using PenguLOD.Core.Pipeline;
using PenguLOD.Core.Textures;
using PenguLOD.Core.World;
using PenguLOD.Meshes;
using PenguLOD.Meshes.Nif;
using PenguLOD.Textures;

namespace PenguLOD.Plugins;

/// <summary>Applies recipe UV layouts and builds isolated atlases for record/season texture sets.</summary>
public sealed class RecipeTextureMapper
{
    private readonly TextureRecipeSet _recipes;
    private readonly string _recipeFingerprint;
    private readonly IReadOnlyDictionary<string, TextureRecipePlan> _plans;
    private readonly HashSet<string> _explicitInputs;
    private readonly TextureRecipeLayout _layout;
    private readonly IAssetSource _assets;
    private readonly Func<string, byte[]?> _read;
    private readonly Func<string, Stream?>? _open;
    private readonly string _output;
    private readonly Action<string> _warn;
    private readonly float? _pbrBrightness;
    private readonly TruePbrCatalog? _pbrCatalog;
    private readonly object _warnGate = new();
    // A render holds its source files and, as tiles are read from a stored mip, images below four times a tile's size per side:
    // a variant of a 16K albedo and normal pair peaks at about 1.5 GB. One render per 4 GiB of memory keeps them within a third of it.
    private readonly SemaphoreSlim _renderSlots = new(Math.Max(1, (int)(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (4L << 30))));
    private readonly ConcurrentDictionary<string, Lazy<(string Diffuse, string? Normal)>> _variants = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _hashes = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, MappingReport> _report = new(StringComparer.Ordinal);
    public sealed record MappingReport(string Shape, string Source, string Destination, string Status, string Detail)
    {
        public string Model { get; init; } = "";
    }
    public IReadOnlyList<MappingReport> Report => _report.Values.OrderBy(r => r.Model).ThenBy(r => r.Source).ThenBy(r => r.Shape).ToArray();

    /// <param name="pbrBrightness">
    /// With PBR object LOD on, its brightness: a tile read from a PBR albedo (<c>textures\pbr\…</c>) is converted for the LOD shader the
    /// way <see cref="PbrLodConverter"/> converts a whole texture. Null leaves such tiles as they are.
    /// </param>
    public RecipeTextureMapper(TextureRecipeSet recipes, IAssetSource assets, string output, Func<string, byte[]?>? readSource = null, Action<string>? warn = null,
        float? pbrBrightness = null, TruePbrCatalog? pbrCatalog = null, Func<string, Stream?>? openSource = null)
    {
        _recipes = recipes; _plans = recipes.Compile(); _assets = assets; _output = output; _pbrBrightness = pbrBrightness;
        _pbrCatalog = pbrCatalog ?? (pbrBrightness is not null ? TruePbrCatalog.Load(assets, (assets as AssetIndex)?.EnumeratePaths("pbrjsons\\")) : null);
        _recipeFingerprint = recipes.Fingerprint + (pbrBrightness is { } b ? FormattableString.Invariant($"|pbr:{b:R}") : "");
        _warn = warn ?? (_ => { });
        _explicitInputs = recipes.Entries.Select(e => e.Copy?.Source ?? e.Tile?.Source ?? e.Conversion!.Source)
            .SelectMany(p => p.Split('|')).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _read = readSource ?? ReadAsset;
        _open = openSource ?? (readSource is null ? OpenAsset : null);
        _layout = new(recipes, assets.Exists);
    }
    private Stream? OpenAsset(string path) => _assets.TryOpen(path, out var stream) ? stream : null;
    private byte[]? ReadAsset(string path)
    {
        if (!_assets.TryOpen(path, out var stream)) return null;
        using (stream) { using var buffer = new MemoryStream(); stream.CopyTo(buffer); return buffer.ToArray(); }
    }
    private string Hash(string path)
    {
        if (_hashes.TryGetValue(path, out var hash)) return hash;
        RunLimits.Check();
        string computed;
        if (_open is not null)
        {
            using var stream = _open(path);
            computed = stream is not null ? Convert.ToHexString(SHA256.HashData(stream)) : "missing";
        }
        else
            computed = _read(path) is { } bytes ? Convert.ToHexString(SHA256.HashData(bytes)) : "missing";
        return _hashes.GetOrAdd(path, computed);
    }

    // Content hashes, including missing alternatives, invalidate cached quads when a source
    // changes in place, appears, disappears, or is overridden by another archive/mod.
    public string InputFingerprint(IEnumerable<TextureVariant> variants)
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in _recipes.Entries)
            foreach (string source in (entry.Copy?.Source ?? entry.Tile?.Source ?? entry.Conversion!.Source).Split('|'))
            { paths.Add(source); paths.Add(TextureRecipeRenderer.Normal(source)); }
        var fullModels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var variant in variants)
        {
            paths.Add(GamePath.Normalize(variant.FullModel.StartsWith("meshes", StringComparison.OrdinalIgnoreCase) ? variant.FullModel : "meshes\\" + variant.FullModel));
            fullModels.Add(variant.FullModel);
            foreach (var alt in variant.Alternates)
                foreach (var texture in new[] { alt.Diffuse, alt.Normal }.OfType<string>().Where(p => p.Length > 0)) paths.Add(GamePath.NormalizeTexture(texture));
        }
        if (fullModels.Count > 0)
        {
            var discovered = new ConcurrentBag<string>();
            Parallel.ForEach(fullModels, RunLimits.Parallel(), fullModel =>
            {
                RunLimits.Check();
                if (ReadAsset(fullModel) is not { } model) return;
                try
                {
                    foreach (var texture in NifGeometryReader.Read(fullModel, model).Parts.SelectMany(p => p.Material.Textures.Take(2)).Where(p => !string.IsNullOrWhiteSpace(p)))
                        discovered.Add(GamePath.NormalizeTexture(texture));
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { /* The mesh loader reports malformed models. */ }
            });
            foreach (string texture in discovered) paths.Add(texture);
        }
        var ordered = paths.Order(StringComparer.OrdinalIgnoreCase).ToArray();
        var hashed = new string[ordered.Length];
        Parallel.For(0, ordered.Length, RunLimits.Parallel(), i => hashed[i] = ordered[i] + "=" + Hash(ordered[i]));
        return OutputSnapshot.HashText(_recipeFingerprint + "\n" + string.Join('\n', hashed));
    }

    public LodMeshPart? Map(LodMeshPart part, IReadOnlyList<TextureMatchInput> inputs) => Map("", part, inputs);

    public LodMeshPart? Map(string model, LodMeshPart part, IReadOnlyList<TextureMatchInput> inputs)
    {
        string source = GamePath.NormalizeTexture(part.Material.Textures[0]);
        try { return MapCore(model, part, inputs, source); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            string detail = ex.Message;
            if (ex is MissingReplacementTextureException)
            {
                var missing = part.Material.Textures.Where(p => !string.IsNullOrWhiteSpace(p))
                    .Where(p => !_assets.Exists(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                if (missing.Length == 0)
                {
                    detail += "; kept this material's supplied LOD textures and UVs. Other texture matches remain enabled.";
                    if (Record(model, part, source, source, "Fallback", detail))
                        lock (_warnGate) _warn($"Texture matching fallback for {model} [{part.Name}]: {detail}");
                    // Returning the original part also prevents the non-recipe matcher
                    // from applying a partial replacement after this fallback.
                    return part;
                }
                detail += "; cannot retain the supplied LOD material because its textures are also missing: " + string.Join(", ", missing);
            }
            Record(model, part, source, "", "Failed", detail);
            throw new InvalidDataException($"Recipe mapping for {model} [{part.Name}] ({source}): {detail}", ex);
        }
    }
    private LodMeshPart? MapCore(string model, LodMeshPart part, IReadOnlyList<TextureMatchInput> inputs, string source)
    {
        bool known = _plans.ContainsKey(source);
        string destination = source;
        Vector2 scale = Vector2.One, offset = Vector2.Zero;
        if (!known)
        {
            if (part.UVs.Length == 0 || part.UVs.Any(p => !float.IsFinite(p.X) || !float.IsFinite(p.Y))) return null;
            if (part.Material.Passthru is { } pt && (pt.UvScaleX != 1 || pt.UvScaleY != 1 || pt.UvOffsetX != 0 || pt.UvOffsetY != 0))
            { Record(model, part, source, source, "Retained", "Shader UV transform requires a separate full texture."); return null; }
            if (part.Material.Textures.Skip(2).Any(p => !string.IsNullOrWhiteSpace(p)))
            { Record(model, part, source, source, "Retained", "Additional texture channels require their original UVs."); return null; }
            var min = part.UVs.Aggregate(Vector2.Min); var max = part.UVs.Aggregate(Vector2.Max);
            RecipeUvMapping[] mappings;
            try { mappings = _layout.Find(source, min, max).Where(p => !p.Destination.Equals(source, StringComparison.OrdinalIgnoreCase)).ToArray(); }
            catch (FileNotFoundException ex)
            { Record(model, part, source, source, "Retained", ex.Message + "; retained the full texture."); return null; }
            if (mappings.Length == 0) return null;
            if (mappings.Length > 1)
            { Record(model, part, source, source, "Retained", "Several recipe layouts cover these UVs; kept the full texture to avoid an ambiguous remap."); return null; }
            destination = mappings[0].Destination; scale = mappings[0].Scale; offset = mappings[0].Offset;
        }
        var placements = _layout.Placements(destination);
        var contributors = placements.Select(p => p.Source).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var replacements = new Dictionary<string, RecipeTextureReplacement>(StringComparer.OrdinalIgnoreCase);
        foreach (var input in inputs)
        {
            string original = GamePath.NormalizeTexture(input.Diffuse);
            string diffuse = GamePath.NormalizeTexture(input.DesiredDiffuse);
            string? normal = string.IsNullOrWhiteSpace(input.DesiredNormal) ? null : GamePath.NormalizeTexture(input.DesiredNormal);
            bool changed = original != diffuse || !Same(input.Normal, normal);
            // The full shape already uses this atlas with identical slots. It is not a
            // source tile: substituting it into itself can create a normal-map cycle.
            if (known && Same(original, source) && Same(original, diffuse)
                && Same(input.Normal, normal) && Same(normal, part.Material.Textures.ElementAtOrDefault(1))) continue;
            if (!contributors.Contains(original))
            {
                // A patched full model can name a new texture without a record TXST.
                // Associate it only when the input, a sole contributor, or the shape's
                // complete atlas UV rectangle identifies exactly one original source.
                string? inferred = !known && inputs.Count == 1 && contributors.Contains(source) ? source : null;
                // Repeated/cropped tiles can all come from one source. A single matched
                // full shape identifies that source even when the atlas UVs wrap.
                if (inferred is null && inputs.Count == 1 && contributors.Count == 1) inferred = contributors.Single();
                if (inferred is null && inputs.Count == 1 && part.UVs.Length > 0)
                {
                    var min = part.UVs.Aggregate(Vector2.Min); var max = part.UVs.Aggregate(Vector2.Max);
                    var candidates = placements.Where(p => min.X >= p.Min.X && min.Y >= p.Min.Y && max.X <= p.Max.X && max.Y <= p.Max.Y)
                        .Where(p => _layout.Find(p.Source, (min - p.Offset) / p.Scale, (max - p.Offset) / p.Scale)
                            .Any(m => m.Destination == destination && m.Scale == p.Scale && m.Offset == p.Offset))
                        .Select(p => p.Source).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                    if (candidates.Length == 1) inferred = candidates[0];
                }
                if (inferred is not null) original = inferred;
                else
                {
                    if (changed && input.Alternate) throw new InvalidDataException("Alternate texture for " + input.Shape + " cannot be associated with a source tile in " + destination + ". Check the full-model and LOD shape names and recipe sources.");
                    Record(model, part, source, source, "Retained", "Full-model texture " + original + " cannot be associated with a unique atlas tile.");
                    continue;
                }
            }
            var replacement = new RecipeTextureReplacement(diffuse, normal);
            if (replacements.TryGetValue(original, out var previous) && previous != replacement)
                throw new InvalidDataException("Merged shapes assign different textures to the same atlas source " + original + ". Separate their LOD shapes or supply separate source tiles.");
            replacements[original] = replacement;
            // Explicit copy/conversion recipes can name the normal slot directly.
            // Carry normal aliases into those dependencies as well as automatic companions.
            if (normal is not null)
                foreach (string normalSource in new[] { input.Normal, TextureRecipeRenderer.Normal(original) }.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
                    if (_explicitInputs.Contains(normalSource) && !Same(normalSource, normal))
                    {
                        var normalReplacement = new RecipeTextureReplacement(normal, null);
                        if (replacements.TryGetValue(normalSource, out var previousNormal) && previousNormal != normalReplacement)
                            throw new InvalidDataException("Merged shapes assign different normals to the same recipe source " + normalSource);
                        replacements[normalSource] = normalReplacement;
                    }
        }
        // Retain unchanged source normals as well: their names need not follow the _n convention.
        bool needsVariant = replacements.Any(p => !Same(p.Key, p.Value.Diffuse)
            || p.Value.Normal is not null && !Same(TextureRecipeRenderer.Normal(p.Key), p.Value.Normal));
        string? normalPath = _assets.Exists(TextureRecipeRenderer.Normal(destination)) ? TextureRecipeRenderer.Normal(destination) : null;
        if (needsVariant || !_assets.Exists(destination))
        {
            var built = Build(destination, replacements);
            destination = built.Diffuse; normalPath = built.Normal;
        }
        else if (known) return part;
        var textures = part.Material.Textures.ToList(); textures[0] = destination;
        if (normalPath is not null) { while (textures.Count < 2) textures.Add(""); textures[1] = normalPath; }
        var mapped = Copy(part, part.Material with { Textures = textures }, part.UVs.Select(p => p * scale + offset).ToArray());
        Record(model, part, source, destination, needsVariant ? "Variant" : "Mapped", known ? "Recipe atlas rebuilt; original UVs retained." : "Recipe UV layout applied.");
        return mapped;
    }

    private (string Diffuse, string? Normal) Build(string destination, IReadOnlyDictionary<string, RecipeTextureReplacement> replacements)
    {
        string key = destination + "|" + _recipeFingerprint + "|" + JsonSerializer.Serialize(replacements.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase));
        var lazy = _variants.GetOrAdd(key, _ => new Lazy<(string Diffuse, string? Normal)>(() =>
        {
            _renderSlots.Wait();
            try
            {
                RunLimits.Check();
                return BuildCore(key, destination, replacements);
            }
            finally { _renderSlots.Release(); }
        }, LazyThreadSafetyMode.ExecutionAndPublication));
        try { return lazy.Value; }
        catch { _variants.TryRemove(key, out _); throw; }
    }

    private (string Diffuse, string? Normal) BuildCore(string key, string destination, IReadOnlyDictionary<string, RecipeTextureReplacement> replacements)
    {
        string scratch = Path.Combine(_output, ".recipe-build-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(scratch);
        try
        {
            void Save(RecipeRenderedTexture texture)
            { string path = GamePath.ToFileSystemPath(scratch, texture.Destination); Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllBytes(path, texture.Bytes); }
            byte[]? ReadGenerated(string path) { string file = GamePath.ToFileSystemPath(scratch, path); return File.Exists(file) ? File.ReadAllBytes(file) : null; }
            // Atlas tiles often share one source; a variant reads each file once.
            var sources = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase);
            byte[]? Read(string path) => sources.TryGetValue(path, out var bytes) ? bytes : sources[path] = _read(path);
            var renderer = new TextureRecipeRenderer(_recipes, Read, Save, replacements: replacements, readGenerated: ReadGenerated,
                prepareSource: _pbrBrightness is null ? null : ForLodShader);
            byte[] diffuse = renderer.Build(destination); byte[]? normal = renderer.BuildNormal(destination);
            string stem = @"textures\pengulod\recipes\" + OutputSnapshot.HashText(key + Convert.ToHexString(SHA256.HashData(diffuse))
                + (normal is null ? "" : Convert.ToHexString(SHA256.HashData(normal)))).ToLowerInvariant()[..32];
            void Write(string relative, byte[] bytes)
            {
                string file = GamePath.ToFileSystemPath(_output, relative);
                if (File.Exists(file)) return;
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                string tmp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllBytes(tmp, bytes);
                File.Move(tmp, file, overwrite: true);
            }
            Write(stem + ".dds", diffuse); if (normal is not null) Write(stem + "_n.dds", normal);
            return (stem + ".dds", normal is null ? null : stem + "_n.dds");
        }
        finally { Directory.Delete(scratch, true); }
    }
    /// <summary>
    /// True for a PBR albedo: a texture under <c>textures\pbr\</c> that is not itself a LOD texture. The same rule as
    /// <see cref="PenguLOD.Core.Lod.PbrLodTextures"/> uses for a texture that names the PBR albedo directly.
    /// </summary>
    internal static bool IsPbrAlbedo(string path)
    {
        string p = PenguLOD.Core.Lod.PbrLodTextures.Normalize(path);
        return p.StartsWith("textures\\pbr\\", StringComparison.Ordinal) && !p.EndsWith("lod.dds", StringComparison.Ordinal) && !p.Contains("\\lod\\", StringComparison.Ordinal);
    }

    /// <summary>
    /// A PBR albedo is made for a shader that lights in linear space; drawn as it is by the LOD shader it is far too bright beside
    /// LOD made from ordinary textures. The tile gets the conversion a whole texture gets with PBR object LOD on. The atlas is then
    /// scaled by the texture brightness like every stitched texture, so that is divided out here: the converted copies of whole
    /// textures do not take it either.
    /// </summary>
    private TextureImage ForLodShader(string path, TextureImage image)
    {
        if (_pbrBrightness is not { } brightness || !IsPbrAlbedo(path)) return image;
        // The renderer owns this freshly decoded tile until it has been blitted.
        var pixels = image.Pixels;
        var (rmaos, mask) = PbrLodTextures.FindCompanionMaps(_assets, path);
        var rule = _pbrCatalog?.Match(path);
        PbrLodConverter.BakeMaterialMaps(pixels, image.Width, image.Height,
            rmaos is null ? null : ReadAsset(rmaos), mask is null ? null : ReadAsset(mask), rule?.ColorScale);
        PbrLodConverter.ApplyCurve(pixels, brightness / _recipes.Brightness);
        return image;
    }

    private bool Record(string model, LodMeshPart part, string source, string destination, string status, string detail)
    { var row = new MappingReport(part.Name ?? "", source, destination, status, detail) { Model = model }; return _report.TryAdd(JsonSerializer.Serialize(row), row); }
    private static bool Same(string? a, string? b) => string.Equals(a?.Replace('/', '\\'), b?.Replace('/', '\\'), StringComparison.OrdinalIgnoreCase);
    public void SaveReport()
    { Directory.CreateDirectory(_output); File.WriteAllText(Path.Combine(_output, "PenguLOD.recipes.json"), JsonSerializer.Serialize(Report, PersistentPipeline.Json)); }
    public void ThrowIfFailed()
    {
        SaveReport(); var failures = Report.Where(r => r.Status == "Failed").ToArray();
        if (failures.Length > 0) throw new InvalidDataException("Recipe texture mapping failed: " + string.Join("; ", failures.Take(5).Select(r => r.Shape + ": " + r.Detail)));
    }
    public static LodMeshPart Copy(LodMeshPart p, LodMaterial material, Vector2[] uvs) => p with { Material = material, UVs = uvs };
}
