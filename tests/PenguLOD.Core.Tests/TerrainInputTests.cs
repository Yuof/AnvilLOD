using Mutagen.Bethesda;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Plugins.Records;
using Mutagen.Bethesda.Skyrim;
using PenguLOD.Core.World;
using PenguLOD.Meshes;
using PenguLOD.Meshes.Nif;
using PenguLOD.Plugins;
using PenguLOD.Testing;
using PenguLOD.Textures;

namespace PenguLOD.Core.Tests;

/// <summary>Land without records or existing LOD, and landscape textures that are not installed: found before the first tile,
/// then either filled in (the default) or reported together.</summary>
public sealed class TerrainInputTests
{
    private const string Dirt = @"textures\landscape\dirt02.dds";
    private static void BlueDefault(TerrainFixture f) => TextureFixture.Put(f.Textures.Data, Dirt, TextureFixture.Solid(0, 0, 240));
    private static TextureImage Tile(TerrainFixture f) =>
        TextureImages.Decode(File.ReadAllBytes(GamePath.ToFileSystemPath(f.Output, @"textures\terrain\FixtureWorld\FixtureWorld.4.-4.-4.dds")));
    private static IEnumerable<Cell> Cells(SkyrimMod mod) => mod.Worldspaces.Single().SubCells.SelectMany(b => b.Items).SelectMany(b => b.Items);
    private sealed class Lines : IProgress<string> { public List<string> Seen { get; } = []; public void Report(string value) => Seen.Add(value); }

