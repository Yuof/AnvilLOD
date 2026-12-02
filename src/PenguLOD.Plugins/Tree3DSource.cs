using System.Collections.Concurrent;
using System.Numerics;
using PenguLOD.Core.World;
using PenguLOD.Meshes;
using PenguLOD.Meshes.Nif;
using PenguLOD.Meshes.Authoring;
using PenguLOD.Core.Pipeline;
using PenguLOD.Core.Lod;
using PenguLOD.Plugins.Authoring;

namespace PenguLOD.Plugins;

/// <summary>What 3D tree LOD did in a run (reported in the log and the summary).</summary>
public sealed record Tree3DStats(
    int TreesIn3D,
    int ModelTypes,
    int TypesByCrc,
    int TypesByName,
    int TypesSkipped,
    long TreesSkipped,
    int NameOnlyAvailable,          // types whose only model is under the plain name, with the option off
    IReadOnlyList<string> Warnings,
    long Triangles = 0,             // total across the selected near levels, including their card fallbacks
    double ApproxMegabytes = 0,
    IReadOnlyList<Tree3DLevelReport>? Levels = null, int NativeTypes = 0, int TotalTrees = 0);

public sealed record Tree3DLevelReport(string Model, int Level, string SourceModel, int Instances, int SourceTriangles,
    int OutputTriangles, long PlacedTriangles, double ApproxMegabytes, string Method, string? Fallback, string? Variant = null,
    int FoliageTrianglesRemoved = 0, float FoliageCoverageLoss = 0)
{
    public float FoliageCoveragePercent => FoliageCoverageLoss * 100;
}

/// <summary>
/// 3D tree LOD models (DynDOLOD's <c>…passthru_lod.nif</c>) placed in object LOD: real crown geometry plus trunk
/// billboards in one mesh, drawn at LOD4 (and LOD8 when asked), with billboard cards from there on.
/// <para>
/// A model is read with its shaders untouched (that is what "passthru" means), brightened with the tree LOD brightness,
/// and, for shapes named <c>spherenormals</c>, given normals that point away from the centre of the model. A model whose
/// textures can't be found (TexGen hasn't rendered its trunk billboards yet) is not used: the trees keep billboard LOD.
/// </para>
/// </summary>
public sealed class Tree3DSource : ISyntheticMeshSource
{
    public const string Prefix = "~pengulod-tree3d|";
    private const int Version = 9; // NIF tangent frame for generated tangents and trunk cards
    /// <summary>The atlas of trunk card images, and its normal maps in the same layout.</summary>
    public const string TrunkAtlasDiffuse = "textures\\pengulod\\trees\\trunks.dds", TrunkAtlasNormal = "textures\\pengulod\\trees\\trunks_n.dds";
    /// <summary>Largest side a trunk image keeps in the atlas. Trunk images are rendered at a few world units per pixel and are rarely larger.</summary>
    public const int TrunkAtlasTile = 512;

    private readonly AssetIndex _assets;
    private readonly float _brightness;
    private readonly Tree3DSettings _settings;
    private readonly TreeAlphaCoverage _alpha;
    private readonly HybridTreeAuthor? _hybrids;
    private readonly Dictionary<(string Model, int Level, bool Native, string? Variant), Selection> _selections = [];
    private readonly ConcurrentDictionary<string, string> _fingerprints = new(StringComparer.Ordinal);
    public sealed record Selection(string? MeshPath, string Source, int OriginalTriangles, int Triangles, int Vertices, string Method, string? Reason,
        int FoliageTrianglesRemoved = 0, float FoliageCoverageLoss = 0);
    private readonly ConcurrentDictionary<string, Lazy<LodMesh?>> _raw = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, LodMesh?> _built = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyDictionary<string, AtlasRect>? _trunkRects;
    private string _trunkHash = "-";

    /// <summary>What the trunk atlas holds, for the log (null until <see cref="PrepareTrunkAtlas"/> has built one).</summary>
    public TreeCardAtlasSummary? TrunkAtlas { get; private set; }

