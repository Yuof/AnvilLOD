using Mutagen.Bethesda;
using Mutagen.Bethesda.Skyrim;

namespace PenguLOD.Plugins;

internal static class WorldspaceNames
{
    // The engine has one LOD filename per EditorID even when different WRLD records share it.
    internal static Dictionary<string, IWorldspaceGetter> Read(GameContext game, Action<string>? warn = null, bool excludeOcclusion = false)
    {
        var order = game.LoadOrder.PriorityOrder.Where(l => !excludeOcclusion || !SplitPluginWriter.IsOcclusion(l.ModKey.FileName.String)).ToList();
        var rank = order.Select((listing, index) => (listing.ModKey, index)).ToDictionary(p => p.ModKey, p => p.index);
        var names = new Dictionary<string, IWorldspaceGetter>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in order.Worldspace().WinningContextOverrides().Where(c => !c.Record.IsDeleted && !string.IsNullOrEmpty(c.Record.EditorID))
            .GroupBy(c => c.Record.EditorID!, StringComparer.OrdinalIgnoreCase))
        {
            var sorted = group.OrderBy(c => rank[c.ModKey]).ThenBy(c => c.Record.FormKey.ToString(), StringComparer.Ordinal).ToArray();
            names.Add(group.Key, PartialForms.Whole(game.LinkCache, sorted[0].Record));
            foreach (var other in sorted.Skip(1))
                warn?.Invoke($"Worldspaces share the LOD name {group.Key}. Using {sorted[0].Record.FormKey} from {sorted[0].ModKey}, skipping {other.Record.FormKey} from {other.ModKey}.");
        }
        return names;
    }
}
