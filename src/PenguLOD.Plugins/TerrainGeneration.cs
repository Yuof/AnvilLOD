using System.Diagnostics;
using System.Numerics;
using System.Text.Json;
using PenguLOD.Core;
using PenguLOD.Core.Lod;
using PenguLOD.Core.Pipeline;
using PenguLOD.Core.World;
using PenguLOD.Meshes;
using PenguLOD.Textures;
using Mutagen.Bethesda;
using Mutagen.Bethesda.Skyrim;

namespace PenguLOD.Plugins;

public sealed record TerrainGenerationRequest(GameContextOptions Game, string OutputFolder,
    IReadOnlyCollection<string>? Worldspaces = null, IReadOnlyCollection<LodLevel>? Levels = null,
    int TextureSize = 512, float Brightness = 1, float VertexColorStrength = 1, float TextureRepeatsPerCell = 24,
    float SkirtDepth = 512, bool Water = true, bool UseExistingTerrain = true, bool ExportHeightmaps = true,
    int HeightmapMaximumSize = 8192, bool Seasons = false, TerrainMaterialSettings? Materials = null,
    bool FillUncoveredLand = true, bool SubstituteMissingTextures = true, bool SeasonsStrict = false,
    // With Seasons: the seasons to generate, as SeasonSwaps.SelectionText writes them ("WIN" or "WIN,SUM"); null = all four.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? OnlySeasons = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    TerrainLevelValues<int>? DiffuseSizes = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    TerrainLevelValues<int>? NormalSizes = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    TerrainLevelValues<string>? DiffuseFormats = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    TerrainLevelValues<float>? MeshMaxErrors = null,
    bool ProtectCellBorders = true,
    bool OptimizeUnseen = true)
{
    public static readonly TerrainLevelValues<float> DefaultMaxErrors = new(6f, 16f, 36f, 72f);
    public int DiffuseSizeFor(LodLevel level) => DiffuseSizes?.For(level) ?? TextureSize;
    public int NormalSizeFor(LodLevel level) => NormalSizes?.For(level) ?? DiffuseSizeFor(level);
    public string DiffuseFormatFor(LodLevel level) => DiffuseFormats?.For(level) ?? "BC7";
    public float MaxErrorFor(LodLevel level) => MeshMaxErrors?.For(level) ?? DefaultMaxErrors.For(level);
}
public sealed record TerrainTileResult(string Worldspace, int Level, int X, int Y, int Triangles, int WaterCells, string? Season = null);
public sealed record TerrainWorldResult(string Worldspace, int LandscapeCells, int ExistingTilesUsed, int Tiles, string? Heightmap);
public sealed record TerrainPerformance(int BuiltTiles, int ReusedTiles, IReadOnlyDictionary<string,double> Timings);
public sealed record TerrainGenerationResult(string OutputFolder, IReadOnlyList<TerrainWorldResult> Worlds,
    IReadOnlyList<TerrainTileResult> Tiles, IReadOnlyList<string> Warnings, double Seconds, string? PreviousOutput, OutputSnapshot Output,
    IReadOnlyList<TerrainMaterialReport>? Materials = null, TerrainPerformance? Performance = null,
    int? DefaultTextureInputs = null);