    /// <summary>
    /// Packs the trunk card images of every model selected so far into <see cref="TrunkAtlasDiffuse"/> and a normal-map atlas with
    /// the same layout, in the output folder, and moves those cards onto it. A hybrid tree model has two trunk cards, each with its
    /// own small texture, so a block drew two shapes per tree type for a handful of triangles; on one atlas the cards of all tree
    /// types share a material. Call it once every tree has been given its model (after <see cref="ToReferences"/>) and before
    /// blocks are built. A trunk card whose image is not in the atlas keeps its own texture.
    /// </summary>
    public void PrepareTrunkAtlas(string outputFolder)
    {
        if (_trunkRects is not null) return;
        var tiles = new List<BillboardAtlas.Tile>();
        foreach (string texture in _built.Values.OfType<LodMesh>().SelectMany(m => m.Parts).Select(TrunkCardTexture).OfType<string>()
                     .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
        {
            string normal = texture[..^4] + "_n.dds";
            tiles.Add(new(texture, texture, _assets.Exists(normal) ? normal : null));
        }
        if (tiles.Count < 2) return;                    // nothing to share a material with
        byte[]? Read(string texture)
        {
            if (!_assets.TryOpen(texture, out var stream)) return null;
            using (stream) { using var buffer = new MemoryStream(); stream.CopyTo(buffer); return buffer.ToArray(); }
        }
        if (BillboardAtlas.Build(tiles, Read, TrunkAtlasTile) is not { } atlas) return;
        BillboardAtlas.Write(atlas, outputFolder, TrunkAtlasDiffuse, TrunkAtlasNormal);
        _trunkRects = atlas.Rects; _trunkHash = atlas.Hash;
        TrunkAtlas = new(atlas.Rects.Count, atlas.Size, atlas.SizeCap, atlas.Reduced, atlas.Skipped);
        foreach (string path in _built.Keys.ToArray())
            if (_built.TryGetValue(path, out var mesh) && mesh is not null) _built[path] = OnTrunkAtlas(mesh);
    }

    /// <summary>
    /// The colour texture of a part that is a trunk card, as a normalized game path, or null for any other part. A trunk card is a
    /// flat alpha-tested picture of the trunk: its texture is a rendered trunk billboard (<c>…_trunk.dds</c>, <c>…_trunk_1.dds</c>,
    /// <c>…_trunk_2.dds</c>, or one made here for a native hybrid tree) and it shows that picture once, without repeating it.
    /// </summary>
    private static string? TrunkCardTexture(LodMeshPart part)
    {
        var m = part.Material;
        if (!m.HasAlpha || m.Textures.Count == 0 || string.IsNullOrWhiteSpace(m.Textures[0]) || part.UVs.Length == 0) return null;
        if (m.Passthru is { } shader && (shader.UvOffsetX != 0 || shader.UvOffsetY != 0 || shader.UvScaleX != 1 || shader.UvScaleY != 1)) return null;
        string texture = m.Textures[0].Replace('/', '\\').TrimStart('\\');
        if (!texture.StartsWith("textures\\", StringComparison.OrdinalIgnoreCase)) texture = "textures\\" + texture;
        texture = GamePath.Normalize(texture);
        bool trunk = texture.EndsWith("_trunk.dds", StringComparison.Ordinal) || texture.EndsWith("_trunk_1.dds", StringComparison.Ordinal)
            || texture.EndsWith("_trunk_2.dds", StringComparison.Ordinal) || texture.StartsWith("textures\\pengulod\\hybrid\\", StringComparison.Ordinal);
        if (!trunk) return null;
        const float edge = 0.002f;                      // rounding of half-precision texture coordinates
        foreach (var uv in part.UVs)
            if (!(uv.X >= -edge && uv.X <= 1 + edge && uv.Y >= -edge && uv.Y <= 1 + edge)) return null;
        return texture;
    }

    /// <summary>The mesh with every trunk card that the atlas holds moved onto it.</summary>
    private LodMesh OnTrunkAtlas(LodMesh mesh)
    {
        if (_trunkRects is not { } rects) return mesh;
        LodMeshPart[]? parts = null;
        for (int i = 0; i < mesh.Parts.Count; i++)
        {
            var part = mesh.Parts[i];
            if (TrunkCardTexture(part) is not { } texture || !rects.TryGetValue(texture, out var rect)) continue;
            var slots = part.Material.Textures.ToArray();
            slots[0] = TrunkAtlasDiffuse;
            if (slots.Length > 1) slots[1] = TrunkAtlasNormal;
            parts ??= [.. mesh.Parts];
            parts[i] = part with
            {
                Material = part.Material with { Textures = slots },
                UVs = part.UVs.Select(uv => new Vector2(rect.U0 + Math.Clamp(uv.X, 0, 1) * (rect.U1 - rect.U0), rect.V0 + Math.Clamp(uv.Y, 0, 1) * (rect.V1 - rect.V0))).ToArray(),
            };
        }
        return parts is null ? mesh : new LodMesh { Path = mesh.Path, Parts = parts, Warnings = mesh.Warnings, NoShapesInFile = mesh.NoShapesInFile };
    }

    public Tree3DSource(AssetIndex assets, float brightness = 1f, Tree3DSettings? settings = null)
    {
        _assets = assets;
        _alpha = new(assets);
        _brightness = brightness;
        _settings = settings ?? new Tree3DSettings(true); _settings.Validate();
        _hybrids = _settings.HybridTrunks ? new(assets, _settings) : null;
    }

    public static string MeshPath(string modelPath) => Prefix + modelPath;
    private static string LevelPath(string model, int level, bool native, TreeMaterialVariant? variant) =>
        Prefix + level + "|" + (native ? "native|" : "lod|") + (variant is null ? "" : variant.Id + "|") + model;
    internal static bool IsGeneratedLod4(string path) => path.StartsWith(Prefix + "4|native|", StringComparison.Ordinal);
    private static string SourcePath(string path) => path[(path.LastIndexOf('|') + 1)..];

    public bool Owns(string path) => path.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>
    /// Tree models are real models, so their textures go through the same mapping as any LOD mesh's. The one that matters here: a trunk shape has no
    /// alpha property, yet the engine's LOD shader alpha-tests it, and the bark textures of tree mods keep gloss in their alpha channel, so the trunks
    /// came out as strips with holes between them.
    /// </summary>
    public bool MapTextures(string path) => true;
    public int PublishHybridTextures(string output) => _hybrids?.Publish(output) ?? 0;

    public string? Fingerprint(string path)
        => Owns(path) ? FormattableString.Invariant($"t{Version}|b{_brightness:F3}|{_settings.Fingerprint}|{_assets.Fingerprint(SourcePath(path))}")
            + _fingerprints.GetValueOrDefault(path, "") + "|trunks:" + _trunkHash : null;

    public LodMesh? Build(string path) => _built.GetOrAdd(path, p => Process(p, Raw(SourcePath(p))));

    private LodMesh? Raw(string modelPath) => _raw.GetOrAdd(modelPath, p => new Lazy<LodMesh?>(() => Load(p))).Value;

    private LodMesh? Load(string modelPath)
    {
        if (!_assets.TryOpen(modelPath, out var s)) return null;
        byte[] bytes;
        using (s)
        {
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            bytes = ms.ToArray();
        }
        return NifGeometryReader.Read(modelPath, bytes, passthru: true);
    }

    /// <summary>
    /// Null when the model is fine to use, otherwise why not: unreadable, no shapes, or a shape whose diffuse texture
    /// doesn't exist (usually a trunk billboard TexGen hasn't made).
    /// </summary>
    public string? Validate(string modelPath, TreeMaterialVariant? variant = null, bool native = false)
    {
        if (variant is not null && !native) return "authored tree LOD has no verified mapping for this record's alternate textures";
        LodMesh? mesh;
        try { mesh = Raw(modelPath); }
        catch (Exception ex) when (ex is not OperationCanceledException) { return "could not be read: " + ex.Message; }
        if (mesh is null) return "could not be found";
        if (mesh.Parts.Count == 0)
            return mesh.Warnings.Count > 0 ? "no usable shapes (" + string.Join("; ", mesh.Warnings.Distinct().Take(2)) + ")" : "no usable shapes";
        if (mesh.HasIncompleteGeometry)
            return "unsupported geometry: " + string.Join("; ", mesh.Warnings.Take(3));
        if (!TreeMaterials.TryApply(mesh, variant, out mesh, out var reason)) return reason;
        foreach (var texture in variant?.Overrides.SelectMany(o => o.Slots).Where(s => !string.IsNullOrEmpty(s)) ?? [])
            if (!_assets.Exists(texture!)) return "missing alternate texture " + texture;
        foreach (var part in mesh.Parts)
        {
            if (part.Positions.Any(p => !float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z))
                || part.UVs.Any(p => !float.IsFinite(p.X) || !float.IsFinite(p.Y))) return "non-finite geometry or UV coordinates";
            var tex = part.Material.Textures.Count > 0 ? part.Material.Textures[0] : "";
            if (string.IsNullOrWhiteSpace(tex)) return "a shape has no diffuse texture";
            var path = tex.Replace('/', '\\').TrimStart('\\');
            if (!path.StartsWith("textures\\", StringComparison.OrdinalIgnoreCase)) path = "textures\\" + path;
            if (!_assets.Exists(path)) return "missing texture " + path;
        }
        return null;
    }

