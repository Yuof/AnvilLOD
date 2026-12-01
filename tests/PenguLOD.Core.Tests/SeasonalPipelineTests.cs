using System.Numerics;
using System.Text;
using PenguLOD.Core.Lod;
using PenguLOD.Core.Pipeline;
using PenguLOD.Core.World;
using PenguLOD.Meshes;
using PenguLOD.Meshes.Authoring;
using PenguLOD.Meshes.Nif;
using PenguLOD.Plugins;
using PenguLOD.Testing;
using PenguLOD.Textures;
using Mutagen.Bethesda;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Skyrim;
using Noggog;

namespace PenguLOD.Core.Tests;

public class SeasonalPipelineTests
{
    [Fact]
    public void AutomaticGrassWithoutSeasonRuntimeDoesNotRequireSeasonalInputs()
    {
        using var f=new GrassFixture();
        var result=PipelineDiagnostics.Run(new(Grass:f.Request));
        Assert.DoesNotContain(result.Issues,i=>i.Code=="no-seasonal-swaps");
        Assert.Empty(result.Seasons!);
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void PipelineBuildsAllFourSeasonsAcrossTerrainTreesObjectsAndGrass(bool native)
    {
        using var f=Fixture();string cache=Path.Combine(f.Root,"cache");var request=Request(f,native);
        var result=GenerationPipeline.Run(request,cache);
        Assert.True(result.Success,result.Error);
        Assert.Equal(12,result.Diagnostics!.Seasons!.Count);Assert.All(result.Diagnostics.Seasons,row=>Assert.Equal(0,row.Unresolved));
        Assert.Equal(5,result.Seasons!.Count);
        foreach(var row in result.Seasons)
        {
            Assert.Equal(1,row.TerrainTiles);Assert.Equal(1,row.ObjectBlocks);
            Assert.Equal(native?0:1,row.TreeBlocks);
        }
        var defaultMesh=Read("",request.Lod!.OutputFolder!);
        var normalGrass=Assert.Single(defaultMesh.Parts,p=>p.Material.Textures[0].Equals(GrassLodSource.AtlasDiffuse,StringComparison.OrdinalIgnoreCase));
        foreach(var (season,_) in SeasonSwaps.Seasons)
        {
            string path=GamePath.ToFileSystemPath(f.Output,$@"textures\terrain\FixtureWorld\FixtureWorld.4.-4.-4.{season}.dds");
            Assert.InRange(TextureImages.Decode(File.ReadAllBytes(path)).Pixels[1],225,245);
            var mesh=Read("."+season,request.Lod.OutputFolder!);
            Assert.Contains(mesh.Parts,p=>p.Material.Textures[0].EndsWith("seasonobject.dds",StringComparison.OrdinalIgnoreCase));
            var seasonalGrass=Assert.Single(mesh.Parts,p=>p.Material.Textures[0].Equals(GrassLodSource.AtlasDiffuse,StringComparison.OrdinalIgnoreCase));
            Assert.NotEqual(normalGrass.UVs[0],seasonalGrass.UVs[0]);
            if(native) Assert.Contains(mesh.Parts,p=>p.Material.Textures[0].Equals(@"textures\green.dds",StringComparison.OrdinalIgnoreCase));
        }
        var again=GenerationPipeline.Run(request,cache);Assert.True(again.Success,again.Error);Assert.All(again.Journal.Stages,s=>Assert.True(s.Reused));
        // Same-size INI edits must invalidate cached stages even if the timestamp is restored.
        string ini=GamePath.ToFileSystemPath(f.Textures.Data,@"seasons\Fixture_WIN.ini");var stamp=File.GetLastWriteTimeUtc(ini);
        File.WriteAllText(ini,File.ReadAllText(ini).Replace("revision A","revision B"));File.SetLastWriteTimeUtc(ini,stamp);
        var changed=GenerationPipeline.Run(request,cache);Assert.True(changed.Success,changed.Error);Assert.All(changed.Journal.Stages,s=>Assert.False(s.Reused));
        string bto=GamePath.ToFileSystemPath(request.Lod.OutputFolder!,@"meshes\terrain\FixtureWorld\objects\FixtureWorld.4.-4.-4.WIN.bto");
        string before=OutputSnapshot.HashFile(bto);
        TextureFixture.Put(f.Textures.Data,@"meshes\fixture\seasonobject_lod_0.nif",[1,2,3]);
        var failed=GenerationPipeline.Run(request with {Preflight=false},cache);
        Assert.False(failed.Success);Assert.Equal("lod",failed.FailedStage);Assert.Contains("Season",failed.Error);
        Assert.Equal(before,OutputSnapshot.HashFile(bto));
    }

    [Fact]
    public void ASeasonalObjectWithAnAlternateTextureThatNamesNoTextureSetKeepsItsModelTexture()
    {
        // A mod's seasonal object has an alternate texture entry whose texture set is empty, or comes from a plugin that is not
        // loaded. In game the shape keeps the model's texture. Generation stopped at the end of object LOD with "Unresolved
        // seasonal alternate texture on 000807:SnowOverSkyrim.esp".
        using var f=Fixture(mod=>
        {
            var target=mod.Statics.Single(s=>s.EditorID=="SeasonObject");
            var missing=new AlternateTexture {Name="object:0",Index=0};
            missing.NewTexture.SetTo(new FormKey(ModKey.FromNameAndExtension("NotLoaded.esp"),0x800));
            target.Model!.AlternateTextures=[new AlternateTexture {Name="object:0",Index=0},missing];
        });
        var request=Request(f,native:false);
        var result=GenerationPipeline.Run(request,Path.Combine(f.Root,"cache"));
        Assert.True(result.Success,result.Error);
        var warnings=result.LodReceipt!.Warnings.Where(w=>w.Contains("SeasonObject")).ToArray();
        Assert.Contains(warnings,w=>w.Contains("names no texture set")&&w.Contains("as in game"));
        Assert.Contains(warnings,w=>w.Contains("NotLoaded.esp")&&w.Contains("not in the load order"));
        Assert.Equal(2,warnings.Length);                                           // once each, not once per season
        var mesh=Read(".WIN",request.Lod!.OutputFolder!);
        Assert.Contains(mesh.Parts,p=>p.Material.Textures[0].EndsWith("seasonobject.dds",StringComparison.OrdinalIgnoreCase));

        var strict=GenerationPipeline.Run(request with {Preflight=false,Lod=request.Lod with {SeasonsStrict=true}},Path.Combine(f.Root,"strict-cache"));
        Assert.False(strict.Success);Assert.Equal("lod",strict.FailedStage);
        Assert.Contains("Strict seasonal swaps are on",strict.Error);
    }

    [Fact]
    public void OnlyTheSelectedSeasonsAreGeneratedAndTheOthersAreRemoved()
    {
        using var f=Fixture();string cache=Path.Combine(f.Root,"cache");var all=Request(f,false);
        // A broken summer INI must not matter to a winter-only run, even a strict one.
        var winterOnly=all with {Terrain=all.Terrain! with {OnlySeasons="WIN",SeasonsStrict=true},Lod=all.Lod! with {OnlySeasons="WIN",SeasonsStrict=true}};
        var first=GenerationPipeline.Run(all,cache);Assert.True(first.Success,first.Error);
        Assert.All(first.Seasons!,row=>Assert.Equal((1,1,1),(row.TerrainTiles,row.ObjectBlocks,row.TreeBlocks)));
        TextureFixture.Put(f.Textures.Data,@"seasons\Z_SUM.ini",Encoding.UTF8.GetBytes("[Statics]\nFixtureObject|MissingObject\n[Trees]\nFixtureTree|MissingTree\n[LandTextures]\nFixtureLand|MissingLand\n"));

        var result=GenerationPipeline.Run(winterOnly,cache);
        Assert.True(result.Success,result.Error);
        Assert.Equal(["WIN"],result.Diagnostics!.Seasons!.Select(s=>s.Season).Distinct());
        Assert.DoesNotContain(result.Diagnostics.Issues,i=>i.Code=="unresolved-seasonal-swap");
        foreach(var row in result.Seasons!)
            Assert.Equal(row.Season is "Default" or "WIN"?(1,1,1):(0,0,0),(row.TerrainTiles,row.ObjectBlocks,row.TreeBlocks));
        // The winter block still carries the winter swap and the winter grass cache.
        var normalGrass=Assert.Single(Read("",all.Lod!.OutputFolder!).Parts,p=>p.Material.Textures[0].Equals(GrassLodSource.AtlasDiffuse,StringComparison.OrdinalIgnoreCase));
        var winter=Read(".WIN",all.Lod.OutputFolder!);
        Assert.Contains(winter.Parts,p=>p.Material.Textures[0].EndsWith("seasonobject.dds",StringComparison.OrdinalIgnoreCase));
        Assert.NotEqual(normalGrass.UVs[0],Assert.Single(winter.Parts,p=>p.Material.Textures[0].Equals(GrassLodSource.AtlasDiffuse,StringComparison.OrdinalIgnoreCase)).UVs[0]);
        Assert.True(OutputManagement.Verify([all.Lod.OutputFolder!,all.Textures!.OutputFolder,all.Terrain!.OutputFolder]).Valid);
        Assert.Throws<ArgumentException>(()=>TerrainGeneration.Validate(all.Terrain with {OnlySeasons="monsoon"}));
    }

    [Fact]
    public void DifferentPlansCanTakeTurnsOnOneLodFolderWithSeasonalBlocks()
    {
        // The desktop's buttons are separate plans with their own checkpoints but share the LOD output folder.
        using var f=Fixture();string cache=Path.Combine(f.Root,"cache");var full=Request(f,false);
        var lodOnly=new GenerationPipelineRequest(Lod:full.Lod! with {GeneratedTextureFolder=full.Textures!.OutputFolder,
            GeneratedTerrainFolder=full.Terrain!.OutputFolder,ObjectBrightness=0.5f},Preflight:false);
        var first=GenerationPipeline.Run(full,cache);Assert.True(first.Success,first.Error);
        string winter=GamePath.ToFileSystemPath(full.Lod!.OutputFolder!,@"meshes\terrain\FixtureWorld\objects\FixtureWorld.4.-4.-4.WIN.bto");
        string before=OutputSnapshot.HashFile(winter);
        var other=GenerationPipeline.Run(lodOnly,cache);Assert.True(other.Success,other.Error);
        Assert.NotEqual(before,OutputSnapshot.HashFile(winter));
        var again=GenerationPipeline.Run(full,cache);Assert.True(again.Success,again.Error);
        Assert.Equal(before,OutputSnapshot.HashFile(winter));
        Assert.True(OutputManagement.Verify([full.Lod.OutputFolder!,full.Textures.OutputFolder,full.Terrain.OutputFolder]).Valid);
    }

    [Fact]
    public void DiagnosticsReportUnresolvedAndWrongRecordTypeBeforeGeneration()
    {
        using var f=Fixture();
        TextureFixture.Put(f.Textures.Data,@"seasons\Z_WIN.ini",Encoding.UTF8.GetBytes("[Statics]\nFixtureObject|MissingObject\n[Trees]\nFixtureTree|FixtureObject\n"));
        var request=Request(f,true);
        // Strict seasonal swaps block generation before anything is written.
        var strict=PipelineDiagnostics.Run(request with {Lod=request.Lod! with {SeasonsStrict=true}});
        Assert.False(strict.CanGenerate);Assert.Equal(2,strict.Seasons!.Sum(s=>s.Unresolved));
        Assert.Equal(2,strict.Issues.Count(i=>i.Code=="unresolved-seasonal-swap"&&i.Severity=="Error"));
        Assert.False(Directory.Exists(f.Output));
        // By default they are reported and skipped, as Seasons of Skyrim skips them in game.
        var report=PipelineDiagnostics.Run(request);
        Assert.True(report.CanGenerate);
        Assert.Equal(2,report.Issues.Count(i=>i.Code=="unresolved-seasonal-swap"&&i.Severity=="Warning"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IncrementalBuildRestoresMissingAndCorruptTreeOutputs(bool corrupt)
    {
        using var f = Fixture();
        const string vanilla = @"meshes\terrain\FixtureWorld\trees\FixtureWorld.4.0.-4.btt";
        TextureFixture.Put(f.Textures.Data, vanilla, TreeLodFiles.EmptyBlock());
        var request = Request(f, false);
        string cache = Path.Combine(f.Root, "cache"), output = request.Lod!.OutputFolder!;
        var first = GenerationPipeline.Run(request, cache);
        Assert.True(first.Success, first.Error);
        var targets = Directory.GetFiles(output, "*", SearchOption.AllDirectories).Where(path =>
            path.EndsWith(".btt", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".lst", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".WIN.dds", StringComparison.OrdinalIgnoreCase) && path.Contains("trees", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(path => path, File.ReadAllBytes);
        Assert.Contains(targets.Keys, path => path.EndsWith(".WIN.btt"));
        Assert.Equal(TreeLodFiles.EmptyBlock(), targets[GamePath.ToFileSystemPath(output, vanilla)]);
        foreach (var (path, bytes) in targets)
        {
            if (corrupt) { var bad = bytes.ToArray(); bad[0] ^= 255; File.WriteAllBytes(path, bad); }
            else File.Delete(path);
        }
        if (corrupt)
        {
            string[] Snapshot() => Directory.GetFiles(output, "*", SearchOption.AllDirectories).Order()
                .Select(p => Path.GetRelativePath(output, p) + "=" + OutputSnapshot.HashFile(p)).ToArray();
            var damaged = Snapshot();
            using var cancel = new CancellationTokenSource();
            var onRepair = new CallbackProgress(line => {
                if (line.StartsWith("Tree LOD ") && line.Contains(" types in a ")) cancel.Cancel();
            });
            Assert.ThrowsAny<OperationCanceledException>(() => GenerationPipeline.Run(request, cache, onRepair, cancel.Token));
            Assert.Equal(damaged, Snapshot());
        }
        var next = GenerationPipeline.Run(request, cache);
        Assert.True(next.Success, next.Error);
        foreach (var (path, bytes) in targets) Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.True(OutputManagement.Verify([output, request.Textures!.OutputFolder, request.Terrain!.OutputFolder]).Valid);
    }

    [Fact]
    public void WinterReplacementCanCreateTheOnlyObjectBlockAndRemoveItAgain()
    {
        using var f = Fixture();
        File.Delete(GamePath.ToFileSystemPath(f.Textures.Data, @"meshes\fixture\object_lod_0.nif"));
        var request = new ScanRequest(f.Game, new(Worldspaces:["FixtureWorld"], TreeLod:false, DynamicLod:false, GridObjects:false),
            OutputFolder:Path.Combine(f.Root, "lod"), Generate:true, Seasons:true, OnlySeasons:"WIN", GrassLod:false,
            ChildWorlds:false, RemoveBuried:false, RemoveUnderwater:false, SkseDll:SkseDllChoice.None);
        var result = ScanPipeline.Run(request, null, default);
        Assert.Equal(0, result.Stats.LodReferencesFound);
        Assert.Contains(Read(".WIN", request.OutputFolder!).Parts, p => p.Material.Textures[0].EndsWith("seasonobject.dds"));
        Assert.DoesNotContain(Directory.GetFiles(request.OutputFolder!, "*.bto", SearchOption.AllDirectories), p => !p.EndsWith(".WIN.bto"));
        ScanPipeline.Run(request with { Seasons = false }, null, default);
        Assert.Empty(Directory.GetFiles(request.OutputFolder!, "*.bto", SearchOption.AllDirectories));
    }

    [Fact]
    public void UnderwaterCullingWorksWithBuriedCullingDisabledAndInvalidatesTheBlock()
    {
        FormKey worldKey = default;
        using var f = Fixture(mod => {
            var world = mod.Worldspaces.Single();
            worldKey = world.FormKey;
            world.LandDefaults!.DefaultWaterHeight = 2000;
            foreach (var cell in world.SubCells[0].Items[0].Items) cell.WaterHeight = null;
        });
        var part = TextureFixture.Card("submerged", @"textures\object.dds");
        var submerged = part with { Positions = part.Positions.Select(p => new Vector3(p.X, p.Y, 4 + p.Z/80)).ToArray() };
        TextureFixture.Put(f.Textures.Data, @"meshes\fixture\object_lod_0.nif", LodNifWriter.Write("object", [submerged]));
        var request = new ScanRequest(f.Game, new(Worldspaces:["FixtureWorld"], TreeLod:false, DynamicLod:false, GridObjects:false),
            OutputFolder:Path.Combine(f.Root, "lod"), Generate:true, GrassLod:false, ChildWorlds:false,
            RemoveBuried:false, RemoveUnderwater:false, SkseDll:SkseDllChoice.None);
        var keep = ScanPipeline.Run(request, null, default).Generation!;
        Assert.True(keep.Triangles > 0);
        var water = ScanPipeline.Run(request with { RemoveUnderwater = true }, null, default).Generation!;
        Assert.Equal(0, water.Triangles);
        Assert.True(water.TrianglesCulled > 0);
        var land = ScanPipeline.Run(request with { RemoveBuried = true }, null, default).Generation!;
        Assert.Equal(keep.Triangles, land.Triangles);
        var both = ScanPipeline.Run(request with { RemoveBuried = true, RemoveUnderwater = true }, null, default).Generation!;
        Assert.Equal(0, both.Triangles);

        void WriteWaterHeight(float height)
        {
            var patch = new SkyrimMod(ModKey.FromNameAndExtension("WaterLevel.esp"), SkyrimRelease.SkyrimSE);
            patch.Worldspaces.Add(new Worldspace(worldKey, SkyrimRelease.SkyrimSE) { EditorID = "FixtureWorld",
                LandDefaults = new WorldspaceLandDefaults { DefaultWaterHeight = height, DefaultLandHeight = -2048 } });
            patch.WriteToBinary(Path.Combine(f.Textures.Data, "WaterLevel.esp"));
        }
        WriteWaterHeight(-2000);
        File.AppendAllText(f.Textures.Plugins, "\n*WaterLevel.esp\n");
        var incremental = request with { CleanOutput = false, RemoveUnderwater = true };
        var dry = ScanPipeline.Run(incremental, null, default);
        Assert.Equal(keep.Triangles, dry.Generation!.Triangles);
        Assert.Empty(ScanPipeline.Run(incremental, null, default).Plan.Rebuild);
        WriteWaterHeight(2000);
        var flooded = ScanPipeline.Run(incremental, null, default);
        Assert.NotEmpty(flooded.Plan.Rebuild);
        Assert.Equal(0, flooded.Generation!.Triangles);
    }

    private sealed class CallbackProgress(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }

    private static TerrainFixture Fixture(Action<SkyrimMod>? edit=null)
    {
        uint baseId=0,seasonId=0;
        var f=new TerrainFixture(seasons:true,treeAlternates:true,editMod:mod=>
        {
            var a=mod.Statics.AddNew();a.EditorID="FixtureObject";a.Model=new Model {File=@"fixture\object.nif"};a.MajorFlags|=Static.MajorFlag.HasDistantLOD;
            var b=mod.Statics.AddNew();b.EditorID="SeasonObject";b.Model=new Model {File=@"fixture\seasonobject.nif"};b.MajorFlags|=Static.MajorFlag.HasDistantLOD;
            var placed=new PlacedObject(mod.GetNextFormKey(),SkyrimRelease.SkyrimSE) {Placement=new Placement {Position=new P3Float(-9500,-9500,0)}};
            placed.Base.SetTo(a);mod.Worldspaces.Single().SubCells[0].Items[0].Items[0].Temporary.Add(placed);
            var grass=mod.Grasses.AddNew();grass.EditorID="FixtureGrass";grass.Model=new Model {File=@"grass\testplant.nif"};baseId=grass.FormKey.ID;
            var replacement=mod.Grasses.AddNew();replacement.EditorID="SeasonGrass";replacement.Model=new Model {File=@"grass\seasonplant.nif"};seasonId=replacement.FormKey.ID;
            mod.LandscapeTextures.First().Grasses.Add(grass.ToLink());mod.LandscapeTextures.Last().Grasses.Add(replacement.ToLink());
            edit?.Invoke(mod);
        });
        string data=f.Textures.Data;
        foreach(string name in new[]{"object","seasonobject"})
        {
            byte[] mesh=LodNifWriter.Write("object",[TextureFixture.Card("object",$@"textures\{name}.dds")]);
            TextureFixture.Put(data,$@"meshes\fixture\{name}.nif",mesh);TextureFixture.Put(data,$@"meshes\fixture\{name}_lod_0.nif",mesh);
            TextureFixture.Put(data,$@"textures\{name}.dds",TextureFixture.Solid(80,100,220));
        }
        TextureFixture.Put(data,@"meshes\grass\testplant.nif",LodNifWriter.Write("grass",[TextureFixture.Card("grass",@"textures\red.dds")]));
        TextureFixture.Put(data,@"meshes\grass\seasonplant.nif",LodNifWriter.Write("grass",[TextureFixture.Card("grass",@"textures\green.dds")]));
        TextureFixture.Put(data,@"grass\FixtureWorldx-003y-003.cgid",Cache(@"grass\testplant.nif",baseId));
        foreach(var (suffix,_) in SeasonSwaps.Seasons)
        {
            TextureFixture.Put(data,$@"seasons\Fixture_{suffix}.ini",Encoding.UTF8.GetBytes("; revision A\n[Trees]\nFixtureTree|WinterTree\n[LandTextures]\nFixtureLand|WinterLand\n[Statics]\nFixtureObject|SeasonObject\n"));
            TextureFixture.Put(data,$@"grass\FixtureWorldx-003y-003.{suffix}.cgid",Cache(@"grass\seasonplant.nif",seasonId));
        }
        return f;
    }
    private static GenerationPipelineRequest Request(TerrainFixture f,bool native) => new(
        Textures:f.Textures.Request with {Stitched=false,Trees=true,Grass=true},Terrain:f.Request with {Seasons=true},
        Lod:new(f.Game,new(Worldspaces:["FixtureWorld"],TreeLod:true,DynamicLod:false,GridObjects:false,Tree3D:new(Enabled:native)),
            OutputFolder:Path.Combine(f.Root,"lod"),Generate:true,Seasons:true,GrassLod:true,GrassDensity:1,ChildWorlds:false,SkseDll:SkseDllChoice.None,
            RemoveBuried:false,RemoveUnderwater:false,CleanOutput:false));
    private static LodMesh Read(string suffix,string output)
    {
        string path=GamePath.ToFileSystemPath(output,$@"meshes\terrain\FixtureWorld\objects\FixtureWorld.4.-4.-4{suffix}.bto");
        return NifGeometryReader.Read(path,File.ReadAllBytes(path),passthru:true);
    }
    private static byte[] Cache(string model,uint id)
    {
        using var bytes=new MemoryStream();using var w=new BinaryWriter(bytes);
        w.Write(1);byte[] name=Encoding.ASCII.GetBytes(model+"\0");w.Write(name.Length);w.Write(name);w.Write(1f);w.Write(id);w.Write(new byte[]{1,1,0});w.Write(1);
        w.Write(-10000f);w.Write(-10000f);w.Write(0f);for(int i=0;i<4;i++)w.Write(0f);w.Write(1);w.Write(16);
        for(int i=0;i<16;i++)w.Write(BitConverter.HalfToUInt16Bits((Half)(i<2?-10000:i is 3 or 4?1:0)));
        return bytes.ToArray();
    }
}