    [Theory]
    [InlineData(true, false, -2048f)]
    [InlineData(false, false, -4684f)]
    [InlineData(true, true, -4684f)]
    public void ExteriorCellWithoutLandscapeUsesTheWorldPlaneUpToItsSharedBorders(bool fill, bool inherited, float expected)
    {
        using var f = new TerrainFixture(missingCell: true, editMod: mod =>
        {
            Cells(mod).Single(c => c.Grid!.Point.X == -2 && c.Grid.Point.Y == -1).Landscape = null;
            var world = mod.Worldspaces.Single();
            world.TopCell = new Cell(mod.GetNextFormKey(), SkyrimRelease.SkyrimSE)
            {
                MajorRecordFlagsRaw = 0x400,
                Grid = new CellGrid { Point = new(-1, -1) }
            };
            if (inherited)
            {
                var parent = mod.Worldspaces.AddNew();
                world.Parent = new WorldspaceParent { Flags = WorldspaceParent.Flag.UseLandData };
                world.Parent.Worldspace.SetTo(parent);
            }
        });
        var tile = TerrainTileBuilder.Build(new("FixtureWorld", LodLevel.Lod4, -4, -4), (_, _) => -4684, (_, _) => null);
        TextureFixture.Put(f.Textures.Data, @"meshes\terrain\FixtureWorld\FixtureWorld.4.-4.-4.btr", tile.Bytes);
        using var game = GameContext.Open(f.Game);
        var world = game.LoadOrder.PriorityOrder.Worldspace().WinningOverrides().Single(w => w.EditorID == "FixtureWorld");
        var source = new TerrainSource(game, game.BuildAssets(_ => true), world, new("FixtureWorld", new(-4,-4,4,4,4)),
            true, default, fillUncoveredLand: fill).Fork();
        Assert.Equal(expected, source.Height(-6144, -2048)); // Exterior CELL with no LAND
        Assert.Equal(expected, source.Height(-4096, -2048)); // Edge shared with baked-only land
        Assert.Equal(expected, source.Height(-4096, 0));     // North-east corner of the empty CELL
        Assert.Equal(-4684f, source.Height(-2048, -2048));   // Unrecorded cell with existing BTR
        Assert.Equal(0f, source.Height(-8192, -2048));       // Shared vertex supplied by authored LAND
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RecordedDefaultPlanesUseTheirOwnPaintAndUnrecordedCellsKeepBakedColor(bool fill)
    {
        using var f = new TerrainFixture(missingCell: true, editMod: mod =>
        {
            var row = Cells(mod).Where(c => c.Grid!.Point.Y == -1);
            row.Single(c => c.Grid!.Point.X == -3).Landscape = null;
            var paint = row.Single(c => c.Grid!.Point.X == -2).Landscape!;
            paint.VertexHeightMap = null; paint.Flags = Landscape.Flag.Layers;
            var bottomLeft = paint.Layers.Single(l => (int)l.Header!.Quadrant == 0);
            paint.Layers.Clear(); paint.Layers.Add(bottomLeft);
        });
        BlueDefault(f);
        TextureFixture.Put(f.Textures.Data, @"meshes\terrain\FixtureWorld\FixtureWorld.4.-4.-4.btr",
            TerrainTileBuilder.Build(new("FixtureWorld", LodLevel.Lod4, -4, -4), (_, _) => -4000, (_, _) => null).Bytes);
        TextureFixture.Put(f.Textures.Data, @"textures\terrain\FixtureWorld\FixtureWorld.4.-4.-4.dds", TextureFixture.Solid(0, 220, 0));
        TerrainGeneration.Run(f.Request with { FillUncoveredLand = fill });
        var tile = Tile(f);
        int DominantChannel(int x, int y)
        {
            int offset = (y * tile.Width + x) * 4;
            return Enumerable.Range(0, 3).MaxBy(c => tile.Pixels[offset + c]);
        }
        Assert.Equal(fill ? 2 : 1, DominantChannel(24, 8));  // no LAND
        Assert.Equal(fill ? 0 : 1, DominantChannel(36, 12)); // painted quadrant
        Assert.Equal(fill ? 2 : 1, DominantChannel(44, 4));  // unpainted quadrant
        Assert.Equal(1, DominantChannel(56, 8));              // baked-only cell
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SparsePaintNeedsDefaultTextureEvenWhenAllQuadrantsHaveALayer(bool opaque)
    {
        using var f = new TerrainFixture(editMod: mod =>
        {
            var paint = Cells(mod).Single(c => c.Grid!.Point.X == -2 && c.Grid.Point.Y == -1).Landscape!;
            paint.Flags = Landscape.Flag.Layers; paint.VertexHeightMap = null;
            var texture = paint.Layers[0].Header!.Texture.FormKey;
            paint.Layers.Clear();
            for (int q = 0; q < 4; q++)
            {
                var layer = new AlphaLayer { Header = new LayerHeader { Quadrant = (Quadrant)q }, AlphaLayerData = [] };
                layer.Header.Texture.SetTo(texture);
                for (ushort index = 0; index < (opaque ? 289 : 12); index++)
                    layer.AlphaLayerData.Add(new AlphaLayerData { Position = index, Opacity = 1 });
                paint.Layers.Add(layer);
            }
        });
        using var game = GameContext.Open(f.Game);
        var issues = TerrainInputs.Check(game, game.BuildAssets(_ => true), f.Request);
        Assert.Equal(!opaque, issues.Any(i => i.Code == TerrainInputs.MissingDefaultTexture));
        if (opaque) Assert.Single(TerrainGeneration.Run(f.Request).Tiles);
    }

    [Fact]
    public void PreflightChecksTextureOnlyLandWhenItsPaintWillBeUsed()
    {
        using var f = new TerrainFixture(editMod: mod =>
        {
            var paint = Cells(mod).Single(c => c.Grid!.Point.X == -2 && c.Grid.Point.Y == -1).Landscape!;
            paint.Flags = Landscape.Flag.Layers; paint.VertexHeightMap = null;
            foreach (var layer in paint.Layers) layer.Header!.Texture.SetTo(new FormKey(mod.ModKey, 0xABCDE));
        });
        using var game = GameContext.Open(f.Game);
        var assets = game.BuildAssets(_ => true);
        var request = f.Request with { SubstituteMissingTextures = false };
        Assert.Contains(TerrainInputs.Check(game, assets, request), i => i.Code == TerrainInputs.UnresolvedTexture && i.Blocking);
        Assert.DoesNotContain(TerrainInputs.Check(game, assets, request with { FillUncoveredLand = false }),
            i => i.Code == TerrainInputs.UnresolvedTexture);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BakedHeightsSurviveInBakedOnlyWorldsAndCellsDeclaringStrippedGeometry(bool bakedOnlyWorld)
    {
        using var f = new TerrainFixture(editMod: mod =>
        {
            foreach (var cell in Cells(mod))
            {
                if (bakedOnlyWorld) cell.Landscape = null;
                else if (cell.Grid!.Point.X == -2 && cell.Grid.Point.Y == -1)
                {
                    cell.Landscape!.Flags = Landscape.Flag.VertexNormalsHeightMap | Landscape.Flag.Layers;
                    cell.Landscape.VertexHeightMap = null;
                }
            }
        });
        var tile = TerrainTileBuilder.Build(new("FixtureWorld", LodLevel.Lod4, -4, -4), (_, _) => 300, (_, _) => null);
        TextureFixture.Put(f.Textures.Data, @"meshes\terrain\FixtureWorld\FixtureWorld.4.-4.-4.btr", tile.Bytes);
        using var game = GameContext.Open(f.Game);
        var world = game.LoadOrder.PriorityOrder.Worldspace().WinningOverrides().Single();
        var source = new TerrainSource(game, game.BuildAssets(_ => true), world, new("FixtureWorld", new(-4,-4,4,4,4)),
            true, default, fillUncoveredLand: true);
        Assert.Equal(300f, source.Height(-6144, -2048));
    }

    [Theory]
    [InlineData(10240, -3812, -2048)] // Western endpoints inside the painted cell
    [InlineData(8192, -3000, -3000)]  // Western endpoints shared with authored LAND at height zero
    public void CorrectsOnlyEmptyCellEndpointsOfBakedTriangles(int west, int westHeight, int eastHeight)
    {
        using var f = new TerrainFixture(missingCell: true, editMod: mod =>
        {
            var paint = Cells(mod).Single(c => c.Grid!.Point.X == -2 && c.Grid.Point.Y == -1).Landscape!;
            paint.Flags = Landscape.Flag.Layers;
            paint.VertexHeightMap = null;
        });
        // These long triangles cross the cell boundary at local X=12288.
        var part = TextureFixture.Card("land", Dirt) with
        {
            Positions = [new(west, 13000, westHeight), new(14336, 13000, eastHeight), new(west, 15000, westHeight), new(14336, 15000, eastHeight)]
        };
        TextureFixture.Put(f.Textures.Data, @"meshes\terrain\FixtureWorld\FixtureWorld.4.-4.-4.btr",
            PenguLOD.Meshes.Authoring.LodNifWriter.Write("land", [part]));
        using var game = GameContext.Open(f.Game);
        var world = game.LoadOrder.PriorityOrder.Worldspace().WinningOverrides().Single();
        var source = new TerrainSource(game, game.BuildAssets(_ => true), world, new("FixtureWorld", new(-4,-4,4,4,4)),
            true, default, fillUncoveredLand: true);
        Assert.Equal(-2048f, source.Height(-6144, -2048));
        Assert.Equal((float)eastHeight, source.Height(-3072, -2048));
    }

    [Theory]
    [InlineData(0, -2048, true)]
    [InlineData(16, -2048, false)]
    [InlineData(0, 300, false)]
    public void EmptyBakedCellsUseTheDefaultMaterialWhileDarkAndSculptedCellsKeepTheirs(byte color, float height, bool fill)
    {
        using var f = new TerrainFixture(missingCell: true);
        BlueDefault(f);
        TextureFixture.Put(f.Textures.Data, @"meshes\terrain\FixtureWorld\FixtureWorld.4.-4.-4.btr",
            PenguLOD.Meshes.TerrainTileBuilder.Build(new("FixtureWorld", LodLevel.Lod4, -4, -4), (_, _) => height, (_, _) => null).Bytes);
        TextureFixture.Put(f.Textures.Data, @"textures\terrain\FixtureWorld\FixtureWorld.4.-4.-4.dds", TextureFixture.Solid(color, color, color));
        TerrainGeneration.Run(f.Request);
        Assert.InRange(Tile(f).Pixels[(8 * 64 + 56) * 4 + 2], fill ? 225 : 0, fill ? 245 : 24);
    }

    [Fact]
    public void UncoveredLandIsFilledAtTheDefaultHeightWithTheDefaultTextureAndWater()
    {
        using var f = new TerrainFixture(missingCell: true); BlueDefault(f);
        var result = TerrainGeneration.Run(f.Request);
        Assert.Contains(result.Warnings, w => w.Contains("FixtureWorld: 1 cell in 1 tile have neither landscape records nor existing terrain LOD")
            && w.Contains("default land height (-2048), first cell -1,-1"));
        Assert.Equal(0, result.Worlds[0].ExistingTilesUsed);
        // The fixture's default water (64) lies above its default land (-2048), so the filled cell is under water like the other 15.
        Assert.Equal(16, result.Tiles[0].WaterCells);
        var mesh = NifGeometryReader.Read("tile.btr", File.ReadAllBytes(GamePath.ToFileSystemPath(f.Output, @"meshes\terrain\FixtureWorld\FixtureWorld.4.-4.-4.btr")), passthru: true, includeUnshaded: true);
        var land = Assert.Single(mesh.Parts, p => p.Name == "land");
        // The north-east corner (16384, 16384) lies in cell (-1,-1), which has no record; the south-west corner (0, 0) is real land at 0.
        float neZ = land.Positions.Where(p => MathF.Abs(p.X - 16384f) < 1f && MathF.Abs(p.Y - 16384f) < 1f).Max(p => p.Z);
        float swZ = land.Positions.Where(p => MathF.Abs(p.X) < 1f && MathF.Abs(p.Y) < 1f).Max(p => p.Z);
        Assert.Equal(-2048f, neZ, 3); Assert.Equal(0f, swZ, 3);
        var tile = Tile(f);
        Assert.InRange(tile.Pixels[(0 * 64 + 63) * 4 + 2], 225, 245); Assert.InRange(tile.Pixels[(0 * 64 + 63) * 4], 0, 20);   // north-east: default texture
        Assert.InRange(tile.Pixels[(63 * 64 + 0) * 4], 230, 245);                                                              // south-west: painted land
    }

    [Fact]
    public void UncoveredLandStopsBeforeAnyTileWhenTheFillIsOff()
    {
        using var f = new TerrainFixture(missingCell: true); BlueDefault(f);
        var lines = new Lines();
        var error = Assert.Throws<InvalidDataException>(() => TerrainGeneration.Run(f.Request with { FillUncoveredLand = false }, lines));
        Assert.Contains("FixtureWorld: 1 cell in 1 tile have neither landscape records nor existing terrain LOD (first cell -1,-1)", error.Message);
        Assert.Contains(TerrainGeneration.FillUncoveredLandOption, error.Message);
        Assert.DoesNotContain(lines.Seen, l => l.StartsWith("Terrain FixtureWorld:"));
        Assert.False(Directory.Exists(f.Output));
    }

    [Fact]
    public void ExistingTerrainLodStillCoversMissingLandBeforeTheDefaultHeightIsUsed()
    {
        using var f = new TerrainFixture(missingCell: true); BlueDefault(f);
        TextureFixture.Put(f.Textures.Data, @"meshes\terrain\FixtureWorld\FixtureWorld.4.-4.-4.btr",
            PenguLOD.Meshes.TerrainTileBuilder.Build(new("FixtureWorld", LodLevel.Lod4, -4, -4), (_, _) => 300, (_, _) => null).Bytes);
        TextureFixture.Put(f.Textures.Data, @"textures\terrain\FixtureWorld\FixtureWorld.4.-4.-4.dds", TextureFixture.Solid(8, 235, 10));
        var result = TerrainGeneration.Run(f.Request with { FillUncoveredLand = false });
        Assert.Equal(1, result.Worlds[0].ExistingTilesUsed);
        Assert.DoesNotContain(result.Warnings, w => w.Contains("neither landscape records"));
        Assert.InRange(Tile(f).Pixels[(0 * 64 + 63) * 4 + 1], 225, 245);
    }

    [Fact]
    public void EveryMissingLandscapeTextureIsListedBeforeAnyTile()
    {
        using var f = new TerrainFixture(editMod: mod =>
        {
            var gone = mod.TextureSets.AddNew(); gone.Diffuse = @"landscape\gone.dds";
            var ltex = mod.LandscapeTextures.AddNew(); ltex.EditorID = "GoneLand"; ltex.TextureSet.SetTo(gone);
            var cell = Cells(mod).Single(c => c.Grid!.Point.X == -2 && c.Grid.Point.Y == -3);
            cell.Landscape!.Layers[0].Header!.Texture.SetTo(ltex);
        });
        BlueDefault(f); File.Delete(GamePath.ToFileSystemPath(f.Textures.Data, @"textures\red.dds"));
        var lines = new Lines();
        var error = Assert.Throws<InvalidDataException>(() => TerrainGeneration.Run(f.Request with { SubstituteMissingTextures = false }, lines));
        Assert.Contains(@"landscape texture textures\red.dds is missing and 16 cells need it (first cell -4,-4)", error.Message);
        Assert.Contains(@"landscape texture textures\landscape\gone.dds is missing and 1 cell need it (first cell -2,-3)", error.Message);
        Assert.Contains(TerrainGeneration.SubstituteMissingTexturesOption, error.Message);
        Assert.DoesNotContain(lines.Seen, l => l.StartsWith("Terrain FixtureWorld:"));
        Assert.False(Directory.Exists(f.Output));
    }

    [Fact]
    public void MissingAndUnresolvedLandscapeTexturesUseTheDefaultTexture()
    {
        using var f = new TerrainFixture(editMod: mod =>
        {
            // A layer whose landscape texture record is not in the load order, in the north-east cell.
            var cell = Cells(mod).Single(c => c.Grid!.Point.X == -1 && c.Grid.Point.Y == -1);
            foreach (var layer in cell.Landscape!.Layers) layer.Header!.Texture.SetTo(new FormKey(mod.ModKey, 0xABCDE));
            // A texture set without a diffuse map, in the south-west cell.
            var empty = mod.TextureSets.AddNew(); var ltex = mod.LandscapeTextures.AddNew(); ltex.TextureSet.SetTo(empty);
            foreach (var layer in Cells(mod).Single(c => c.Grid!.Point.X == -4 && c.Grid.Point.Y == -4).Landscape!.Layers) layer.Header!.Texture.SetTo(ltex);
        });
        BlueDefault(f); File.Delete(GamePath.ToFileSystemPath(f.Textures.Data, @"textures\red.dds"));
        var result = TerrainGeneration.Run(f.Request);
        Assert.Equal(3, result.DefaultTextureInputs);
        Assert.Contains(result.Warnings, w => w.Contains(@"landscape texture textures\red.dds is missing; 14 cells use the default landscape texture instead"));
        Assert.Equal(2, result.Warnings.Count(w => w.Contains("cannot be resolved; 1 cell use the default landscape texture instead")));
        var tile = Tile(f);
        foreach (int pixel in new[] { 0 * 64 + 63, 63 * 64 + 0, 32 * 64 + 32 })
        { Assert.InRange(tile.Pixels[pixel * 4 + 2], 225, 245); Assert.InRange(tile.Pixels[pixel * 4], 0, 20); }

        var error = Assert.Throws<InvalidDataException>(() => TerrainGeneration.Run(f.Request with { SubstituteMissingTextures = false }));
        Assert.Equal(2, error.Message.Split('\n').Count(l => l.Contains("cannot be resolved and 1 cell need it")));
    }

    [Fact]
    public void AnInstalledTextureIsNotReplacedAndPbrTwinsCount()
    {
        using var f = new TerrainFixture(); BlueDefault(f);
        Assert.DoesNotContain(TerrainGeneration.Run(f.Request).Warnings, w => w.Contains("landscape texture"));
        Assert.InRange(Tile(f).Pixels[(32 * 64 + 32) * 4], 230, 245);
        // With twins enabled, the PBR copy is what gets read, so its presence is enough.
        File.Move(GamePath.ToFileSystemPath(f.Textures.Data, @"textures\red.dds"), Path.Combine(Directory.CreateDirectory(Path.Combine(f.Textures.Data, "textures", "pbr")).FullName, "red.dds"));
        var twins = f.Request with { Materials = new(PbrTwins: true, PbrAlbedo: false), SubstituteMissingTextures = false };
        Assert.DoesNotContain(TerrainGeneration.Run(twins).Warnings, w => w.Contains("is missing;"));
        Assert.Throws<InvalidDataException>(() => TerrainGeneration.Run(f.Request with { SubstituteMissingTextures = false }));
    }

    [Fact]
    public void AMissingDefaultTextureIsReportedBecauseNothingCanStandInForIt()
    {
        using var f = new TerrainFixture(missingCell: true);
        var error = Assert.Throws<InvalidDataException>(() => TerrainGeneration.Run(f.Request));
        Assert.Contains($"The default landscape texture {Dirt} is missing", error.Message);
        Assert.False(Directory.Exists(f.Output));
    }

    [Fact]
    public void SeasonalLandscapeTexturesAreCheckedWithTheirSeason()
    {
        using var f = new TerrainFixture(seasons: true); BlueDefault(f);
        File.Delete(GamePath.ToFileSystemPath(f.Textures.Data, @"textures\green.dds"));
        var error = Assert.Throws<InvalidDataException>(() => TerrainGeneration.Run(f.Request with { Seasons = true, SubstituteMissingTextures = false }));
        Assert.Contains(@"FixtureWorld (WIN): landscape texture textures\green.dds is missing and 16 cells need it", error.Message);
        Assert.DoesNotContain(@"textures\red.dds", error.Message);
    }

    [Fact]
    public void PreflightReportsTerrainGapsBeforeAnyStageRuns()
    {
        using var f = new TerrainFixture(missingCell: true); BlueDefault(f);
        File.Delete(GamePath.ToFileSystemPath(f.Textures.Data, @"textures\red.dds"));
        var filled = PipelineDiagnostics.Run(new(Terrain: f.Request));
        Assert.True(filled.CanGenerate);
        Assert.Contains(filled.Issues, i => i is { Severity: "Warning", Code: TerrainInputs.UncoveredLand });
        Assert.Contains(filled.Issues, i => i is { Severity: "Warning", Code: TerrainInputs.MissingTexture } && i.Message.Contains(@"textures\red.dds"));

        var strict = PipelineDiagnostics.Run(new(Terrain: f.Request with { FillUncoveredLand = false, SubstituteMissingTextures = false }));
        Assert.False(strict.CanGenerate);
        Assert.Contains(strict.Issues, i => i is { Severity: "Error", Code: TerrainInputs.UncoveredLand } && i.Action.Contains(TerrainGeneration.FillUncoveredLandOption));
        Assert.Contains(strict.Issues, i => i is { Severity: "Error", Code: TerrainInputs.MissingTexture } && i.Action.Contains(TerrainGeneration.SubstituteMissingTexturesOption));

        var pipeline = GenerationPipeline.Run(new(Terrain: f.Request with { FillUncoveredLand = false }), Path.Combine(f.Root, "cache"));
        Assert.False(pipeline.Success); Assert.Equal("preflight", pipeline.FailedStage);
        Assert.Contains("neither landscape records nor existing terrain LOD", pipeline.Error);
    }
}