    /// <summary>Vertex and triangle counts of a usable model (0, 0 when it can't be read).</summary>
    public (int Vertices, int Triangles) Size(string modelPath)
    {
        LodMesh? mesh;
        try { mesh = Raw(modelPath); } catch (Exception e) when (e is not OperationCanceledException) { return (0, 0); }
        return mesh is null ? (0, 0) : (mesh.Parts.Sum(p => p.VertexCount), mesh.Parts.Sum(p => p.TriangleCount));
    }

    public Selection Select(string model, int level, bool native = false, TreeMaterialVariant? variant = null)
    {
        RunLimits.Check();
        var key = (Model: model.ToLowerInvariant(), Level: level, Native: native, Variant: variant?.Id);
        if (_selections.TryGetValue(key, out var saved)) return saved;
        string selected = model;
        bool distinct = false;
        if (variant is not null && !native)
        {
            if (!_settings.GenerateMissing)
                return Save(new(null, selected, 0, 4, 8, "Billboard", "Authored LOD has no verified mapping for this record's texture variant."));
            selected = variant.FullModel; native = true;
        }
        if (level == 8 && variant is null)
        {
            string? far = null;
            foreach (var marker in new[] { "_lod_0.nif", "_lod0.nif" })
                if (model.EndsWith(marker, StringComparison.OrdinalIgnoreCase)) far = model[..^marker.Length] + marker.Replace("0", "1");
            if (native) far = model[..^4] + "_lod_1.nif";
            if (far is not null && _assets.Exists(far) && Validate(far) is null) { selected = far; distinct = true; native = false; }
        }
        var invalid = Validate(selected, variant, native);
        if (invalid is not null) return Save(new(null, selected, 0, 4, 8, "Billboard", invalid));
        var raw = Raw(selected);
        if (raw is null) return Save(new(null, selected, 0, 0, 0, "Billboard", "Source model cannot be read."));
        if (!TreeMaterials.TryApply(raw, variant, out raw, out var variantError))
            return Save(new(null, selected, 0, 4, 8, "Billboard", variantError));
        string? hybridReason = null;
        var hybrid = native && _hybrids is not null ? _hybrids.Build(raw, out hybridReason) : null;
        if (native) raw = NativeMaterial(raw);
        int budget = level == 4 ? _settings.NearTriangleBudget : _settings.FarTriangleBudget;
        float error = level == 4 ? _settings.NearMaxError : _settings.FarMaxError;
        var near = level == 8 ? Select(model, 4, key.Native, variant) : null;
        int target = budget;
        if (_settings.ReduceFoliage)
        {
            // A hard cap alone never optimizes the many installed trees already below it.
            // This is a soft target: coverage constraints may keep more, without forcing a billboard.
            int available = hybrid is null ? raw.Parts.Sum(p => p.TriangleCount) : hybrid.Crown.Parts.Sum(p => p.TriangleCount) + 4;
            int softTarget = Math.Max(hybrid is null ? 1 : 5, (int)MathF.Ceiling(available * _settings.FoliageTargetRatio));
            target = budget > 0 ? Math.Min(budget, softTarget) : softTarget;
        }
        if (near is { MeshPath: not null } && !distinct && _settings.ReduceFoliage)
        {
            int lowerCost = Math.Max(1, (int)(near.Triangles * .65f));
            target = target > 0 ? Math.Min(target, lowerCost) : lowerCost;
        }
        float? foliageLoss = _settings.ReduceFoliage ? level == 4 ? _settings.NearFoliageLoss : _settings.FarFoliageLoss : null;
        if (hybrid is not null && target is > 0 and <= 4)
            return Save(new(null, selected, raw.Parts.Sum(p => p.TriangleCount), 4, 8, "Billboard", "Hybrid trunk cards leave no budget for the crown."));
        var reduced = TreeMeshReducer.Reduce(hybrid is null ? raw : NativeMaterial(hybrid.Crown),
            hybrid is not null && target > 0 ? target - 4 : target, error, foliageLoss, _alpha.Sampler);
        if (hybrid is not null)
            reduced = reduced with { Mesh = new LodMesh { Path = raw.Path, Parts = [.. reduced.Mesh.Parts, .. hybrid.Cards] },
                OriginalTriangles = raw.Parts.Sum(p => p.TriangleCount), Triangles = reduced.Triangles + 4 };
        if (budget > 0 && reduced.Triangles > budget) return Save(new(null, selected, reduced.OriginalTriangles, 4, 8, "Billboard",
            $"{reduced.Triangles:N0} triangles exceed LOD{level} budget {budget:N0} within the coverage limit. {reduced.FoliageNote}"));
        // A farther level must earn its cost: if the same mesh cannot be reduced, use crossed cards.
        if (level == 8 && !distinct && reduced.Triangles >= raw.Parts.Sum(p => p.TriangleCount))
            return Save(new(null, selected, reduced.OriginalTriangles, 4, 8, "Billboard", "No simpler far model; retained intact foliage as a billboard fallback."));
        if (level == 8)
        {
            if (near!.MeshPath is null || reduced.Triangles > near.Triangles)
                return Save(new(null, selected, reduced.OriginalTriangles, 4, 8, "Billboard", "Near level uses billboards or the far model is heavier than the near model."));
        }
        string path = LevelPath(selected, level, native, variant);
        var processed = Process(path, reduced.Mesh)!; _built[path] = processed;
        if (hybrid is not null) _hybrids!.Use(hybrid);
        _fingerprints[path] = "|variant:" + variant?.Id + "|textures:" + string.Join('|', raw.Parts
            .SelectMany(p => p.Material.Textures).Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).Select(_assets.Fingerprint))
            + (hybrid is null ? "" : "|hybrid:" + hybrid.Resources.Stem);
        return Save(new(path, selected, reduced.OriginalTriangles, reduced.Triangles, processed.Parts.Sum(p => p.VertexCount),
            hybrid is not null ? "Native hybrid" : distinct ? "Authored far model" : native ? "Native source reduction" : reduced.Triangles < reduced.OriginalTriangles ? "Native reduction" : "Installed model", hybridReason,
            reduced.FoliageTrianglesRemoved, reduced.FoliageCoverageLoss));
        Selection Save(Selection value) { _selections[key] = value; return value; }
    }

    private static LodMesh NativeMaterial(LodMesh mesh) => new()
    {
        Path = mesh.Path, Warnings = mesh.Warnings, Parts = mesh.Parts.Select(p => p with
        {
            UVs = p.Material.Passthru is { } uv ? p.UVs.Select(v => v * new Vector2(uv.UvScaleX, uv.UvScaleY) + new Vector2(uv.UvOffsetX, uv.UvOffsetY)).ToArray() : p.UVs,
            Material = p.Material with { Textures = ShaderGuard.BakedSlots(p.Material.Textures.Take(2).ToArray()),
                ShaderFlags1 = 0x80000300u | (p.Material.ShaderFlags1 & 0x1008u),
                ShaderFlags2 = 5u | (p.Material.ShaderFlags2 & 0x10u),
                EmissiveColor = Vector3.Zero, EmissiveMultiple = 1, Passthru = null }
        }).ToArray()
    };

    public IReadOnlyList<Tree3DLevelReport> Report(IEnumerable<TreeReference> trees, Tree3DSettings settings)
    {
        var reports = new List<Tree3DLevelReport>();
        foreach (var group in trees.GroupBy(t => (t.Model3D!, t.Model3DGenerated, t.MaterialVariant?.Id)))
            foreach (int level in settings.Lod8 ? new[] { 4, 8 } : new[] { 4 })
            {
                var s = Select(group.Key.Item1, level, group.Key.Model3DGenerated, group.First().MaterialVariant); int count = group.Count();
                reports.Add(new(group.Key.Item1, level, s.Source, count, s.OriginalTriangles, s.Triangles, (long)s.Triangles * count,
                    ((long)s.Vertices * 32 + (long)s.Triangles * 6) * count / 1048576.0, s.Method, s.Reason, group.Key.Id,
                    s.FoliageTrianglesRemoved, s.FoliageCoverageLoss));
            }
        return reports.OrderBy(r => r.Level).ThenByDescending(r => r.PlacedTriangles).ToArray();
    }

    /// <summary>Object LOD references for the trees: 3D model at LOD4 (and LOD8 if asked), billboard cards further out.</summary>
    public IEnumerable<LodReference> ToReferences(IEnumerable<TreeReference> trees, Tree3DSettings settings)
    {
        foreach (var t in trees)
        {
            var near = Select(t.Model3D!, 4, t.Model3DGenerated, t.MaterialVariant);
            var model = near.MeshPath ?? TreeCardSource.CardPath(t.Billboard.TexturePath, far: false);
            var card = TreeCardSource.CardPath(t.Billboard.TexturePath, far: true);
            var near8 = settings.Lod8 ? Select(t.Model3D!, 8, t.Model3DGenerated, t.MaterialVariant).MeshPath ?? card : card;
            // Trees copied in from a child worldspace (walled cities) only matter close up, as before.
            var meshes = t.ObjectLod ? new LodMeshSet(model, near8, null, null) : new LodMeshSet(model, near8, card, settings.MapTrees ? card : null);
            yield return new LodReference(
                FormKey: t.FormKey,
                BaseFormKey: t.BaseFormKey ?? "tree",
                BaseEditorId: "3D tree LOD",
                Worldspace: t.Worldspace,
                WinningPlugin: "tree LOD",
                Position: t.Position,
                RotationRadians: new Vector3(0, 0, t.RotationZ),
                Scale: t.Scale,
                Meshes: meshes,
                Flags: LodReferenceFlags.None);
        }
    }

    private LodMesh? Process(string path, LodMesh? raw)
    {
        if (raw is null || raw.Parts.Count == 0) return null;

        // The model's own centre, for spherenormals shapes.
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var part in raw.Parts)
            foreach (var p in part.Positions) { min = Vector3.Min(min, p); max = Vector3.Max(max, p); }
        var center = (min + max) * 0.5f;

        bool dim = MathF.Abs(_brightness - 1f) > 0.001f;
        var parts = new List<LodMeshPart>(raw.Parts.Count);
        foreach (var part in raw.Parts)
        {
            var normals = part.Normals;
            if (part.Name?.Contains("spherenormals", StringComparison.OrdinalIgnoreCase) == true)
            {
                normals = new Vector3[part.VertexCount];
                for (int i = 0; i < normals.Length; i++)
                    normals[i] = Transforms.SafeNormalize(part.Positions[i] - center, part.Normals[i]);
            }

            // A tree model's vertex alpha is not opacity: the tree shader reads it as the wind weight of the vertex (0 at the trunk, 1 at the
            // tips; the pine crown of Happy Little Trees' passthru model has half its vertices under 0.5). The LOD shader multiplies it into the
            // alpha test instead, which cuts the inner foliage away and leaves a thin, bald crown. Every vertex goes in fully opaque.
            var colors = part.Colors;
            if (colors is not null && colors.Any(c => (c >> 24) != 0xFFu))
            {
                colors = new uint[part.VertexCount];
                for (int i = 0; i < colors.Length; i++) colors[i] = part.Colors![i] | 0xFF00_0000u;
            }
            if (dim)
            {
                var src = colors;
                colors = new uint[part.VertexCount];
                for (int i = 0; i < colors.Length; i++) colors[i] = BtoBuilder.Scale(src?[i] ?? 0xFFFF_FFFFu, _brightness);
            }

            parts.Add(part with { Normals = normals, Colors = colors });
        }
        return OnTrunkAtlas(new LodMesh { Path = path, Parts = parts, Warnings = raw.Warnings });
    }
}