public static class TerrainGeneration
{
    public const string ManifestName = "PenguLOD.terrain.json";
    /// <summary>Setting names as the desktop shows them; messages that tell the user which one to change use the same text.</summary>
    public const string FillUncoveredLandOption = "Fill uncovered land at the default height";
    public const string SubstituteMissingTexturesOption = "Use the default texture for missing landscape textures";
    public static void Validate(TerrainGenerationRequest r)
    {
        GenerationDestination.Validate(r.Game, r.OutputFolder);
        (r.Materials ?? new()).Validate();
        PenguLOD.Core.Lod.SeasonSwaps.Selection(r.OnlySeasons);
        static void CheckPot(int s)
        {
            if (s is < 64 or > 2048 || (s & (s - 1)) != 0)
                throw new ArgumentException("Terrain texture size must be a power of two from 64 to 2048.");
        }
        CheckPot(r.TextureSize);
        if (r.DiffuseSizes is { } ds) foreach (int s in ds.All()) CheckPot(s);
        if (r.NormalSizes is { } ns) foreach (int s in ns.All()) CheckPot(s);
        if (r.DiffuseFormats is { } df)
            foreach (string f in df.All())
                if (!f.Equals("BC7", StringComparison.OrdinalIgnoreCase) && !f.Equals("BC1", StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("Terrain diffuse format must be BC7 or BC1.");
        if (r.MeshMaxErrors is { } me)
            foreach (float e in me.All())
                if (!float.IsFinite(e) || e is < 0f or > 4096f)
                    throw new ArgumentException("Terrain mesh max error must be between 0 and 4096 game units.");
        if(r.HeightmapMaximumSize is <128 or >16384 || (r.HeightmapMaximumSize&(r.HeightmapMaximumSize-1))!=0)throw new ArgumentException("Heightmap size limit must be a power of two from 128 to 16384.");
        if(!float.IsFinite(r.Brightness) || r.Brightness is <.1f or >4 || !float.IsFinite(r.VertexColorStrength) || r.VertexColorStrength is <0 or >1
            || !float.IsFinite(r.TextureRepeatsPerCell) || r.TextureRepeatsPerCell is <1 or >128 || !float.IsFinite(r.SkirtDepth) || r.SkirtDepth is <0 or >16384)
            throw new ArgumentException("Invalid terrain brightness, vertex colour, tiling or skirt setting.");
        if(r.Levels is { Count:0 } || r.Levels?.Any(l=>l is not (LodLevel.Lod4 or LodLevel.Lod8 or LodLevel.Lod16 or LodLevel.Lod32))==true)
            throw new ArgumentException("Terrain levels must be 4, 8, 16 or 32.");
        if(Directory.Exists(r.OutputFolder) && !File.Exists(Path.Combine(r.OutputFolder,ManifestName))
            && Directory.EnumerateFileSystemEntries(r.OutputFolder).Any(p=>!Path.GetFileName(p).Equals("meta.ini",StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Choose a new terrain output folder, or one previously generated by PenguLOD terrain generation.");
    }
    public static TerrainGenerationResult Run(TerrainGenerationRequest request,IProgress<string>? progress=null,CancellationToken ct=default)
        => RunCore(request,progress,ct,null,null);
    /// <param name="beforePublish">Called with the staged folder and its file hashes just before publication, e.g. to write the output receipt.</param>
    internal static TerrainGenerationResult RunWithCheckpoints(TerrainGenerationRequest request,string folder,string fingerprint,bool reuse,IProgress<string>? progress,CancellationToken ct,
        Action<string,OutputSnapshot>? beforePublish=null)
        => RunCore(request,progress,ct,new TerrainTileCache(folder,fingerprint,reuse,progress,ct,request.OutputFolder),beforePublish);
    private static TerrainGenerationResult RunCore(TerrainGenerationRequest request,IProgress<string>? progress,CancellationToken ct,TerrainTileCache? cache,
        Action<string,OutputSnapshot>? beforePublish)
    {
        Validate(request);ct.ThrowIfCancellationRequested();var watch=Stopwatch.StartNew();
        using var limits=RunLimits.Enter(RunLimits.Parallel(ct).MaxDegreeOfParallelism,ct,RunLimits.CacheDirectory);
        using var preparation=WorkTiming.Measure("preparation");
        using var game=GameContext.Open(request.Game with{ExcludeFolder=request.OutputFolder,ExtraLooseRoots=["textures","meshes","lodsettings","seasons"]},progress);
        if(game.MissingPlugins.Count>0)throw new InvalidDataException("Resolve missing plugins before terrain generation: "+string.Join(", ",game.MissingPlugins.Take(5)));
        var assets=game.BuildAssets(p=>p.StartsWith("textures\\") || p.StartsWith("meshes\\terrain\\") || p.StartsWith("lodsettings\\") || p.StartsWith("seasons\\"));
        if(assets.SkippedArchives.Count>0)throw new InvalidDataException("Terrain generation cannot read required archives: "+string.Join(", ",assets.SkippedArchives));
        string defaultDiffuse = TerrainDefaultTexture.Resolve(request.Game, game.DataFolder);
        string defaultNormal = TerrainDefaultTexture.Resolve(request.Game, game.DataFolder, normal: true);
        progress?.Report("Default landscape diffuse: " + defaultDiffuse);
        var wanted=request.Worldspaces is {Count:>0}?new HashSet<string>(request.Worldspaces,StringComparer.OrdinalIgnoreCase):null;

        var owned = new OutputSnapshot();
        var reports=new List<TerrainWorldResult>();var tiles=new List<TerrainTileResult>();var warnings=new List<string>(game.Warnings);
        var worlds=WorldspaceNames.Read(game, Warn).Values.Where(w=>!w.IsDeleted && w.EditorID is {} id && (wanted is null||wanted.Contains(id))).ToArray();
        // Every missing input is found before the first tile, so one run reports them all.
        progress?.Report("Checking landscape textures and terrain coverage...");
        var inputIssues=TerrainInputs.Check(game,assets,request,ct);
        if(inputIssues.Where(i=>i.Blocking).ToArray() is {Length:>0} blocking)throw new InvalidDataException(TerrainInputs.Describe(blocking));
        var materialReports = new HashSet<TerrainMaterialReport>();
        var timings=new Dictionary<string,double>();int built=0,reused=0;
        // Decoded once for the run: worldspaces share most of their landscape textures.
        var textures=new TerrainTextures(assets,ct);
        // Found once for the run, not once per worldspace and season.
        progress?.Report("Reading landscape and cell records...");
        var records=TerrainRecords.Read(game,ct,worlds.Select(w=>w.FormKey).ToHashSet());
        void Warn(string s){warnings.Add(s);progress?.Report("WARNING: "+s);}
        foreach(var issue in inputIssues)Warn(issue.Message);
        var seasons = request.Seasons ? SeasonalAssets.Read(game,assets,"LandTextures",request.SeasonsStrict,Warn,PenguLOD.Core.Lod.SeasonSwaps.Selection(request.OnlySeasons)) : new Dictionary<string,Dictionary<Mutagen.Bethesda.Plugins.FormKey,Mutagen.Bethesda.Plugins.FormKey>>();
        using var stage=new StagedOutput(request.OutputFolder,false,progress,ct);
        preparation.Dispose();using var generation=WorkTiming.Measure("generation");
        var empty=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var world in worlds)
        {
            ct.ThrowIfCancellationRequested();string name=world.EditorID!;
            if(!TerrainInputs.ValidName(name))
            {
                // An explicitly requested world must not be skipped silently; with all worlds selected, one odd EditorID
                // must not stop terrain for the others.
                if(wanted is not null)throw new InvalidDataException("Unsupported worldspace EditorID: "+name);
                Warn(name+": EditorID contains characters that terrain LOD file names cannot use; worldspace skipped.");continue;
            }
            if(TerrainInputs.ReadLodSettings(assets,name) is not {} settings) {Warn(name+": no LOD settings; worldspace skipped.");continue;}
            if(!TerrainInputs.ValidStride(settings))throw new InvalidDataException(name+": invalid LOD grid bounds.");
            var levels=(request.Levels??new[]{LodLevel.Lod4,LodLevel.Lod8,LodLevel.Lod16,LodLevel.Lod32}).Where(settings.Supports).Distinct().ToArray();
            var grid=new LodGrid(name,settings);var source=new TerrainSource(game,assets,world,grid,request.UseExistingTerrain,ct,defaultDiffuse:defaultDiffuse,defaultNormal:defaultNormal,materials:request.Materials,
                fillUncoveredLand:request.FillUncoveredLand,substituteMissingTextures:request.SubstituteMissingTextures,sharedTextures:textures,records:records);
            var planned=source.Tiles(levels).ToArray();
            // Nothing to generate is not a failure, even for a world picked by name: a tester's run with every world ticked was
            // discarded after 20 minutes for two worlds without any landscape.
            if(planned.Length==0){Warn(name+": no landscape or existing terrain in the selected grid/levels; skipped.");empty.Add(name);continue;}
            if(request.Water && !source.HasLodWater) Warn(name+": no worldspace LOD-water record; water meshes are omitted to avoid invalid engine references.");
            var fallbackUsed=GenerateTiles(planned,source,null);
            foreach (var (season, swaps) in seasons)
            {
                var seasonal = new TerrainSource(game,assets,world,grid,request.UseExistingTerrain,ct,swaps,season,defaultDiffuse,defaultNormal,request.Materials,
                    request.FillUncoveredLand,request.SubstituteMissingTextures,textures,records);
                if (GenerateTiles(planned,seasonal,season).Count>0) Warn($"{name} {season}: missing LAND uses installed seasonal terrain textures where present, otherwise the installed default terrain. Check these areas in game.");
            }
            string? heightmap=null;
            if(request.ExportHeightmaps)
            {
                progress?.Report("Exporting terrain-shadow heightmap: "+name);
                int minX=planned.Min(t=>t.X),minY=planned.Min(t=>t.Y),maxX=planned.Max(t=>t.X+(int)t.Level)-1,maxY=planned.Max(t=>t.Y+(int)t.Level)-1;
                var (defaultLand,_)=TerrainInputs.Defaults(world);
                // Each worker samples heights through its own view of the landscape.
                var samplers=new System.Collections.Concurrent.ConcurrentBag<TerrainSource>();
                try
                {
                    var export=Measure("terrain-heightmap",()=>TerrainHeightmap.Export(name,minX,minY,maxX,maxY,request.HeightmapMaximumSize,source.Height,ct,
                        ()=>{var fork=source.Fork();samplers.Add(fork);return fork.Height;}, request.FillUncoveredLand ? (float?)defaultLand : null, Warn));
                    foreach(var fork in samplers)fallbackUsed.UnionWith(fork.FallbackUsed);
                    heightmap=export.Path;Write(heightmap,export.Bytes);
                }
                catch(InvalidDataException e)
                {
                    Warn($"{name}: skipped terrain-shadow heightmap export ({e.Message})");
                }
            }
            reports.Add(new(name,source.Cells.Count,fallbackUsed.Count,planned.Length*(1+seasons.Count),heightmap));
            if(fallbackUsed.Count>0)Warn($"{name}: sampled {fallbackUsed.Count} existing terrain tiles for missing LAND. Those areas retain the source terrain's detail.");
            Write(LodSettings.RelativePathFor(name),settings.ToBytes());
        }
        if(tiles.Count==0)throw new InvalidDataException("No terrain tiles were generated. Check worldspace selection, LOD settings and landscape coverage.");
        if(wanted is not null && wanted.Except(reports.Select(r=>r.Worldspace),StringComparer.OrdinalIgnoreCase).Except(empty,StringComparer.OrdinalIgnoreCase).ToList() is {Count:>0} notGenerated)
            throw new InvalidDataException("Not all explicitly selected worldspaces generated terrain: "+string.Join(", ",notGenerated.Take(10))+". Review the warnings; previous output was preserved.");
        generation.Dispose();
        var materials = materialReports.OrderBy(m=>m.Source,StringComparer.Ordinal).ThenBy(m=>m.Diffuse,StringComparer.Ordinal).ToArray();
        var performance=new TerrainPerformance(built,reused,new Dictionary<string,double>(timings));
        progress?.Report($"Terrain tiles: {built} generated, {reused} restored from verified checkpoints; {timings.GetValueOrDefault("terrain-sampling"):F2}s sampling, {timings.GetValueOrDefault("terrain-encoding"):F2}s encoding.");
        var manifest=new {Version=1,ApplicationVersion=ProductInfo.Version,GeneratedAt=DateTimeOffset.UtcNow,Request=request,Worlds=reports,Tiles=tiles,Materials=materials,Performance=performance,Warnings=warnings,Files=owned.Files};
        Write(ManifestName,JsonSerializer.SerializeToUtf8Bytes(manifest,PersistentPipeline.Json));
        OutputSnapshot output;using(WorkTiming.Measure("output-verification"))output=OutputSnapshot.Capture(stage.Payload,progress,ct);
        beforePublish?.Invoke(stage.Payload,output);
        stage.Commit(progress);
        int substitutions = inputIssues.Count(issue => issue.Code is TerrainInputs.MissingTexture or TerrainInputs.UnresolvedTexture);
        return new(request.OutputFolder,reports,tiles,warnings,watch.Elapsed.TotalSeconds,stage.PreviousOutput,output,materials,performance,substitutions);
        void Write(string relative,byte[] bytes) { var (file,hash)=Put(relative,bytes);owned.Files[file]=hash; }
        // Safe from any worker: every tile has its own files, and the caller records the hash.
        (string File,string Hash) Put(string relative,byte[] bytes) => Measure("terrain-writing",()=>
        {
            ct.ThrowIfCancellationRequested();using var timing=WorkTiming.Measure("file-write-worker");
            string path=GamePath.ToFileSystemPath(stage.Payload,relative);Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.WriteAllBytes(path,bytes);
            // Hash the bytes just written rather than reading the file back; the staged scope reuses it when capturing.
            return (Path.GetRelativePath(stage.Payload,path).Replace('\\','/'),WrittenOutputHashes.RecordAndHash(path,bytes));
        });
        // With several workers a phase's time is the sum over them, so it can exceed the time on the clock.
        T Measure<T>(string phase,Func<T> action)
        {
            using var timing=WorkTiming.Measure(phase);var timer=Stopwatch.StartNew();
            try {return action();}finally {lock(timings)timings[phase]=timings.GetValueOrDefault(phase)+timer.Elapsed.TotalSeconds;}
        }
        // Tiles are independent, so they are built on every worker at once. Results are recorded in tile order
        // afterwards, which keeps the manifest and the warnings the same from run to run.
        HashSet<QuadKey> GenerateTiles(QuadKey[] planned,TerrainSource source,string? season)
        {
            var receipts=new TerrainTileReceipt?[planned.Length];var restored=new bool[planned.Length];int done=0;
            string label="Terrain "+planned[0].Worldspace+(season is null?"":" "+season);
            OrderedParallel.For(planned.Length,source.Fork,(index,fork)=>
            {
                var tile=planned[index];
                (receipts[index],restored[index])=GenerateTile(tile,fork,season);
                progress?.Report($"{label}: {Interlocked.Increment(ref done)}/{planned.Length} — LOD{(int)tile.Level} ({tile.X},{tile.Y})");
            },ct);
            var fallback=new HashSet<QuadKey>();
            for(int index=0;index<planned.Length;index++)
            {
                var receipt=receipts[index]!;
                foreach(var file in receipt.Output.Files)owned.Files[file.Key]=file.Value;
                fallback.UnionWith(receipt.FallbackTiles);materialReports.UnionWith(receipt.Materials);
                foreach(string warning in receipt.Warnings)if(!warnings.Contains(warning))Warn(warning);
                tiles.Add(receipt.Tile);if(restored[index])reused++;else built++;
            }
            return fallback;
        }
        (TerrainTileReceipt Receipt,bool Restored) GenerateTile(QuadKey tile,TerrainSource source,string? season)
        {
            ct.ThrowIfCancellationRequested();
            string stem=$"{tile.Worldspace}.{(int)tile.Level}.{tile.X}.{tile.Y}"+(season is null?"":"."+season);
            string[] files=[$"meshes/terrain/{tile.Worldspace}/{stem}.btr",$"textures/terrain/{tile.Worldspace}/{stem}.dds",$"textures/terrain/{tile.Worldspace}/{stem}_n.dds"];
            var identity=new TerrainTileResult(tile.Worldspace,(int)tile.Level,tile.X,tile.Y,0,0,season);
            var saved=cache is null?null:Measure("terrain-cache-verification",()=>cache.Restore(identity,files,stage.Payload));
            if(saved is not null)
            {
                progress?.Report($"Reused terrain tile {stem}: mesh and both textures verified.");return (saved,true);
            }
            source.BeginTile();
            var written=new Dictionary<string,string>();
            void Add(string relative,byte[] bytes) { var (file,hash)=Put(relative,bytes);written[file]=hash; }
            var waterSampler = (int x, int y) => request.Water && source.HasLodWater ? source.Water(x, y) : null;
            var mesh=Measure("terrain-mesh",()=>TerrainTileBuilder.Build(tile,source.Height,waterSampler,request.SkirtDepth,ct,season,
                request.MaxErrorFor(tile.Level),request.ProtectCellBorders,request.OptimizeUnseen));
            Add(files[0],mesh.Bytes);
            var (diffuse,normal)=Measure("terrain-sampling",()=>Bake(tile,source,request,ct));
            bool bc1 = request.DiffuseFormatFor(tile.Level).Equals("BC1", StringComparison.OrdinalIgnoreCase);
            Add(files[1],Measure("terrain-encoding",()=> bc1 ? TextureImages.EncodeBc1(diffuse) : TextureImages.Encode(diffuse)));
            Add(files[2],Measure("terrain-encoding",()=>TextureImages.Encode(normal,normal:true)));
            var receipt=new TerrainTileReceipt(identity with {Triangles=mesh.Land.Indices.Length/3,WaterCells=mesh.WaterCells},
                new OutputSnapshot {Files=files.ToDictionary(f=>f,f=>written[f])},source.FallbackUsed.ToArray(),source.MaterialReports.ToArray(),source.MaterialWarnings.ToArray());
            if(cache is not null)Measure("terrain-cache-writing",()=>{cache.Store(receipt,stage.Payload);return true;});
            progress?.Report("Completed terrain tile "+stem);
            return (receipt,false);
        }

    }
    public static OutputSnapshot ReadManifest(string folder)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, ManifestName)));
        var root = document.RootElement;
        if (root.GetProperty("Version").GetInt32() != 1) throw new InvalidDataException("Unsupported terrain manifest; regenerate terrain.");
        return new OutputSnapshot { Files = root.GetProperty("Files").Deserialize<Dictionary<string, string>>() ?? throw new InvalidDataException("Missing terrain files.") };
    }
    private static (TextureImage Diffuse,TextureImage Normal) Bake(QuadKey tile,TerrainSource source,TerrainGenerationRequest settings,CancellationToken ct)
    {
        float strength = (settings.Materials ?? new()).NormalStrength;
        int diffuseSize = settings.DiffuseSizeFor(tile.Level), normalSize = settings.NormalSizeFor(tile.Level);
        int size = Math.Max(diffuseSize, normalSize);
        var diffuse=TextureImages.Blank(size,size);var normal=TextureImages.Blank(size,size);
        float span=(int)tile.Level*4096f,footprint=span/size;
        for(int y=0;y<size;y++)
        {
            ct.ThrowIfCancellationRequested();
            for(int x=0;x<size;x++)
            {
                float wx=tile.X*4096f+(x+.5f)*footprint,wy=tile.Y*4096f+span-(y+.5f)*footprint;
                var sample=source.Surface(wx,wy,footprint,settings.TextureRepeatsPerCell,settings.VertexColorStrength);
                var color=sample.Color*settings.Brightness;
                int o=(y*size+x)*4;diffuse.Pixels[o]=TerrainSource.Srgb(color.X);diffuse.Pixels[o+1]=TerrainSource.Srgb(color.Y);diffuse.Pixels[o+2]=TerrainSource.Srgb(color.Z);diffuse.Pixels[o+3]=255;
                float h=source.Height(wx,wy)??throw new InvalidDataException("Missing height while baking terrain normals.");
                float step=Math.Max(128,footprint*.5f);
                float dx=((source.Height(wx+step,wy)??h)-(source.Height(wx-step,wy)??h))/(2*step);
                float dy=((source.Height(wx,wy+step)??h)-(source.Height(wx,wy-step)??h))/(2*step);
                var n=Vector3.Normalize(new Vector3(-dx,1,-dy)); // terrain convention: east, up, north
                n = sample.ExistingNormal is { } existing ? Vector3.Normalize(Vector3.Lerp(n,existing,Math.Min(1,strength))) : TerrainMaterials.Normal(n,sample.Detail,strength);
                normal.Pixels[o]=(byte)Math.Clamp(MathF.Round((n.X+1)*127.5f),0,255);normal.Pixels[o+1]=(byte)Math.Clamp(MathF.Round((n.Y+1)*127.5f),0,255);
                normal.Pixels[o+2]=(byte)Math.Clamp(MathF.Round((n.Z+1)*127.5f),0,255);normal.Pixels[o+3]=255;
            }
        }
        while (diffuse.Width > diffuseSize)
        {
            var d = TreeAtlasBuilder.Downsample(diffuse.Pixels, diffuse.Width, diffuse.Height, alphaWeighted: false);
            diffuse = new(d.Rgba, d.W, d.H);
        }
        while (normal.Width > normalSize)
        {
            var d = TreeAtlasBuilder.Downsample(normal.Pixels, normal.Width, normal.Height, alphaWeighted: false);
            for (int i = 0; i < d.Rgba.Length; i += 4) TextureImages.Normalize(d.Rgba, i);
            normal = new(d.Rgba, d.W, d.H);
        }
        return(diffuse,normal);
    }
}
