using PenguLOD.Core.Lod;
using PenguLOD.Core.World;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Skyrim;

namespace PenguLOD.Plugins;

/// <summary>Winning named seasonal INIs. Replacement lookups are single-step, like the game plugin.</summary>
internal static class SeasonalAssets
{
    /// <summary>Season INI paths in the order Seasons of Skyrim applies them (see <see cref="SeasonSwaps.LoadOrder"/>).</summary>
    internal static IReadOnlyList<string> SeasonFiles(AssetIndex assets) =>
        SeasonSwaps.LoadOrder(assets.EnumeratePaths(@"seasons\").Where(p => SeasonSwaps.SeasonOf(GamePath.GetFileName(p)) is not null),
            assets.FileNameOf);

    /// <param name="strict">Throw on a line naming a form that is not in the load order. Off, the line is skipped and reported,
    /// as Seasons of Skyrim skips it in game.</param>
    /// <param name="only">The seasons to read (<see cref="SeasonSwaps.Selection"/>); null reads all. INIs of other seasons
    /// are not opened, so their unresolved lines are neither reported nor stop a strict run.</param>
    /// <returns>Swaps per season. A season appears only when it changes at least one form, so stages do not rebuild an
    /// identical seasonal set; the game falls back to the normal LOD for it.</returns>
    public static IReadOnlyDictionary<string, Dictionary<FormKey, FormKey>> Read(GameContext game, AssetIndex assets, string section,
        bool strict = false, Action<string>? warn = null, IReadOnlySet<string>? only = null)
    {
        return Read(game, assets, new HashSet<string>([section], StringComparer.OrdinalIgnoreCase), strict, warn, only);
    }

    internal static IReadOnlyDictionary<string, Dictionary<FormKey, FormKey>> Read(GameContext game, AssetIndex assets, IReadOnlySet<string> sections,
        bool strict, Action<string>? warn, IReadOnlySet<string>? only)
    {
        var result = new Dictionary<string, Dictionary<FormKey, FormKey>>();
        foreach (var path in SeasonFiles(assets))
        {
            if (SeasonSwaps.SeasonOf(GamePath.GetFileName(path)) is not { } season || only?.Contains(season) == false
                || !assets.TryOpen(path, out var stream)) continue;
            using var reader = new StreamReader(stream);
            foreach (var swap in SeasonSwaps.Parse(reader.ReadToEnd()).Where(s => sections.Contains(s.Section)))
            {
                var section = swap.Section;
                var from = SeasonalCoverage.Resolve(game,section,swap.Base); var to = SeasonalCoverage.Resolve(game,section,swap.Swap);
                if (from is null || to is null)
                {
                    string message = $"{assets.FileNameOf(path)}: unresolved [{section}] swap {Label(swap.Base)} → {Label(swap.Swap)}; skipped, as in game.";
                    if (strict) throw new InvalidDataException(message.Replace("; skipped, as in game.", ". Strict seasonal swaps are on."));
                    warn?.Invoke(message);
                    continue;
                }
                if (!result.TryGetValue(season, out var swaps)) result[season] = swaps = [];
                // Identity entries deliberately cancel an earlier file's replacement.
                swaps[from.Value] = to.Value;
            }
        }
        foreach (var season in result.Where(p => p.Value.All(s => s.Key == s.Value)).Select(p => p.Key).ToArray()) result.Remove(season);
        return result;
    }

    /// <summary>
    /// What to do about a seasonal tree without a billboard: null when seasons are strict (generation stops), otherwise
    /// a callback that reports each such tree once.
    /// </summary>
    internal static Action<FormKey>? MissingBillboardWarning(bool strict, string season, Action<string>? warn)
    {
        if (strict) return null;
        var reported = new HashSet<FormKey>();
        return target =>
        {
            lock (reported) if (!reported.Add(target)) return;
            warn?.Invoke($"{season}: seasonal tree {target} has no billboard, so its trees keep their base LOD in this season. "
                + "Generate tree textures with the same profile to add it.");
        };
    }

    internal static string Label(SeasonFormRef form) => form.EditorId ?? $"0x{form.LocalId:X}~{form.Plugin}";

    /// <param name="missingBillboard">Called with a swap target that has no billboard; the tree then keeps its base LOD for
    /// the season, as an unresolved swap does. Null (strict seasons): a missing billboard stops generation.</param>
    public static TreeReference SwapTree(GameContext game, AssetIndex assets, TreeReference tree, IReadOnlyDictionary<FormKey,FormKey> swaps, Tree3DSettings settings,
        Action<FormKey>? missingBillboard = null, LodMeshIndex? lodIndex = null, IReadOnlyDictionary<string, ParallaxGenDiff.Entry>? pgDiff = null)
    {
        if (tree.BaseFormKey is null || !swaps.TryGetValue(FormKey.Factory(tree.BaseFormKey),out var target)
            || target.ToString().Equals(tree.BaseFormKey,StringComparison.OrdinalIgnoreCase)) return tree;
        if (!game.LinkCache.TryResolve<ITreeGetter>(target,out var record) || record.Model?.File is not { IsNull:false } model)
            throw new InvalidDataException("Seasonal tree has no usable model: " + target);
        string path = GamePath.Normalize(model.DataRelativePath.Path);
        if (!path.StartsWith(@"meshes\")) path = @"meshes\" + path;
        string stem = Tree3DModels.Stem(path) + $"_{target.ID:x8}";
        TreeBillboard? billboard = null;
        foreach (var plugin in game.LinkCache.ResolveAllContexts<ITree,ITreeGetter>(target).Select(c=>c.ModKey).Prepend(target.ModKey).Distinct())
        {
            string root = $@"textures\terrain\lodgen\{plugin.FileName.String}\{stem}";
            foreach (var (suffix,first) in new[]{(".dds",false),("_1.dds",true)})
            {
                if (!assets.Exists(root + suffix) || !assets.TryOpen(root + ".txt",out var stream)) continue;
                using var reader = new StreamReader(stream);
                billboard = TreeBillboard.Parse(root + suffix,reader.ReadToEnd(),first);
                if (billboard is not null) break;
            }
            if (billboard is not null) break;
        }
        if (billboard is null)
        {
            if (missingBillboard is null) throw new InvalidDataException($"Seasonal tree {target} has no billboard. Generate tree textures with the same profile first.");
            missingBillboard(target); return tree;
        }
        string? lod = null; bool native = false;
        if (settings.Enabled)
        {
            string? indexed = lodIndex?.Find(path)?.FirstOrDefault(p => !string.IsNullOrEmpty(p));
            string named = indexed ?? (path[..^4] + "_lod_0.nif");
            if (settings.PreferNamedLod && assets.Exists(named)) lod = named;
            if (lod is null && assets.TryOpen(path,out var stream))
            {
                using(stream)
                {
                    using var bytes = new MemoryStream();
                    stream.CopyTo(bytes);
                    var crcs = ParallaxGenDiff.LodCrcs(pgDiff, path, Tree3DModels.Crc32(bytes.ToArray()));
                    lod = Tree3DModels.Resolve(path, crcs, settings.PlainNameFallback, assets.Exists)?.Path;
                }
            }
            if (lod is null && settings.PlainNameFallback && assets.Exists(named)) lod = named;
            if (lod is null && settings.GenerateMissing
                && assets.Exists(path)) {lod = path; native = true;}
            if (record.Model.AlternateTextures is { Count: > 0 } && settings.GenerateMissing && assets.Exists(path))
            { lod = path; native = true; }
        }
        return tree with {BaseFormKey=target.ToString(),Billboard=billboard,Model3D=lod,Model3DGenerated=native,Model3DByName=false,
            MaterialVariant=TreeMaterials.Read(game,record.Model)};
    }
}
