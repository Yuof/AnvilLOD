using System.Diagnostics;
using System.Security.Cryptography;
using PenguLOD.Core.World;
using Mutagen.Bethesda;
using Mutagen.Bethesda.Skyrim;

namespace PenguLOD.Plugins;

/// <summary>Reads terrain heights (winning LAND/VHGT per exterior cell) for the given worldspaces.</summary>
public static class TerrainReader
{
    public sealed record Result(TerrainHeights Heights, IReadOnlyDictionary<string, string> Fingerprints, TimeSpan Elapsed);

    public static Result Read(GameContext game, IReadOnlyCollection<string> worldspaces, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var wanted = new HashSet<string>(worldspaces, StringComparer.OrdinalIgnoreCase);
        var heights = new TerrainHeights();
        var perWs = new Dictionary<string, List<(int X, int Y, float[] H)>>(StringComparer.OrdinalIgnoreCase);

        var worlds = WorldspaceNames.Read(game, excludeOcclusion: true).Values
            .Where(w => wanted.Contains(w.EditorID!)).ToDictionary(w => w.FormKey);
        foreach (var ctx in game.LoadOrder.PriorityOrder.Landscape().WinningContextOverrides(game.LinkCache))
        {
            ct.ThrowIfCancellationRequested();
            if (!ctx.TryGetParentSimpleContext<ICellGetter>(out var cellCtx)) continue;
            var grid = cellCtx.Record.Grid;
            if (grid is null) continue;
            if (!ctx.TryGetParentSimpleContext<IWorldspaceGetter>(out var wsCtx)) continue;
            if (!worlds.TryGetValue(wsCtx.Record.FormKey, out var world)) continue;
            var ws = world.EditorID!;

            var vh = ctx.Record.VertexHeightMap;
            if (vh is null) continue;
            var map = vh.HeightMap;
            var h = TerrainHeights.Decode(vh.Offset, (x, y) => map[x, y]);
            heights.Set(ws, grid.Point.X, grid.Point.Y, h);

            if (!perWs.TryGetValue(ws, out var list)) perWs[ws] = list = [];
            list.Add((grid.Point.X, grid.Point.Y, h));
        }

        // Water surface per exterior cell (for dropping object faces that sit under water): the cell's own height, else the worldspace default.
        foreach (var cctx in game.LoadOrder.PriorityOrder.Where(l => !SplitPluginWriter.IsOcclusion(l.ModKey.FileName.String)).Cell().WinningContextOverrides(game.LinkCache))
        {
            ct.ThrowIfCancellationRequested();
            var cell = PartialForms.Whole(game.LinkCache, cctx.Record);
            if (cell.Grid is not { } cgrid || !cell.Flags.HasFlag(Cell.Flag.HasWater)) continue;
            if (!cctx.TryGetParentSimpleContext<IWorldspaceGetter>(out var cws) || !worlds.TryGetValue(cws.Record.FormKey, out var world)) continue;
            // A sentinel ("no water", FLT_MAX) or nonsense cell value falls back to the worldspace default, as TerrainSource does.
            static bool Valid(float? v) => v is { } x && float.IsFinite(x) && MathF.Abs(x) < 1_000_000f;
            var level = Valid(cell.WaterHeight) ? cell.WaterHeight : world.LandDefaults?.DefaultWaterHeight;
            if (!Valid(level)) continue;
            float wl = level!.Value;
            heights.SetWater(world.EditorID!, cgrid.Point.X, cgrid.Point.Y, wl);
        }

        // Fingerprint per worldspace, so editing terrain rebuilds that worldspace's blocks.
        var fingerprints = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (ws, cells) in perWs)
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buf = new byte[TerrainHeights.Grid * TerrainHeights.Grid * 4 + 8];
            foreach (var c in cells.OrderBy(c => c.X).ThenBy(c => c.Y))
            {
                BitConverter.TryWriteBytes(buf.AsSpan(0, 4), c.X);
                BitConverter.TryWriteBytes(buf.AsSpan(4, 4), c.Y);
                Buffer.BlockCopy(c.H, 0, buf, 8, c.H.Length * 4);
                hash.AppendData(buf);
            }
            fingerprints[ws] = Convert.ToHexString(hash.GetHashAndReset(), 0, 8);
        }

        return new Result(heights, fingerprints, sw.Elapsed);
    }
}
