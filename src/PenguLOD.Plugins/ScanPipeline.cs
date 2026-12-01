using System.Diagnostics;
using PenguLOD.Core.Incremental;
using PenguLOD.Core.Lod;
using PenguLOD.Core.Paths;
using PenguLOD.Core.Pipeline;
using PenguLOD.Core.World;
using PenguLOD.Meshes;
using PenguLOD.Plugins.Authoring;
using System.Text.Json;

namespace PenguLOD.Plugins;

public sealed record ScanRequest(
    GameContextOptions Game,
    ScanOptions Scan,
    string? OutputFolder = null,          // used to diff against the last build's manifest
    string SettingsFingerprint = "default",
    IReadOnlyCollection<LodLevel>? Levels = null, // null = all levels the .lod file allows
    bool Generate = false,                         // also write the .bto files (needs OutputFolder)
    string? DynDolodFolder = null,                 // Optional primary resource folder (legacy setting name)
    LodPreset Preset = LodPreset.High,
    bool RemoveBuried = true,                      // drop LOD triangles buried under the terrain (reads LAND)
    bool RemoveUnderwater = true,                  // also drop triangles completely below the water surface of their cell, as DynDOLOD does (part of the same terrain read)
    bool GrassLod = true,                          // grass LOD in LOD4 from the grass cache (grass\*.cgid)
    float GrassDensity = 0.08f,                    // share of cached grass instances kept as LOD quads
    float GrassSize = 1f,                          // size multiplier for the kept quads (fewer, bigger tufts)
    bool WaterStandIns = false,                    // lit fake-water stand-ins for stream/creek/pond water-shader planes (grid objects), instead of black water beyond the loaded cells
    float GrassTop = GrassPatchBuilder.DefaultTop,       // grass LOD vertex-colour brightness at the top of a tuft (DynDOLOD GrassBrightnessTop)
    float GrassBottom = GrassPatchBuilder.DefaultBottom, // ... and at the roots (GrassBrightnessBottom)
    float TreeBrightness = 1f,                     // tree LOD billboard colour multiplier (DynDOLOD-style brightness)
    float ObjectBrightness = 1f,                   // object LOD colour multiplier (vertex colours; textures untouched)
    bool Seasons = false,                          // Seasons of Skyrim seasonal object and grass LOD (<block>.WIN.bto, …)
    bool ChildWorlds = true,                       // copy walled-city child worldspaces into the parent's LOD (DynDOLOD Configs)
    SkseDllChoice SkseDll = SkseDllChoice.Auto,    // which SKSE plugin build Generate puts in the output (None = installed separately)
    bool Underside = false,                        // terrain underside for volumetric lighting mods: <ws>_Underside.nif + PenguLOD.esp (ESL)
    int UndersideStep = UndersideMesher.DefaultStep, // LAND vertices per underside quad (smaller = finer and heavier)
    int EslRange = 0,                              // size of the ESL effects plugins: 0 auto (from the installed game), 2048, or 4096 (game 1.6.1130 or newer only)
    bool NativeEffects = false,                    // fires, candles, torches, lava and streams as real references too (second plugin, PenguLOD Effects.esp, ESL)
    bool NativeGridObjects = false,                // waterfalls, windmill fans and water wheels as real references in PenguLOD.esp (the engine animates them) instead of SKSE copies
    bool PbrLod = false,                           // object LOD textures that match PBR full models (TexGen pbr_lod twins, converted PBR albedo)
    float PbrLodBrightness = 1f,                   // multiplier on DynDOLOD's default PBR scale (0.65) for the converted copies
    int PbrLodSize = 512,                          // largest side of a converted copy
    bool LargeReferences = false,                  // list missing large references in PenguLOD.esm, for the engine's large reference grid
    bool LargeRefsEsl = true,                      // flag PenguLOD.esm as ESL (no plugin slot); off = a normal ESM that uses a slot
    bool Candles = false,                          // also load DynDOLOD's Candles rules (candle/lantern/sconce lights get Far LOD)
    bool FxGlow = false,                           // also load DynDOLOD's FXGlow rules (fire and light glow cards get Far LOD)
    string? CustomRulesFile = null,                // the user's own rule file: its rules come first (null = DynDOLOD's own files only)
    bool CleanOutput = true,                       // Generate empties the output folder first (only if it is PenguLOD's own, see OutputFolder), so old files never mix with new ones
    float IceInset = LodInset.DefaultIce,          // units glacier/ice LOD (LOD4, LOD8) is pulled inside its own surface, so the full model wins the z-fight where both are drawn (0 = off)
    bool MountainFit = true,                       // mountain LOD4/LOD8 vertices outside the full model are moved onto its surface (needs a mountain inset above 0)
    float MountainInset = 0f,                      // the same for mountain LOD (off by default)
    int SnowShaderMode = 0,                        // snow/ash LOD shader on full-texture shapes: 0 = HD at LOD4 only (DynDOLOD), 1 = plain at every level, 2 = HD at every level
    int SnowCover = 0,                             // vertex colour of snow/ash shapes: 0 = as the meshes carry it, 1 = full alpha, 2 = full alpha + lighter colour
    float ObjectInset = 0f,                        // the same for every other object (building, wall, rock) in LOD4/LOD8, so the loaded full model is the nearer surface in the swap ring (off by default)
    bool OpaqueAlpha = true,                       // shapes without an alpha property use opaque copies of textures whose alpha channel isn't opacity (ship hulls), so the LOD shader doesn't cut holes
    bool DetailedShips = true,                     // whole ships are drawn from simplified copies of their real models at LOD4 and LOD8 instead of the very coarse stock LOD meshes
    bool AnimatedShips = true,                     // with Animated Ships in the load order, its sailing ships are drawn beyond the loaded cells (real references in PenguLOD.esp; needs native grid objects)
    bool CsGrassLod = true,
    bool CsGrassOnly = false,                      // with Community Shaders' Grass Optimizations installed, leave grass out of the LOD4 blocks: its LOD meshes and the game's grass distance stand in for it
    int MapObjectLevel = -2,
    PenguLOD.Core.Occlusion.OcclusionSettings? Occlusion = null,   // work out the occlusion data (Occlusion.esp) ourselves, with these settings (null = off)
    string? OcclusionFolder = null,
    string? GeneratedTextureFolder = null,
    string? GeneratedGrassFolder = null,
    string? GeneratedTerrainFolder = null, bool ObjectAtlas = false, int AtlasCellSize = 256,
    AutomaticObjectSettings? AutomaticObjects = null, IReadOnlyList<string>? ResourcePacks = null,
    bool OptimizeObjectTextures = false, int ObjectTextureSize = 1024,
    bool SeasonsStrict = false,                    // stop on an unresolved season swap instead of skipping and reporting it
    // With Seasons: the seasons to generate, as SeasonSwaps.SelectionText writes them ("WIN" or "WIN,SUM"); null = all four.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? OnlySeasons = null,
    int AtlasPageSize = ObjectAtlasStage.PageSize,
    int GrassMaxLevel = 4,
    int GrassTiers = 1,
    bool AdaptiveQuality = false);

public sealed record ScanSummary(
    ScanStats Stats,
    int ArchivesIndexed,
    int ArchivedFiles,
    TimeSpan IndexTime,
    TimeSpan BucketAndHashTime,
    IReadOnlyDictionary<string, LodSettings> Grids,
    IReadOnlyDictionary<QuadKey, IReadOnlyList<LodReference>> Quads,
    IReadOnlyDictionary<QuadKey, string> QuadHashes,
    BuildPlan Plan,
    long SkippedOutsideGrid,
    int PluginsLoaded,
    IReadOnlyList<string> MissingPlugins,
    IReadOnlyList<string> Warnings,
    GenerateStats? Generation = null,
    int StaleFilesDeleted = 0,
    int TreeReferences = 0,
    IReadOnlyDictionary<string, long>? MissingBillboards = null,
    TreeGenerateStats? Trees = null,
    int GrassCells = 0,
    IReadOnlyDictionary<string, long>? MissingGrassBillboards = null,
    IReadOnlySet<string>? SkippedByTexGen = null,
    int DynamicRefs = 0,
    Tree3DStats? Tree3D = null,
    BaseObjectSwapReport? BaseObjectSwaps = null,
    IReadOnlyList<AutomaticObjectLevel>? AutomaticObjects = null, ResourceDiscoveryReport? Resources = null);

/// <summary>
/// Load order → asset index → reference scan → quad buckets → hashes → build plan,
/// and (when <see cref="ScanRequest.Generate"/> is set) writing the changed .bto files.
/// Shared by the CLI and the WPF app so both behave identically.
/// </summary>
public static class ScanPipeline
{
    /// <summary>
    /// Whether PenguLOD's own grass goes into the LOD4 blocks: grass LOD is on, and it is not left to Community Shaders' Grass
    /// Optimizations (its LOD meshes are made and <see cref="ScanRequest.CsGrassOnly"/> is on).
    /// </summary>
    internal static bool GrassInBlocks(bool grassLod, bool csGrassMeshes, bool csGrassOnly) => grassLod && !(csGrassMeshes && csGrassOnly);

    /// <summary>
    /// ESL size for the plugins PenguLOD splits (the effects plugins): game 1.6.1130 and newer read 4,096 FormIDs per ESL, older ones 2,048,
    /// and a plugin made for the larger range does not load on an older game. Auto reads the installed game's version and falls back to 2,048.
    /// </summary>
    internal static bool ResolveLargeEsl(int choice, string dataFolder, IProgress<string>? progress, IReadOnlyList<string>? gameRootFolders = null)
    {
        if (choice == 2048) return false;
        if (choice == 4096)
        {
            progress?.Report("ESL size: 4,096 records per plugin (your choice; needs game 1.6.1130 or newer).");
            return true;
        }
        var v = SksePluginInstaller.GameVersion(dataFolder, gameRootFolders);
        bool large = v is not null && v >= new Version(1, 6, 1130, 0);
        progress?.Report(v is null
            ? "ESL size: 2,048 records per plugin (the game version could not be read; pick 4,096 yourself if you run 1.6.1130 or newer)."
            : $"ESL size: {(large ? "4,096" : "2,048")} records per plugin (game {v}{(large ? "" : ", older than 1.6.1130")}).");
        return large;
    }

    public static ScanSummary Run(ScanRequest req, IProgress<string>? progress = null, CancellationToken ct = default, StagedOutput? staged = null)
    {
        ct.ThrowIfCancellationRequested();
        ResourceCatalog.ValidateFolders(req.DynDolodFolder, req.ResourcePacks, req.OutputFolder);
        req.Scan.Tree3D?.Validate();
        req.AutomaticObjects?.Validate();
        SeasonSwaps.Selection(req.OnlySeasons);
        // Checked before the scan so a bad value does not waste a full run. Only generation with the option uses them.
        if (req.Generate && req.ObjectAtlas && (req.AtlasCellSize is < 64 or > 512 || (req.AtlasCellSize & (req.AtlasCellSize - 1)) != 0))
            throw new ArgumentException("Atlas cell size must be a power of two from 64 to 512.");
        if (req.Generate && req.ObjectAtlas && (req.AtlasPageSize is < 512 or > 8192 || (req.AtlasPageSize & (req.AtlasPageSize - 1)) != 0 || req.AtlasPageSize < req.AtlasCellSize))
            throw new ArgumentException("Atlas page size must be a power of two from 512 to 8192 and at least the cell size.");
        if (req.GrassMaxLevel is not (4 or 8 or 16))
            throw new ArgumentException("Grass maximum LOD level must be 4, 8 or 16.");
        if (req.GrassTiers is not (1 or PenguLOD.Core.Lod.LodLayers.GrassTiers))
            throw new ArgumentException("Grass runtime tiers must be 1 or 4.");
        if (req.Generate && req.OptimizeObjectTextures && (req.ObjectTextureSize is < 128 or > 4096 || (req.ObjectTextureSize & (req.ObjectTextureSize - 1)) != 0))
            throw new ArgumentException("Object texture size must be a power of two from 128 to 4096.");
        if (req.AutomaticObjects is { Enabled: true })
            req = req with { SettingsFingerprint = req.SettingsFingerprint + "|automatic-objects1:" + JsonSerializer.Serialize(req.AutomaticObjects) };
        if (req.Generate && string.IsNullOrWhiteSpace(req.OutputFolder))
            throw new ArgumentException("Choose an output folder before generating LOD.");
        if (req.Generate) GenerationDestination.Validate(req.Game, req.OutputFolder!);
        if (req.OutputFolder is { } output && File.Exists(Path.Combine(output, TextureGenerationManifest.FileName)))
            throw new ArgumentException("LOD output must be separate from texture generation output.");
        if (req.OutputFolder is { } grassOutput && File.Exists(Path.Combine(grassOutput, GrassGenerationManifest.FileName)))
            throw new ArgumentException("LOD output must be separate from grass cache output.");
        if (req.GeneratedGrassFolder is { } grassFolder)
        {
            if (req.OutputFolder is { } lod && (HostPath.IsWithin(lod, grassFolder) || HostPath.IsWithin(grassFolder, lod)))
                throw new ArgumentException("LOD and grass output folders must be separate and cannot contain each other.");
            progress?.Report("Reading generated grass cache manifest...");
            var manifest = GrassGenerationManifest.Read(grassFolder, requireFull: true)!;
            // Reject stale runtime FormIDs before expensive file reads or any output cleanup.
            progress?.Report("Checking the grass cache against the selected load order...");
            using var grassGame = GameContext.Open(req.Game with { ExcludeFolder = req.OutputFolder }, progress);
            manifest.ValidateLoadOrder(grassGame);
            manifest.Verify(grassFolder, progress, ct);
            req = req with { SettingsFingerprint = req.SettingsFingerprint + "|grass:" + manifest.Fingerprint };
        }
        if (req.GeneratedTextureFolder is { } textures)
        {
            if (req.OutputFolder is { } lod && (HostPath.IsWithin(lod, textures) || HostPath.IsWithin(textures, lod)))
                throw new ArgumentException("LOD and texture output folders must be separate and cannot contain each other.");
            progress?.Report("Reading generated texture manifest...");
            var manifest = TextureGenerationManifest.Read(textures, requireComplete: true)!;
            manifest.Verify(textures, progress, ct);
            req = req with { SettingsFingerprint = req.SettingsFingerprint + "|textures:" + manifest.Fingerprint };
        }


        if (req.GeneratedTerrainFolder is { } terrain)
        {
            if (req.OutputFolder is { } lod && (HostPath.IsWithin(lod, terrain) || HostPath.IsWithin(terrain, lod)))
                throw new ArgumentException("LOD and terrain output folders must be separate.");
            var manifest = TerrainGeneration.ReadManifest(terrain);
            manifest.Verify(terrain, progress, ct);
            req = req with { SettingsFingerprint = req.SettingsFingerprint + "|terrain:" + manifest.Digest };
        }
        if (req.OutputFolder is { } terrainOutput && File.Exists(Path.Combine(terrainOutput, TerrainGeneration.ManifestName)))
            throw new ArgumentException("LOD output must be separate from terrain output.");

        // The output folder is made and, unless told not to, emptied before the log is opened in it.
        var prepared = req.Generate ? OutputFolder.Prepare(req.OutputFolder!, req.CleanOutput) : null;

        if (req.Generate)
        {
            var identity = Path.Combine(req.OutputFolder!, "SKSE", "Plugins", "PenguLOD", "PenguLOD.runtime.json");
            Directory.CreateDirectory(Path.GetDirectoryName(identity)!);
            File.WriteAllText(identity, System.Text.Json.JsonSerializer.Serialize(new { Product = "PenguLOD", Version = PenguLOD.Core.ProductInfo.Version, Protocol = 1 }));
        }
        // Every run is also logged to <output>\PenguLOD.log (Generate only, so a Scan never touches the output folder).
        using var log = new FileLogProgress(req.Generate ? Path.Combine(req.OutputFolder!, "PenguLOD.log") : null, progress,
            $"PenguLOD {typeof(ScanPipeline).Assembly.GetName().Version?.ToString(3)} generate");
        if (prepared is not null)
        {
            if (prepared.Created) log.Report($"Output folder created: {req.OutputFolder}");
            if (prepared.Cleared && prepared.Deleted > 0) log.Report($"Output folder cleared ({prepared.Deleted:N0} old files removed), so nothing stale is left: {req.OutputFolder}");
            if (prepared.Warning is not null) log.Report("WARNING: " + prepared.Warning);
        }
        try
        {
            return RunLogged(req, log, ct, staged);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.Report("ERROR: " + ex);
            throw;
        }
    }

    private static ScanSummary RunLogged(ScanRequest req, IProgress<string>? progress, CancellationToken ct, StagedOutput? staged)
    {
        var onlySeasons = SeasonSwaps.Selection(req.OnlySeasons);
        using var preparationTiming = WorkTiming.Measure("preparation");

        // The same checks the app asks about before it starts; a command-line run (or one the user went ahead with) gets them in the log.
        if (req.Generate)
            foreach (var issue in Preflight.Check(req.Game, req.OutputFolder).Where(i => i.Code == Preflight.OutputModEnabled)) // the DynDOLOD one is reported below
                progress?.Report("WARNING: " + issue.Message);

        progress?.Report("Opening load order...");
        var gameOptions = req.OutputFolder is null ? req.Game : req.Game with { ExcludeFolder = req.OutputFolder };
        using var game = GameContext.Open(gameOptions, progress);
        progress?.Report($"Source: {game.SourceDescription}  ({game.PluginsLoaded:N0} of {game.PluginsListed:N0} plugins loaded)");
        var warnings = new List<string>(game.Warnings);
        // PenguLOD replaces DynDOLOD. Generating with DynDOLOD's output enabled doubles the dynamic objects (its references stand on the
        // same places as the vanilla ones) and makes PenguLOD pick up DynDOLOD's own LOD meshes; run it with that output disabled.
        var ddPlugins = game.LoadOrder.ListedOrder.Where(l => l.ModKey.FileName.String.StartsWith("DynDOLOD", StringComparison.OrdinalIgnoreCase)
                                                            && (l.ModKey.FileName.String.EndsWith(".esm", StringComparison.OrdinalIgnoreCase) || l.ModKey.FileName.String.EndsWith(".esp", StringComparison.OrdinalIgnoreCase)))
            .Select(l => l.ModKey.FileName.String).ToList();
        foreach (var w in game.Warnings) progress?.Report("WARNING: " + w);
        if (ddPlugins.Count > 0)
        {
            var dd = $"{string.Join(", ", ddPlugins)} {(ddPlugins.Count == 1 ? "is" : "are")} enabled. PenguLOD replaces DynDOLOD: its output doubles the dynamic objects and its LOD meshes get picked up. Disable DynDOLOD's output mod and plugins before generating.";
            warnings.Add(dd);
            progress?.Report("WARNING: " + dd);
        }

        progress?.Report("Indexing BSAs (meshes, LOD settings, DynDOLOD rules, tree billboards)...");
        var assets = game.BuildAssets(
            p => p.Equals(CsGrassLodStage.FeatureIni, StringComparison.OrdinalIgnoreCase) || p.StartsWith("meshes\\", StringComparison.Ordinal) || p.StartsWith("lodsettings\\", StringComparison.Ordinal)
                 || p.StartsWith("dyndolod\\", StringComparison.Ordinal) || p.StartsWith("textures\\terrain\\lodgen\\", StringComparison.Ordinal)
                 || p.StartsWith("grass\\", StringComparison.Ordinal) || p.StartsWith("seasons\\", StringComparison.Ordinal)
                 || p.StartsWith("pbrjsons\\", StringComparison.Ordinal)
                 || p.StartsWith("textures\\", StringComparison.Ordinal)); // grass model textures (rendered grass billboards), the textures 3D tree LOD models need, and so the texture audit can tell a BSA texture from a missing one
        progress?.Report($"Indexed {assets.ArchivedFileCount:N0} files from {assets.ArchiveCount} archives in {assets.IndexTime.TotalSeconds:F1}s");
        if (req.GeneratedTerrainFolder is { } terrainFolder)
            assets.SetOverrides(terrainFolder, TerrainGeneration.ReadManifest(terrainFolder).Files.Keys.Select(p => p.Replace('/', '\\')), ct: ct);
        if (req.GeneratedTextureFolder is { } textures)
        {
            progress?.Report("Indexing generated textures...");
            TextureGenerationManifest.Read(textures, requireComplete: true)!.Attach(assets, textures, ct);
            progress?.Report("Using generated textures from " + textures);
        }
        if (req.GeneratedGrassFolder is { } grassFolder)
        {
            progress?.Report("Indexing generated grass cache files...");
            GrassGenerationManifest.Read(grassFolder, requireFull: true)!.Attach(assets, grassFolder, game, ct);
            progress?.Report("Using generated grass cache from " + grassFolder);
        }
        if (req.Scan.TreeLod && req.Scan.RenderTreeBillboards) assets.FallbackRoot = TreeBillboardSynth.CacheRoot;   // tree billboards PenguLOD draws itself: read last, so a real TexGen one wins
        foreach (var skipped in assets.SkippedArchives)
            Warn($"An archive could not be read and was skipped; its files are not used, everything else is ({skipped}).");
        if (assets.ArchiveCount == 0)
            Warn("No BSA archives were found. Vanilla LOD meshes and LOD settings live in BSAs, so check the Data folder / MO2 instance path.");

        // Named LOD meshes plus compatible rules from resource folders and the enabled Data view.
        var lodIndex = LodMeshIndex.Build(assets.EnumeratePaths("meshes\\").Where(p => p.Contains("_lod", StringComparison.Ordinal)));
        var resources = ResourceCatalog.Load(game, assets, req.DynDolodFolder, req.ResourcePacks, ct);
        var dataRuleFiles = resources.TextFiles("rules");
        progress?.Report($"Resources: {resources.Report.Rules} rules, {resources.Report.Configs} configurations, {resources.Report.RenderModels} render models; {resources.Report.Files.Count(f => f.Overridden.Count > 0)} file overrides. See resources in the scan report.");
        var plugins = game.LoadOrder.ListedOrder.Where(l => l.Mod is not null).Select(l => l.ModKey.ToString()).ToList();
        bool animatedShips = req.AnimatedShips && req.NativeGridObjects && req.Scan.GridObjects && plugins.Any(p => p.StartsWith("AnimatedShips", StringComparison.OrdinalIgnoreCase));
        var ruleOptions = new LodRuleOptions(req.Candles, req.FxGlow, string.IsNullOrWhiteSpace(req.CustomRulesFile) ? null : req.CustomRulesFile, animatedShips);
        if (ruleOptions.CustomFile is not null && !File.Exists(ruleOptions.CustomFile))
            throw new FileNotFoundException($"The custom LOD rules file was not found: {ruleOptions.CustomFile}. Untick \"Use custom rules\" or pick the file again.", ruleOptions.CustomFile);
        string presetKey = req.Preset.ToString().ToLowerInvariant();
        var optionalRuleFiles = new List<string>();
        if (req.Candles) optionalRuleFiles.AddRange(["DynDOLOD_SSE_candles_all.ini", $"DynDOLOD_SSE_candles_{presetKey}.ini"]);
        if (req.FxGlow) optionalRuleFiles.Add($"DynDOLOD_SSE_fxglow_{presetKey}.ini");
        foreach (string file in optionalRuleFiles)
            if (!dataRuleFiles.ContainsKey(file)) Warn($"Optional rules were requested but {file} was not found. Add a resource pack supplying it.");
        var rules = LodRules.Load(null, dataRuleFiles, plugins, req.Preset, "SSE", ruleOptions);
        // A mod's rule file is only read when it is named for a plugin; one named after the mod (spaces, no .esp key) never is.
        var unreadable = dataRuleFiles.Keys.Where(n => n.StartsWith("DynDOLOD_", StringComparison.OrdinalIgnoreCase) && !LodRules.IsReadableRuleFileName(n))
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        if (unreadable.Count > 0)
            progress?.Report($"WARNING: {unreadable.Count} resource rule file(s) are named for no plugin, so their rules are never used: {string.Join(", ", unreadable)}. "
                             + "Rename each to DynDOLOD_SSE_<plugin key>.ini for the plugin that places the models (TMDDirtRoads.esp -> DynDOLOD_SSE_tmddirtroadsesp.ini).");
        if (resources.Text(@"configs\DynDOLOD_SSE_mod_world_ignore.txt") is { } worldIgnore) rules.AddModWorldIgnore(worldIgnore);
        progress?.Report($"LOD meshes by name: {lodIndex.Count:N0} objects; rules: {rules.Count:N0} from {rules.Files.Count} files ({req.Preset} preset{(ruleOptions.Candles ? " + Candles" : "")}{(ruleOptions.FxGlow ? " + FXGlow" : "")}{(ruleOptions.CustomFile is null ? "" : " + custom rules")})");
        var meshLookup = resources.Text(@"configs\DynDOLOD_SSE_mesh_lookup.txt") is { } lookupText ? LodMeshResolver.ParseMeshLookup(lookupText) : null;
        var ships = req.DetailedShips ? new ShipLodSource(assets) : null;
        int mapObjectLevel = req.MapObjectLevel;
        if (mapObjectLevel == -2)
        {
            var mapMod = plugins.FirstOrDefault(p => p.Contains("clear map", StringComparison.OrdinalIgnoreCase) || p.Contains("aclearmap", StringComparison.OrdinalIgnoreCase));
            mapObjectLevel = mapMod is not null ? 0 : -1;
            if (mapMod is not null) progress?.Report($"{mapMod} is in the load order: its map uses object LOD level 32, so objects get their most detailed LOD mesh at LOD32 (set Map objects to \"From rules\" to leave LOD32 to the rules).");
        }
        if (mapObjectLevel >= 0) progress?.Report($"LOD32 (world map): objects without a LOD32 rule use their level {mapObjectLevel} LOD mesh.");
        var automaticObjects = req.AutomaticObjects is { Enabled: true } objectSettings ? new AutomaticObjectLod(assets, objectSettings, progress: progress, ct: ct) : null;
        var resolver = new LodMeshResolver(lodIndex, rules, assets.Exists, meshLookup) { MapObjectLevel = mapObjectLevel,
            ModelUpgrade = ships is null ? null : ships.Upgrade, ModelFallback = ships is null ? null : ships.Fallback,
            MissingLevel = automaticObjects is null ? null : automaticObjects.Resolve };

        // Walled cities: DynDOLOD's child world configs say which child worldspaces are copied into the parent's LOD.
        var childCopies = ChildWorldCopies.None;
        if (req.ChildWorlds || req.Scan.ParentCopies)
        {
            var configs = resources.TextFiles("configs");
            childCopies = ChildWorldCopies.FromFiles(configs, plugins, req.Preset);
            if (req.Scan.ParentCopies && !configs.Keys.Any(n => n.StartsWith("DynDOLOD_SSE_childworld_", StringComparison.OrdinalIgnoreCase)))
                Warn("Parent > Child copies were requested but no child-world configurations were found. Add a resource pack supplying them.");
            if (!req.ChildWorlds) childCopies = childCopies.WithoutChildCopies();
            if (childCopies.Worlds.Count > 0)
                progress?.Report($"Child worldspaces copied into their parent's LOD: {string.Join(", ", childCopies.Worlds.Select(w => $"{w.Child} -> {w.Parent}"))}");
        }
        var objectSwaps = req.Seasons
            ? SeasonalAssets.Read(game, assets, SeasonSwaps.ObjectSections, req.SeasonsStrict, Warn, onlySeasons)
            : new Dictionary<string, Dictionary<Mutagen.Bethesda.Plugins.FormKey, Mutagen.Bethesda.Plugins.FormKey>>();
        var scanner = new MutagenReferenceScanner(game, assets, resolver, childCopies)
        {
            SeasonalBases = objectSwaps.Values.SelectMany(swaps => swaps.Where(p => p.Key != p.Value))
                .Select(p => p.Key.ToString()).ToHashSet(StringComparer.OrdinalIgnoreCase)
        };
        // The PBR option also picks the PBR-patched waterfall models (Community Shaders only), when the load order has them.
        var scan = scanner.Scan(req.Scan, progress, ct);
        if (scanner.BaseObjectSwaps is { ConfigFiles: > 0 } bos)
        {
            if (!bos.RuntimeInstalled)
                Warn($"Base Object Swapper: {bos.ConfigFiles:N0} swap files found, but po3_BaseObjectSwapper.dll is absent from the selected Data view; no runtime removals applied.");
            if (bos.Diagnostics.Count > 0)
                Warn($"Base Object Swapper: {bos.Diagnostics.Count:N0} entries could not be applied to static LOD (chance-based, multi-target, unresolved or unsupported overrides). See baseObjectSwaps.Diagnostics in the scan report.");
        }
        if (scan.Grids.Count == 0)
            Warn(req.Scan.Worldspaces is { Count: > 0 } ws
                ? $"None of the requested worldspaces ({string.Join(", ", ws)}) has a LODSettings\\<name>.lod file in loose files or BSAs."
                : "No worldspace has a LODSettings\\<name>.lod file in loose files or BSAs.");
        // Debugging aid: PENGULOD_DEBUG_PARENT_COPIES=<file> dumps the Parent > Child candidates as a table (source reference, child world, base, cell).
        if (scan.ParentCopies is { } dumpCopies && Environment.GetEnvironmentVariable("PENGULOD_DEBUG_PARENT_COPIES") is { Length: > 0 } dumpPath)
            File.WriteAllLines(dumpPath, dumpCopies.Select(c => string.Join('	', c.ChildWorldspace, c.SourcePlugin, c.SourceLocalId.ToString("X6"), c.BaseEditorId, c.Model, c.CellX, c.CellY, c.ChildCellExists ? 1 : 0, c.HasAlternateTextures ? 1 : 0)));
        if (scan.ParentCopyStats?.Regions is { } dumpRegions && Environment.GetEnvironmentVariable("PENGULOD_DEBUG_PARENT_COPIES") is { Length: > 0 } cellsPath)
            File.WriteAllLines(cellsPath + ".cells", dumpRegions.SelectMany(r => r.ChildCells.Select(c => $"{r.ChildWorldspace}	{c.X}	{c.Y}")));
        progress?.Report($"Scan: {scan.Stats.LodReferencesFound:N0} LOD refs from {scan.Stats.PlacedObjectsVisited:N0} refs in {scan.Stats.Elapsed.TotalSeconds:F1}s");

        bool hasExistingHeightmaps = req.Generate && scan.Grids.Keys.Any(ws =>
            assets.EnumeratePaths($"textures\\terrain\\{ws.ToLowerInvariant()}\\").Any(p => p.Contains(".terrain.heightmap.", StringComparison.OrdinalIgnoreCase)));
        TerrainReader.Result? terrain = null;
        if ((req.RemoveBuried || req.RemoveUnderwater || req.Generate && (req.Underside || req.Occlusion is not null || hasExistingHeightmaps)) && scan.Grids.Count > 0)
        {
            progress?.Report("Reading terrain heights (LAND)...");
            terrain = TerrainReader.Read(game, scan.Grids.Keys.ToList(), ct);
            progress?.Report($"Terrain: {terrain.Heights.CellCount:N0} cells in {terrain.Elapsed.TotalSeconds:F1}s");
        }
        // Only the buried-triangle test (and the block hashes it feeds) depends on RemoveBuried; the underside reads the same heights.
        var cullTerrain = req.RemoveBuried || req.RemoveUnderwater ? terrain : null;

        GrassLodSource? grass = null;
        IReadOnlyList<LodReference> allRefs = scan.References;
        bool csGrassMeshes = req.CsGrassLod && CsGrassLodStage.FeaturePresent(assets);
        bool grassInBlocks = GrassInBlocks(req.GrassLod, csGrassMeshes, req.CsGrassOnly);
        if (req.GrassLod && !grassInBlocks)
            progress?.Report("Grass LOD: left out of the blocks, because Community Shaders' Grass Optimizations is installed and \"Leave grass to Grass Optimizations\" is on. "
                             + "Beyond the game's grass distance there is no grass. The feature's LOD meshes are used only when its mesh LOD setting is on in the Community Shaders menu.");
        if (grassInBlocks && scan.Grids.Count > 0 && (req.Levels is not { Count: > 0 } || req.Levels.Any(l => (int)l <= req.GrassMaxLevel)))
        {
            int effectiveGrassTiers = req.AdaptiveQuality || AdaptiveEnabledInIni(assets, req.OutputFolder)
                ? PenguLOD.Core.Lod.LodLayers.GrassTiers : req.GrassTiers;
            grass = new GrassLodSource(game, assets, req.GrassDensity, req.GrassSize, req.Generate ? req.OutputFolder : null, req.GrassTop, req.GrassBottom, req.GrassMaxLevel, effectiveGrassTiers);
            var grassRefs = grass.Discover(scan.Grids, req.Seasons, onlySeasons);
            if (req.Generate && grassRefs.Count > 0)
            {
                progress?.Report("Grass LOD: packing the grass billboards into one atlas...");
                grass.PrepareAtlas(progress);
            }
            progress?.Report($"Grass cache: {grassRefs.Count:N0} cells with cached grass");
            if (grassRefs.Count == 0)
                Warn("Grass LOD is on, but no grass cache (grass\\<worldspace>x…y….cgid) was found. Generate one with NGIO or FasterNGIO.");
            allRefs = [.. scan.References, .. grassRefs];
        }

        // Validate and prepare grass inputs before the potentially long occlusion pass.
        if (req.Generate && req.Occlusion is not null && terrain is not null && (req.OcclusionFolder ?? req.OutputFolder) is { } occlusionFolder)
        {
            // "DynDOLOD" takes the modes of each worldspace from DynDOLOD's own settings file when the resource folder has one.
            string? dynDolodIni = null;
            if (req.DynDolodFolder is { } dynDolod && Directory.Exists(dynDolod))
                try { dynDolodIni = GamePath.ResolveExisting(ResourceCatalog.FindRoot(dynDolod), "DynDOLOD_SSE.ini"); }
                catch (DirectoryNotFoundException) { }
            var occ = OcclusionStage.Run(game, terrain.Heights, scan.Grids, scan.References, scan.Trees, assets, occlusionFolder, req.Occlusion, progress, Warn, ct,
                scanner.OutdoorBases, PenguLOD.Core.Occlusion.OcclusionWorldRules.For(req.Occlusion.Mode, dynDolodIni));
            if (occ.Path is not null)
                progress?.Report($"Occlusion.esp: {occ.Cells:N0} cells of {occ.Worldspaces} worldspace(s) in {occ.Elapsed.TotalSeconds:F0}s (clearance {req.Occlusion.Clearance:0}), written to {occlusionFolder}. Load last in this order: {string.Join(", ", occ.Files!.Select(Path.GetFileName))}.");
            if (occ.Skipped.Count > 0) progress?.Report($"Occlusion: left out (too small, switched off, no landscape or no cell the mode takes): {string.Join(", ", occ.Skipped)}");
        }
        // Trees that go into object LOD instead of the billboard tree LOD files:
        //  - 3D tree LOD (opt-in): trees with a 3D model (DynDOLOD's passthru_lod.nif): the model at LOD4 (and LOD8), cards beyond.
        //  - Trees from light (ESL) plugins: the engine never hides their .btt tree LOD, so they become billboard
        //    cards instead, which hide per cell like any other object LOD.
        TreeCardSource? cards = null;
        Tree3DSource? tree3d = null;
        Tree3DStats? tree3dStats = null;
        // A custom worldspace (Bruma) ships its own pre-generated tree LOD. When most of its trees have no TexGen billboard (TexGen has not seen its
        // plugins), ours would be a partial copy that empties the mod's complete one: leave that worldspace's tree LOD as the mod made it.
        var keepTreeWorlds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Trees TexGen listed but gave no billboard were skipped on purpose (small plants; DynDOLOD gives them no LOD either): they are not a gap
        // and must not count towards "this worldspace's trees are mostly missing".
        var texGenListed = ReadTexGenLists(assets);
        if (scan.TooSmallTreeKeys is { Count: > 0 } tooSmall) texGenListed.UnionWith(tooSmall);   // small plants the renderer left out count like those TexGen skipped
        var realMissingByWs = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        long realMissingTotal = 0;
        if (scan.MissingBillboardsByWorldType is { } byType)
            foreach (var (k, n) in byType)
            {
                int bar = k.IndexOf('|');
                if (bar < 0 || texGenListed.Contains(TexGenKey(k[(bar + 1)..]))) continue;
                realMissingByWs[k[..bar]] = realMissingByWs.GetValueOrDefault(k[..bar]) + n;
                realMissingTotal += n;
            }
        else
        {
            foreach (var (ws, n) in scan.MissingBillboardsByWorld ?? new Dictionary<string, long>()) realMissingByWs[ws] = n;
            realMissingTotal = scan.MissingBillboards?.Values.Sum() ?? 0;
        }
        if (req.Scan.TreeLod && scan.MissingBillboardsByWorld is { Count: > 0 } && scan.Trees is not null)
        {
            var foundByWs = scan.Trees.GroupBy(t => t.Worldspace, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => (long)g.Count(), StringComparer.OrdinalIgnoreCase);
            foreach (var (ws, missing) in realMissingByWs.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
            {
                long found = foundByWs.GetValueOrDefault(ws);
                if (missing < 500 || found >= 0.8 * (found + missing)) continue;
                bool shipsOwn = assets.EnumeratePaths(GamePath.Join("meshes", "terrain", ws, "trees") + "\\").Any(p => p.EndsWith(".btt", StringComparison.OrdinalIgnoreCase));
                if (!shipsOwn) continue;   // nothing of the mod's to keep: ours is all there would be
                keepTreeWorlds.Add(ws);
                Warn($"Tree LOD for {ws} not written: {missing:N0} of {found + missing:N0} of its trees have no TexGen billboard, so the tree LOD that is already installed for it is kept as it is "
                     + "(ours would cover only part of the trees). Run TexGen with the current load order to let PenguLOD make it.");
            }
        }
        var sceneTrees = keepTreeWorlds.Count == 0 ? scan.Trees : scan.Trees?.Where(t => !keepTreeWorlds.Contains(t.Worldspace)).ToList();
        IReadOnlyList<TreeReference>? bttTrees = sceneTrees;
        var objectLodWorlds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Tree billboards come from TexGen's output, named after each tree's model. When most trees have none (a tree mod added or changed after TexGen ran),
        // writing tree LOD would leave the distance bare: our few trees, and the vanilla tree LOD emptied to make room for them. Keep the vanilla tree LOD instead.
        long keptMissing = keepTreeWorlds.Sum(ws => realMissingByWs.GetValueOrDefault(ws));
        long treesFound = sceneTrees?.Count ?? 0, treesMissing = realMissingTotal - keptMissing;
        bool treeLodUnusable = req.Scan.TreeLod && treesMissing >= 1000 && treesFound < 0.25 * (treesFound + treesMissing);
        if (treeLodUnusable)
        {
            bttTrees = null;
            var examples = new List<string>();
            foreach (var kv in scan.MissingBillboards!.OrderByDescending(k => k.Value))
            {
                if (StaleTexGenBillboard(assets, kv.Key) is { } hint) { examples.Add(hint); if (examples.Count == 3) break; }
            }
            Warn($"Tree LOD not written: {treesMissing:N0} of {treesFound + treesMissing:N0} trees have no TexGen billboard, so the vanilla tree LOD is left as it is (writing ours would leave the distance without trees). "
                 + "Re-run TexGen with the current load order" + (examples.Count > 0 ? "; for example " + string.Join("; ", examples) : "") + ".");
            progress?.Report("Tree types without a billboard, most placed first: "
                             + string.Join(", ", scan.MissingBillboards!.OrderByDescending(k => k.Value).Take(8).Select(kv => $"{kv.Key} ({kv.Value:N0})")));
        }
        if (req.Scan.TreeLod && !treeLodUnusable && sceneTrees is { Count: > 0 } allTrees)
        {
            var in3d = new HashSet<TreeReference>(ReferenceEqualityComparer.Instance);
            var t3 = req.Scan.Tree3D ?? Tree3DSettings.Off;
            if (t3.Enabled)
            {
                tree3d = new Tree3DSource(assets, req.TreeBrightness, t3);
                var withModel = allTrees.Where(t => t.Model3D is not null).ToList();
                var reasons = new System.Collections.Concurrent.ConcurrentDictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
                string ModelKey(TreeReference t) => t.Model3D + "|" + t.MaterialVariant?.Id + "|" + t.Model3DGenerated;
                Parallel.ForEach(withModel.DistinctBy(ModelKey), RunLimits.Parallel(ct),
                    t => reasons[ModelKey(t)] = tree3d.Validate(t.Model3D!, t.MaterialVariant, t.Model3DGenerated));
                var t3Warnings = new List<string>();
                var skippedTypes = reasons.Where(kv => kv.Value is not null).OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase).ToList();
                long skippedTrees = 0;
                foreach (var t in withModel)
                {
                    if (reasons[ModelKey(t)] is not null) { skippedTrees++; continue; }
                    in3d.Add(t);
                }
                if (skippedTypes.Count > 0)
                {
                    var missingTex = skippedTypes.Count(kv => kv.Value!.StartsWith("missing texture", StringComparison.Ordinal));
                    var first = skippedTypes.First();
                    Warn($"3D tree LOD: {skippedTypes.Count} models ({skippedTrees:N0} trees) can't be used and keep billboard tree LOD"
                         + (missingTex > 0 ? $"; {missingTex} are missing textures (trunk billboards are made by TexGen from the model's _trunk.nif in DynDOLOD\\Render; run TexGen with it)" : "")
                         + $". First: {Path.GetFileName(first.Key)}: {first.Value}.");
                }
                int byName = in3d.Where(t => t.Model3DByName).Select(ModelKey).Distinct(StringComparer.OrdinalIgnoreCase).Count();
                int types = in3d.Select(ModelKey).Distinct(StringComparer.OrdinalIgnoreCase).Count();
                int nameOnly = scanner.Tree3DNameOnlyAvailable;
                var coverage = tree3d.Report(in3d, t3);
                long t3Tris = coverage.Sum(r => r.PlacedTriangles);
                double t3Mb = coverage.Sum(r => r.ApproxMegabytes);
                int nativeTypes = in3d.Where(t => t.Model3DGenerated).Select(ModelKey).Distinct(StringComparer.OrdinalIgnoreCase).Count();
                int near3d = in3d.Count(t => tree3d.Select(t.Model3D!, 4, t.Model3DGenerated, t.MaterialVariant).MeshPath is not null);
                foreach (var fallback in coverage.Where(r => r.Fallback is not null))
                {
                    string message = $"{fallback.Model} LOD{fallback.Level}: {fallback.Fallback}";
                    t3Warnings.Add(message); progress?.Report("3D tree fallback: " + message);
                }
                tree3dStats = new Tree3DStats(near3d, types, types - byName - nativeTypes, byName, skippedTypes.Count, skippedTrees, nameOnly, t3Warnings,
                    t3Tris, t3Mb, coverage, nativeTypes, allTrees.Count);
                progress?.Report($"3D tree LOD: {near3d:N0} of {allTrees.Count:N0} trees use near 3D geometry; {nativeTypes} types use native source reduction.");
                if (scanner.Tree3DPatchedMeshes > 0)
                    progress?.Report($"3D tree LOD: PGPatcher's ParallaxGen_Diff.json lists {scanner.Tree3DPatchedMeshes:N0} patched meshes; {scanner.Tree3DMatchedByOriginalCrc} tree models were found under the checksum from before patching, as DynDOLOD does.");
                if (in3d.Count > 0)
                    progress?.Report($"Tree geometry across selected near levels: {t3Tris / 1e6:F1} million triangles, approximately {t3Mb:F0} MB before block merging. See per-model/level coverage in the scan report.");
                if (nameOnly > 0)
                    progress?.Report($"3D tree LOD: {nameOnly} tree types have a 3D model under the plain tree name that doesn't match their mesh (changed by a mod or patcher). "
                                     + "Turn on \"accept models by name\" to use them.");
                if (allTrees.Count > 0 && in3d.Count == 0 && withModel.Count == 0)
                    progress?.Report("3D tree LOD: no tree has a matching 3D model (meshes\\DynDOLOD\\lod\\trees\\<tree>_<CRC32>passthru_lod.nif). Install a 3D tree LOD resource such as DynDOLOD Resources or Happy Little Trees' 3D LOD add-on.");
            }

            var light = allTrees.Where(t => TreeCardSource.NeedsCards(t) && !in3d.Contains(t)).ToList();
            var seasonalCardTrees = new List<TreeReference>();
            var seasonal3dTrees = new List<TreeReference>();
            if (req.Seasons && (light.Count > 0 || in3d.Count > 0))
            {
                var preSeasons = SeasonalAssets.Read(game, assets, "Trees", strict: false, warn: null, onlySeasons);
                if (preSeasons.Count > 0)
                {
                    Dictionary<string, ParallaxGenDiff.Entry>? prePgDiff = null;
                    if (t3.Enabled && assets.TryOpen(ParallaxGenDiff.FileName, out var prePgStream))
                    {
                        using (prePgStream) prePgDiff = ParallaxGenDiff.Parse(prePgStream, out _);
                        if (prePgDiff.Count == 0) prePgDiff = null;
                    }
                    Action<Mutagen.Bethesda.Plugins.FormKey>? preMissingBillboard = req.SeasonsStrict ? null : static _ => { };
                    var uniqueCardTrees = light.Concat(in3d)
                        .Where(t => t.BaseFormKey is not null)
                        .DistinctBy(t => t.BaseFormKey!, StringComparer.OrdinalIgnoreCase)
                        .ToArray();
                    foreach (var swaps in preSeasons.Values)
                        foreach (var tree in uniqueCardTrees)
                        {
                            var swapped = SeasonalAssets.SwapTree(game, assets, tree, swaps, t3, preMissingBillboard, lodIndex, prePgDiff);
                            if (swapped == tree) continue;
                            seasonalCardTrees.Add(swapped);
                            if (tree3d is not null && swapped.Model3D is not null && tree3d.Validate(swapped.Model3D, swapped.MaterialVariant, swapped.Model3DGenerated) is null)
                                seasonal3dTrees.Add(swapped);
                        }
                }
            }
            var preObjCards = allRefs.SelectMany(r => new[] { r.Meshes.Lod4, r.Meshes.Lod8, r.Meshes.Lod16, r.Meshes.Lod32 })
                .Where(m => m is not null && m.StartsWith(TreeCardSource.Prefix, StringComparison.Ordinal))
                .Select(m => m!.StartsWith(TreeCardSource.FarPrefix, StringComparison.Ordinal) ? m[TreeCardSource.FarPrefix.Length..] : m[TreeCardSource.Prefix.Length..])
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (light.Count > 0 || in3d.Count > 0 || preObjCards.Count > 0)
            {
                cards = new TreeCardSource(assets, req.TreeBrightness);
                if (req.Generate && req.OutputFolder is { } cardOutput)
                {
                    progress?.Report("Tree cards: packing the tree billboards into near and far atlases...");
                    var cardPaths = light.Concat(in3d).Concat(seasonalCardTrees).Select(t => t.Billboard.TexturePath).Concat(preObjCards).ToList();
                    cards.PrepareAtlas(cardOutput, cardPaths);
                    cards.PrepareNearAtlas(cardOutput, cardPaths);
                    if (cards.Atlas is { } packed)
                        progress?.Report($"Tree cards: {packed.Tiles:N0} billboards in one {packed.Size}x{packed.Size} far atlas (tiles up to {Math.Min(TreeCardSource.AtlasTile, packed.SizeCap)} px, {packed.Reduced:N0} scaled down), so each block from LOD8 on needs one tree card material.");
                    if (cards.NearAtlas is { } nearPacked)
                        progress?.Report($"Tree cards (LOD4): {nearPacked.Tiles:N0} billboards in one {nearPacked.Size}x{nearPacked.Size} near atlas (tiles up to {Math.Min(TreeCardSource.NearAtlasTile, nearPacked.SizeCap)} px, {nearPacked.Reduced:N0} scaled down).");
                }
            }
            if (in3d.Count > 0)
            {
                allRefs = [.. allRefs, .. tree3d!.ToReferences(in3d, t3)];
                if (seasonal3dTrees.Count > 0) _ = tree3d.ToReferences(seasonal3dTrees, t3).ToArray();
                if (req.Generate && req.OutputFolder is { } trunkOutput)
                {
                    tree3d.PrepareTrunkAtlas(trunkOutput);
                    if (tree3d.TrunkAtlas is { } trunks)
                        progress?.Report($"Tree trunks: {trunks.Tiles:N0} trunk card images in one {trunks.Size}x{trunks.Size} atlas ({trunks.Reduced:N0} scaled down), so a block draws the trunk cards of all its tree types together.");
                }
                foreach (var t in in3d) objectLodWorlds.Add(t.Worldspace);
            }
            if (light.Count > 0)
            {
                allRefs = [.. allRefs, .. cards!.ToReferences(light)];
                foreach (var t in light) objectLodWorlds.Add(t.Worldspace);
                progress?.Report($"Tree LOD: {light.Count:N0} trees from light (ESL) plugins go into object LOD as billboard cards (the engine can't hide their tree LOD)");
            }
            if (light.Count > 0 || in3d.Count > 0)
                bttTrees = allTrees.Where(t => !TreeCardSource.NeedsCards(t) && !in3d.Contains(t)).ToList();
        }
        // Object rules requesting Billboard1..6 or FlagTree also emit ~pengulod-treecard| synthetic meshes, even if TreeLod is off or has no light/3D trees.
        var objCardTextures = allRefs.SelectMany(r => new[] { r.Meshes.Lod4, r.Meshes.Lod8, r.Meshes.Lod16, r.Meshes.Lod32 })
            .Where(m => m is not null && m.StartsWith(TreeCardSource.Prefix, StringComparison.Ordinal))
            .Select(m => m!.StartsWith(TreeCardSource.FarPrefix, StringComparison.Ordinal) ? m[TreeCardSource.FarPrefix.Length..] : m[TreeCardSource.Prefix.Length..])
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (objCardTextures.Count > 0 && cards is null)
        {
            cards = new TreeCardSource(assets, req.TreeBrightness);
            if (req.Generate && req.OutputFolder is { } objCardOut)
            {
                cards.PrepareAtlas(objCardOut, objCardTextures);
                cards.PrepareNearAtlas(objCardOut, objCardTextures);
            }
        }
        string? Fingerprint(string p) => grass?.Fingerprint(p) ?? cards?.Fingerprint(p) ?? tree3d?.Fingerprint(p) ?? ships?.Fingerprint(p) ?? assets.Fingerprint(p);

        RecipeTextureMapper? recipeMapper = null;
        if (req.Scan.MatchTextures)
        {
            var generated = req.GeneratedTextureFolder is { } textureFolder ? TextureGenerationManifest.Read(textureFolder, true) : null;
            var readRules = generated?.Recipes is null ? TextureGeneration.ReadRules(game, resources) : null;
            foreach (string skipped in readRules?.Skipped ?? []) Warn("Texture rule skipped: " + skipped);
            var recipeSet = generated?.Recipes ?? readRules!.Program;
            if (recipeSet.Entries.Count > 0)
            {
                Stream? OpenRecipeSource(string path)
                {
                    if (generated?.RecipeInputs.TryGetValue(path, out var saved) == true)
                        return File.OpenRead(GamePath.ToFileSystemPath(req.GeneratedTextureFolder!, saved));
                    return assets.TryOpenSource(path, out var stream) ? stream : null;
                }
                byte[]? RecipeSource(string path)
                {
                    using var stream = OpenRecipeSource(path);
                    if (stream is null) return null;
                    using var buffer = new MemoryStream(); stream.CopyTo(buffer); return buffer.ToArray();
                }
                recipeMapper = new(recipeSet, assets, req.OutputFolder ?? Path.GetTempPath(), RecipeSource, Warn, req.PbrLod ? req.PbrLodBrightness : null, openSource: OpenRecipeSource);
                progress?.Report("Fingerprinting recipe sources and record texture variants...");
                req = req with { SettingsFingerprint = req.SettingsFingerprint + "|recipes5:" + recipeMapper.InputFingerprint(scan.TextureVariants?.Values ?? []) };
            }
        }

        var sw = Stopwatch.StartNew();
        var bucketer = new QuadBucketer(scan.Grids);
        Parallel.ForEach(allRefs, RunLimits.Parallel(ct), bucketer.Add);
        var quads = bucketer.Build();
        if (req.Levels is { Count: > 0 } levels)
            quads = quads.Where(kv => levels.Contains(kv.Key.Level)).ToDictionary(kv => kv.Key, kv => kv.Value);

        LodGenerator? preparedGenerator = null;
        Dictionary<string, string>? meshTransformStamps = null;
        if (req.Generate)
        {
            var output = req.OutputFolder!;
            if (!req.ObjectAtlas)
            {
                File.Delete(Path.Combine(output, "PenguLOD.atlas.json"));
                File.Delete(Path.Combine(output, ObjectAtlasStage.LayoutFileName));
            }
            if (!req.OptimizeObjectTextures) File.Delete(Path.Combine(output, "PenguLOD.object-textures.json"));
            var pbrCatalog = req.PbrLod ? TruePbrCatalog.Load(assets, assets.EnumeratePaths("pbrjsons\\")) : null;
            if (pbrCatalog is { Count: > 0 }) progress?.Report($"TruePBR catalog: {pbrCatalog.Count:N0} PBRJSON material rule(s) indexed.");
            var pbrLod = req.PbrLod ? new PbrLodTextures(assets, pbrCatalog) : null;
            var opaqueLod = req.OpaqueAlpha ? new OpaqueLodTextures(assets, OpaqueLodStage.IsTranslucent) : null;
            var seasonalVariants = scan.TextureVariants?.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            preparedGenerator = new LodGenerator(assets, cullTerrain?.Heights, new CompositeSyntheticSource(grass, cards, tree3d, ships))
            {
                RemoveBuried = req.RemoveBuried, RemoveUnderwater = req.RemoveUnderwater, Brightness = req.ObjectBrightness, SnowShaderMode = req.SnowShaderMode, SnowCover = req.SnowCover,
                FitMountains = req.MountainFit && req.MountainInset > 0f, Pbr = pbrLod, Opaque = opaqueLod, Categorize = SizeBreakdown.Categorize,
                Inset = req.IceInset > 0f || req.MountainInset > 0f || req.ObjectInset > 0f || req.DetailedShips ? path => LodInset.For(path, req.IceInset, req.MountainInset, req.DetailedShips ? LodInset.DefaultShip : 0f, req.ObjectInset) : null,
                TextureVariants = seasonalVariants, RecipeMapper = recipeMapper is null ? null : recipeMapper.Map,
            };
            if (req.ObjectAtlas || req.OptimizeObjectTextures)
            {
                var uniqueKeys = quads.SelectMany(kv => kv.Value.Select(r => (Path: r.Meshes.For(kv.Key.Level), r.TextureVariant)))
                    .Where(r => r.Path is { Length: > 0 } && !r.Path.StartsWith('~'))
                    .Select(r => LodMeshKey.Make(r.Path!, r.TextureVariant))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                progress?.Report($"Preparing {uniqueKeys.Length:N0} object LOD meshes & recipe variants...");
                var meshBag = new System.Collections.Concurrent.ConcurrentDictionary<string, PenguLOD.Meshes.LodMesh>(StringComparer.OrdinalIgnoreCase);
                int doneMeshes = 0;
                Parallel.ForEach(uniqueKeys, RunLimits.Parallel(ct), key =>
                {
                    ct.ThrowIfCancellationRequested();
                    if (preparedGenerator.GetMesh(key) is { } mesh) meshBag[key] = mesh;
                    int n = Interlocked.Increment(ref doneMeshes);
                    if (n % 250 == 0 || n == uniqueKeys.Length)
                        progress?.Report($"Prepared {n:N0}/{uniqueKeys.Length:N0} object LOD meshes & recipe variants...");
                });
                var meshByKey = new Dictionary<string, PenguLOD.Meshes.LodMesh>(meshBag, StringComparer.OrdinalIgnoreCase);
                var models = meshByKey.Values.ToArray();
                if (pbrLod is not null && PbrLodStage.Run(assets, pbrLod, output, req.PbrLodSize, req.PbrLodBrightness, progress, ct) is { Failed: > 0 } pbrFailure)
                    throw new InvalidDataException("Cannot prepare failed PBR material inputs: " + string.Join("; ", pbrFailure.Errors));
                if (opaqueLod is not null && OpaqueLodStage.Run(assets, opaqueLod, output, progress, ct) is { Failed: > 0 } opaqueFailure)
                    throw new InvalidDataException("Cannot prepare failed opaque material inputs: " + string.Join("; ", opaqueFailure.Errors));
                var atlas = req.ObjectAtlas ? ObjectAtlasStage.Build(models, assets, output, req.AtlasCellSize, progress, ct, MaterialBlocks(quads, meshByKey), req.AtlasPageSize) : null;
                var optimized = req.OptimizeObjectTextures ? ObjectTextureOptimizationStage.Build(
                    atlas is null ? models : models.Select(atlas.Transform), assets, output, req.ObjectTextureSize, progress, ct) : null;
                if (atlas?.Report.Warnings is { Count: > 0 } atlasWarnings)
                    Warn($"Object atlas retained source materials for {atlasWarnings.Count:N0} texture inputs; see PenguLOD.atlas.json. First: {atlasWarnings[0]}");
                if (optimized?.Report.Warnings is { Count: > 0 } textureWarnings)
                    Warn($"Object texture optimization retained {textureWarnings.Count:N0} source inputs; see PenguLOD.object-textures.json. First: {textureWarnings[0]}");
                preparedGenerator.ObjectAtlasTransform = mesh =>
                {
                    var mapped = atlas?.Transform(mesh) ?? mesh;
                    return optimized?.Transform(mapped) ?? mapped;
                };
                meshTransformStamps = new Dictionary<string, string>(meshByKey.Count, StringComparer.OrdinalIgnoreCase);
                foreach (var (key, original) in meshByKey)
                    meshTransformStamps[key] = ObjectAtlasStage.TransformStamp(original, preparedGenerator.ObjectAtlasTransform(original), atlas?.Mappings);
            }
        }

        string? MeshStamp(string? path, string? variant) =>
            meshTransformStamps is not null && path is { Length: > 0 } && !path.StartsWith('~')
            && meshTransformStamps.TryGetValue(LodMeshKey.Make(path, variant), out var stamp) ? stamp : null;

        var hashes = new System.Collections.Concurrent.ConcurrentDictionary<QuadKey, string>();
        Parallel.ForEach(quads, RunLimits.Parallel(ct), kv =>
            hashes[kv.Key] = QuadHasher.Hash(kv.Key, kv.Value, Fingerprint,
                req.SettingsFingerprint + (req.ObjectAtlas ? $"|atlas{ObjectAtlasStage.Version}:{req.AtlasCellSize}:{req.AtlasPageSize}" : "") + (req.OptimizeObjectTextures ? $"|objecttextures{ObjectTextureOptimizationStage.Version}:{req.ObjectTextureSize}" : "") + (mapObjectLevel >= 0 ? $"|map32:{mapObjectLevel}" : "") + (MathF.Abs(req.ObjectBrightness - 1f) > 0.001f ? $"|bright:{req.ObjectBrightness:F2}" : "") + (req.PbrLod ? FormattableString.Invariant($"|pbr:{req.PbrLodBrightness:F2}:{req.PbrLodSize}") : "") + (ruleOptions.Candles ? "|candles" : "") + (ruleOptions.FxGlow ? "|fxglow" : "") + (ruleOptions.CustomFile is { } cf ? $"|rules:{new FileInfo(cf).Length}:{new FileInfo(cf).LastWriteTimeUtc.Ticks}" : "") + (req.SnowShaderMode != 0 ? $"|snowmode:{req.SnowShaderMode}" : "") + (req.SnowCover != 0 ? $"|snowcover:{req.SnowCover}" : "") + (req.MountainFit && req.MountainInset > 0f ? "|mtnfit1" : "") + (req.OpaqueAlpha ? "|opaque1" : "") + (req.DetailedShips ? FormattableString.Invariant($"|ships2:{LodInset.DefaultShip:F1}") : "") + (req.IceInset > 0f ? FormattableString.Invariant($"|iceinset:{req.IceInset:F1}") : "") + (req.MountainInset > 0f ? FormattableString.Invariant($"|mtninset:{req.MountainInset:F1}") : "") + (req.ObjectInset > 0f ? FormattableString.Invariant($"|objinset:{req.ObjectInset:F1}") : "") + (cullTerrain is null || !req.RemoveBuried ? "|keep-buried"
                    : "|terrain:" + (cullTerrain.Fingerprints.TryGetValue(kv.Key.Worldspace, out var tf) ? tf : "none")) + (cullTerrain is not null && req.RemoveUnderwater ? "|water:" + cullTerrain.Heights.WaterFingerprint(kv.Key.Worldspace) : ""),
                id => scan.TextureVariants is { } tv && tv.TryGetValue(id, out var v) ? Fingerprint(v.FullModel) : null,
                meshTransformStamps is null ? null : MeshStamp));
        sw.Stop();

        // A cleared output has no earlier build to compare with: every block is written again.
        var manifest = req.OutputFolder is null || req.CleanOutput ? new BuildManifest() : BuildManifest.LoadOrEmpty(req.OutputFolder);
        var scopeWorldspaces = scan.Grids.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool InScope(string relPath) =>
            BuildManifest.TryParseBlockPath(relPath, out var ws, out var lv)
            && scopeWorldspaces.Contains(ws)
            && (req.Levels is not { Count: > 0 } || req.Levels.Contains((LodLevel)lv));
        var plan = manifest.Plan(hashes, staged?.Output ?? req.OutputFolder, InScope);
        if (!req.Generate && (req.ObjectAtlas || req.OptimizeObjectTextures)) plan = new BuildPlan(hashes.Keys.ToArray(), [], plan.StaleFiles);
        if (staged is not null) plan = staged.SeedLodBlocks(plan, progress);

        GenerateStats? gen = null;
        TreeGenerateStats? trees = null;
        int deleted = 0;
        // TexGen lists every tree/grass it considered; the ones listed without a billboard were skipped on
        // purpose (small shrubs, thickets, rock grass). DynDOLOD gives those no LOD either, so that's not an error.
        var skippedByTexGen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Classify(IReadOnlyDictionary<string, long>? missing, string what, string fix)
        {
            if (missing is not { Count: > 0 }) return;
            var real = new List<KeyValuePair<string, long>>();
            long skippedPlaced = 0;
            foreach (var kv in missing)
            {
                if (texGenListed.Contains(TexGenKey(kv.Key))) { skippedByTexGen.Add(kv.Key); skippedPlaced += kv.Value; }
                else real.Add(kv);
            }
            int skipped = missing.Count - real.Count;
            if (skipped > 0)
                progress?.Report($"{skipped} small {what} types ({skippedPlaced:N0} placed) get no LOD because TexGen skips them as too small (DynDOLOD does the same).");
            if (real.Count > 0)
                Warn($"{real.Count} {what} types ({real.Sum(kv => kv.Value):N0} placed) have no billboard, and TexGen hasn't seen them. {fix} First: "
                     + string.Join(", ", real.OrderByDescending(kv => kv.Value).Take(5).Select(kv => kv.Key)) + ".");
        }
        Classify(scan.MissingBillboards, "tree", "Re-run texture generation with the current load order.");
        preparationTiming.Dispose();
        using var generationTiming = WorkTiming.Measure("generation");
        if (req.Generate)
        {
            var output = req.OutputFolder!;
            progress?.Report($"Generating {plan.Rebuild.Count:N0} blocks ({plan.Unchanged.Count:N0} unchanged, skipped) into {output}...");
            var seasonalVariants = preparedGenerator!.TextureVariants as Dictionary<string, TextureVariant>;
            var generator = preparedGenerator;
            var pbrLod = generator.Pbr;
            var opaqueLod = generator.Opaque;
            gen = generator.Generate(quads, plan.Rebuild, output, progress, ct);
            if (hasExistingHeightmaps && terrain is not null)
                OcclusionStage.ExportMountainHeightmaps(game, terrain.Heights, scan.Grids, scan.References, assets, output, progress, Warn, ct);
            recipeMapper?.ThrowIfFailed();
            if (ships is not null && ships.Built() is { Count: > 0 } builtShips)
                progress?.Report($"Detailed ships: {builtShips.Count} ship models drawn from their real models ("
                                 + string.Join(", ", builtShips.Select(b => $"{Path.GetFileNameWithoutExtension(b.Model)} {b.Lod4:N0}/{b.Lod8:N0} triangles")) + " at LOD4/LOD8)"
                                 + (ships.WithoutStockLod.Count > 0 ? $"; {ships.WithoutStockLod.Count} of them had no LOD at all and got one: " + string.Join(", ", ships.WithoutStockLod.Select(Path.GetFileNameWithoutExtension)) : ""));
            var tm = generator.Matching;
            if (scan.TextureVariants is not null && tm.Meshes > 0)
                progress?.Report($"Texture matching: {tm.ShapesChanged:N0} of {tm.Shapes:N0} LOD shapes (in {tm.MeshesChanged:N0} of {tm.Meshes:N0} LOD meshes) now use the texture their full model has, snow, ice and other variants included;"
                                 + $" {tm.ShapesStitched:N0} shapes keep stitched LOD textures. {tm.FullModelsRead:N0} full models read, {tm.FullModelsMissing:N0} not found.");
            if (tm.Ambiguous.Count > 0)
                Warn($"Texture matching: {tm.Ambiguous.Count:N0} LOD shapes keep their LOD model's own texture, because their full model has several shapes of that name with different textures. First: "
                     + string.Join("; ", tm.Ambiguous.OrderBy(a => a.Key, StringComparer.OrdinalIgnoreCase).Take(3).Select(a => a.Key.Replace("|", ", shape ") + " (" + a.Value + ")")) + ".");

            var cl = generator.Cleaning;
            if (cl.TrianglesDropped > 0 || cl.VerticesMerged > 0)
                progress?.Report($"Mesh tidy-up: {cl.TrianglesDropped:N0} triangles without area dropped and {cl.VerticesMerged:N0} duplicate vertices merged in {cl.Parts:N0} LOD mesh shapes.");

            foreach (var stale in plan.StaleFiles)
            {
                try
                {
                    var full = BuildManifest.FullPath(output, stale);
                    if (File.Exists(full)) { File.Delete(full); deleted++; }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }

            var failed = gen.BlockErrors.Keys.ToHashSet();
            manifest.Commit(hashes, plan.Rebuild.Where(q => !failed.Contains(q)), failed, plan.StaleFiles);

            // Seasons of Skyrim: seasonal copies of the object LOD blocks, after the normal ones are up to date.
            var seasonalScopes = scan.Grids.Values.SelectMany(grid => LodLevels.All.Where(level =>
                grid.Settings.Supports(level) && (req.Levels is not { Count: > 0 } || req.Levels.Contains(level)))
                .Select(level => new QuadKey(grid.Worldspace, level, 0, 0))).ToArray();
            if (req.Seasons)
            {
                progress?.Report("Seasons: building seasonal object LOD from Data\\Seasons\\*_" + string.Join("/_", SeasonSwaps.Seasons.Select(s => s.Suffix).Where(onlySeasons.Contains)) + ".ini...");
                var seasonal = SeasonalLod.Build(game, assets, assets.EnumeratePaths, resolver, quads, generator, output, progress, ct, grass, sceneTrees, tree3d, req.Scan.Tree3D, seasonalVariants,
                    req.SeasonsStrict, Warn, onlySeasons, objectSwaps, scanner.SeasonalReferences, scan.Grids, seasonalScopes);
                if (seasonal.Seasons == 0 && seasonal.Messages.Count == 0)
                    progress?.Report("Seasons: no season INI files found in Data\\Seasons; nothing written.");
            }
            else SeasonalLod.RemoveAll(output, seasonalScopes);

            if (req.Scan.TreeLod && bttTrees is { } treeRefs)
            {
                var treeSeasons = req.Seasons ? SeasonalAssets.Read(game,assets,"Trees",req.SeasonsStrict,Warn,onlySeasons) : new Dictionary<string,Dictionary<Mutagen.Bethesda.Plugins.FormKey,Mutagen.Bethesda.Plugins.FormKey>>();
                TreeLodGenerator.RemoveInactiveSeasons(output,scan.Grids.Keys,treeSeasons.Keys.ToHashSet(),manifest);
                trees = TreeLodGenerator.Generate(scan.Grids, treeRefs, assets, output, manifest, progress, ct, req.TreeBrightness, objectLodWorlds);
                foreach (var w in trees.Warnings) Warn(w);
                if (req.Seasons)
                {
                    Dictionary<string, ParallaxGenDiff.Entry>? bttPgDiff = null;
                    if (req.Scan.Tree3D is { Enabled: true } && assets.TryOpen(ParallaxGenDiff.FileName, out var bttPgStream))
                    {
                        using (bttPgStream) bttPgDiff = ParallaxGenDiff.Parse(bttPgStream, out _);
                        if (bttPgDiff.Count == 0) bttPgDiff = null;
                    }
                    foreach (var (season, swaps) in treeSeasons)
                    {
                        var missingBillboard = SeasonalAssets.MissingBillboardWarning(req.SeasonsStrict, season, Warn);
                        var seasonalRefs = treeRefs.Select(t=>SeasonalAssets.SwapTree(game,assets,t,swaps,req.Scan.Tree3D??Tree3DSettings.Off,missingBillboard,lodIndex,bttPgDiff)).ToArray();
                        var seasonalResult = TreeLodGenerator.Generate(scan.Grids,seasonalRefs,assets,output,manifest,progress,ct,req.TreeBrightness,objectLodWorlds,season);
                        foreach (var warning in seasonalResult.Warnings) Warn(season + ": " + warning);
                    }
                }
                progress?.Report($"Tree LOD: {trees.Instances:N0} trees, {trees.TreeTypes} types, {trees.Blocks:N0} blocks"
                                 + $" ({trees.WorldspacesWritten} worldspaces written, {trees.WorldspacesUnchanged} unchanged) in {trees.Elapsed.TotalSeconds:F1}s");
            }
            // Grid objects the engine can animate itself become real references in PenguLOD.esp; the SKSE plugin then leaves them out.
            var nativeKinds = (req.NativeGridObjects ? PenguLOD.Plugins.NativeGridObjects.Kinds.Waterworks : 0)
                              | (req.NativeEffects ? PenguLOD.Plugins.NativeGridObjects.Kinds.Effects : 0)
                              | (ruleOptions.AnimatedShips ? PenguLOD.Plugins.NativeGridObjects.Kinds.Ships : 0);
            var largeEsl = ResolveLargeEsl(req.EslRange, game.DataFolder, progress, game.GameRootFolders);
            // Other worldspaces than Tamriel and Solstheim (mod worlds, small worlds) get them too, unless they are children of another one.
            var childWorlds = UndersidePluginWriter.ChildWorldspaces(game);
            var otherWorlds = (scan.Dynamic ?? []).Where(d => d.IsGridObject && !d.Glow).Select(d => d.Ref.Worldspace)
                .Where(w => !childWorlds.Contains(w) && !NativeGridObjects.Worlds.Contains(w) && !UndersideStage.IgnoredWorlds.Contains(w))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var natives = nativeKinds != 0 && req.Scan.GridObjects ? NativeGridObjects.Select(scan.Dynamic ?? [], nativeKinds, req.WaterStandIns, otherWorlds) : [];
            if (natives.Any(p => otherWorlds.Contains(p.Source.Ref.Worldspace)))
                progress?.Report("Native grid objects also written for: " + string.Join(", ", natives.Where(p => otherWorlds.Contains(p.Source.Ref.Worldspace))
                    .GroupBy(p => p.Source.Ref.Worldspace, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase).Select(g => $"{g.Key} ({g.Count():N0})")));
            if (ruleOptions.AnimatedShips)
            {
                var sailing = natives.Where(p => NativeGridObjects.IsAnimatedShip(p.Model.ToLowerInvariant())).ToList();
                progress?.Report(sailing.Count > 0
                    ? $"Animated Ships: {sailing.Count:N0} sailing ship references ({sailing.Select(p => p.Model).Distinct(StringComparer.OrdinalIgnoreCase).Count()} models) are real references in PenguLOD.esp; the SKSE plugin enables them with the mod's own schedule"
                    : "Animated Ships is in the load order, but none of its sailing ships were found to draw (is the plugin active?)");
            }
            var nativeSources = natives.Select(p => p.Source).ToHashSet();
            // Left out of PenguLOD.dyn entirely: the engine draws the real references in the walled cities too (tested at Whiterun: they are
            // there and they turn), so a model drawn by the plugin as well showed up as a second, motionless fan.
            var dynamicList = natives.Count == 0 ? scan.Dynamic ?? [] : (scan.Dynamic ?? []).Where(d => !nativeSources.Contains(d)).ToList();
            if (req.Scan.DynamicLod || req.Scan.GridObjects || req.Scan.GlowWindows)
            {
                IReadOnlyDictionary<string, string>? waterMap = null;
                if (req.WaterStandIns && req.Scan.GridObjects)
                {
                    var gridMeshes = dynamicList.Where(d => d.IsGridObject && !d.Glow)
                        .Select(d => d.Ref.Meshes.Lod4 ?? d.Ref.Meshes.Lod8 ?? d.Ref.Meshes.Lod16 ?? d.Ref.Meshes.Lod32)
                        .Where(m => !string.IsNullOrEmpty(m)).Select(m => m!);
                    var standIns = WaterStandIns.Build(gridMeshes, assets, output);
                    waterMap = standIns.Map;
                    progress?.Report($"Water stand-ins: {standIns.Converted} stream/pond water meshes now draw as lit fake water"
                                     + (standIns.Converted > 0 ? $" ({string.Join(", ", standIns.Names.Select(Path.GetFileNameWithoutExtension).Take(8))}{(standIns.Names.Count > 8 ? ", ..." : "")})" : "")
                                     + $"; {standIns.NoWaterShader} matching meshes had no water shader, {standIns.Unreadable} could not be read.");
                }
                int n = DynamicLodWriter.Write(output, dynamicList, waterMap);
                int g = dynamicList.Count(d => d.IsGridObject);
                int w = dynamicList.Count(d => d.Glow);
                progress?.Report($"Dynamic LOD: {n - g - w:N0} switchable references, {g:N0} grid objects and {w:N0} window glow entries written to {DynamicLodWriter.RelativePath} for the PenguLOD SKSE plugin");
            }
            else
            {
                var dyn = BuildManifest.FullPath(output, DynamicLodWriter.RelativePath);
                if (File.Exists(dyn)) File.Delete(dyn);
            }
            var parentCopies = scan.ParentCopies;
            if (req.Scan.ParentCopies && grass is not null && scan.ParentCopyStats?.Regions is { Count: > 0 } copyRegions)
            {
                var gc = GrassCopies.Build(grass, copyRegions, output, ct);
                if (gc.Copies.Count > 0)
                {
                    parentCopies = [.. parentCopies ?? [], .. gc.Copies];
                    progress?.Report($"Parent > Child copies: grass LOD for {gc.Cells:N0} cells around the walled cities ({gc.Meshes:N0} small meshes in meshes\\{GrassCopies.Folder}), the parent's grass blocks are hidden there");
                }
            }
            if (req.Scan.ParentCopies && terrain is not null && scan.ParentCopyStats is { Regions: { Count: > 0 } wRegions, WaterCells: { Count: > 0 } wCells })
            {
                var standInDir = Path.Combine(output, "meshes", "pengulod", "water");
                var tplPath = Directory.Exists(standInDir) ? Directory.EnumerateFiles(standInDir, "water*.nif").OrderBy(f => f, StringComparer.Ordinal).FirstOrDefault() : null;
                LodMeshPart? tpl = null;
                if (tplPath is not null)
                {
                    try { tpl = PenguLOD.Meshes.Nif.NifGeometryReader.Read(tplPath, File.ReadAllBytes(tplPath)).Parts.FirstOrDefault(); }
                    catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException or InvalidDataException or NotSupportedException) { }
                }
                tpl ??= WaterCopies.DefaultTemplate();
                var wc = WaterCopies.Build(terrain.Heights, wCells, wRegions, tpl, output, ct);
                if (wc.Copies.Count > 0)
                {
                    parentCopies = [.. parentCopies ?? [], .. wc.Copies];
                    progress?.Report($"Parent > Child copies: water for {wc.Cells:N0} cells around the walled cities ({wc.Runs:N0} water strips in meshes\\{WaterCopies.Folder}), the terrain LOD water is switched off there");
                }
            }
            if (req.Scan.ParentCopies && parentCopies is { Count: > 0 })
            {
                // Copied skinned models have no skeleton and produce invalid vertex transforms.
                // Exclude them here as well as in the runtime plugin, and report the missing coverage.
                var skinned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var model in parentCopies.Select(c => GamePath.Normalize(c.Model)).Where(m => !m.Contains("\\pengulod\\", StringComparison.Ordinal) && !m.StartsWith("pengulod\\", StringComparison.Ordinal)).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    var rel = model.StartsWith("meshes\\", StringComparison.Ordinal) ? model : "meshes\\" + model;
                    try
                    {
                        if (!assets.TryOpen(rel, out var ns)) continue;
                        byte[] nb;
                        using (ns) { using var ms = new MemoryStream(); ns.CopyTo(ms); nb = ms.ToArray(); }
                        if (PenguLOD.Meshes.Nif.NifGeometryReader.HasSkinInstances(nb)) skinned.Add(model);
                    }
                    catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException or InvalidDataException or NotSupportedException or IOException) { }
                }
                if (skinned.Count > 0)
                {
                    int before = parentCopies.Count;
                    parentCopies = [.. parentCopies.Where(c => !skinned.Contains(GamePath.Normalize(c.Model)))];
                    progress?.Report($"Parent > Child copies: {before - parentCopies.Count:N0} references left out because their model is skinned (cloth, it would stretch across the sky): {string.Join(", ", skinned.OrderBy(s => s, StringComparer.Ordinal).Take(8))}{(skinned.Count > 8 ? ", ..." : "")}");
                }
            }
            if (req.Scan.ParentCopies && parentCopies is { Count: > 0 } pcs)
            {
                int written = ParentCopyWriter.Write(output, pcs);
                int altTex = pcs.Count(c => c.HasAlternateTextures), inCells = pcs.Count(c => c.ChildCellExists);
                progress?.Report($"Parent > Child copies: {written:N0} references written to {ParentCopyWriter.RelativePath} for the PenguLOD SKSE plugin"
                                 + $" ({inCells:N0} in cells the child worldspace has; {altTex:N0} with alternate texture overrides)");
            }
            else ParentCopyWriter.Remove(output);

            recipeMapper?.ThrowIfFailed();
            if (recipeMapper is not null) progress?.Report($"Recipe mapping: {recipeMapper.Report.Count(r => r.Status == "Variant")} variant materials, {recipeMapper.Report.Count(r => r.Status == "Mapped")} UV mappings, {recipeMapper.Report.Count(r => r.Status == "Retained")} materials retained, {recipeMapper.Report.Count(r => r.Status == "Fallback")} missing-replacement fallbacks; details in PenguLOD.recipes.json.");
            if (pbrLod is not null)
            {
                try
                {
                    var p = PbrLodStage.Run(assets, pbrLod, output, req.PbrLodSize, req.PbrLodBrightness, progress, ct);
                    progress?.Report(plan.Rebuild.Count == 0
                        ? "PBR LOD textures: no blocks were rebuilt, so the existing ones are kept."
                        : $"PBR LOD textures: {pbrLod.TwinsUsed} swapped for TexGen pbr_lod twins, {p.Converted + p.Unchanged} converted from PBR albedo"
                          + $" ({p.Converted} written, {p.Unchanged} unchanged) in {p.Elapsed.TotalSeconds:F1}s");
                    if (p.Failed > 0) Warn($"PBR LOD: {p.Failed} textures could not be converted (first: {p.Errors.FirstOrDefault()}).");
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Warn($"PBR LOD textures failed: {ex.Message}");
                }
            }
            else PbrLodStage.RemoveAll(output);

            if (opaqueLod is not null)
            {
                try
                {
                    var o = OpaqueLodStage.Run(assets, opaqueLod, output, progress, ct);
                    progress?.Report(plan.Rebuild.Count == 0
                        ? "Opaque LOD textures: no blocks were rebuilt, so the existing ones are kept."
                        : $"Opaque LOD textures: {o.Written + o.Unchanged} textures whose alpha channel isn't opacity point at opaque copies ({o.Written} written, {o.Unchanged} unchanged) in {o.Elapsed.TotalSeconds:F1}s");
                    if (o.Failed > 0) Warn($"Opaque LOD textures: {o.Failed} could not be written (first: {o.Errors.FirstOrDefault()}).");
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Warn($"Opaque LOD textures failed: {ex.Message}");
                }
            }
            else OpaqueLodStage.RemoveAll(output);

            // Community Shaders' Grass Optimizations: middle and far LOD meshes for the grass models (it keeps the full mesh for any that has none).
            if (csGrassMeshes)
            {
                try
                {
                    var gl = CsGrassLodStage.Run(game, assets, output, ct);
                    progress?.Report($"Grass Optimizations (Community Shaders) found: {gl.Middle:N0} middle and {gl.Far:N0} far LOD meshes made for {gl.Models:N0} grass models, written to meshes\\LOD\\Grass"
                                     + $" ({gl.TrianglesMiddle:N0} + {gl.TrianglesFar:N0} triangles in them, against {gl.TrianglesFull:N0} in the models) in {gl.Elapsed.TotalSeconds:F1}s."
                                     + $" Left alone: {gl.TooSmall:N0} already tiny, {gl.Authored:N0} with LOD meshes from their grass mod, {gl.MultiShape:N0} with several shapes, {gl.LegacyFormat:N0} in the old Skyrim LE format, {gl.OtherLayout:N0} with another vertex layout"
                                     + (gl.DuplicateNames > 0 ? $", {gl.DuplicateNames:N0} sharing a file name with another model" : "") + ". Turn on mesh LODs in the feature's settings in the Community Shaders menu.");
                    if (grassInBlocks)
                        progress?.Report("Note: PenguLOD's own grass LOD (the grass in the LOD4 blocks) is still on. The feature's author recommends NGIO's extended grass distance plus these LOD meshes instead of grass in the blocks; if you use extended grass, consider unticking Grass LOD.");
                    if (gl.Failed > 0) Warn($"Grass Optimizations LOD: {gl.Failed} grass models could not be processed (first: {gl.Errors.FirstOrDefault()}).");
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Warn($"Grass Optimizations LOD meshes failed: {ex.Message}");
                }
            }
            else CsGrassLodStage.Remove(output);

            if (req.LargeReferences)
            {
                try
                {
                    var lr = LargeReferenceStage.Run(game, scan.Grids.Keys.Where(w => !UndersideStage.IgnoredWorlds.Contains(w)).ToList(), output, progress, Warn, ct,
                        flagEsl: req.LargeRefsEsl, dyndolodDllInstalled: assets.Exists("skse\\plugins\\dyndolod.dll"), excludedReferences: scanner.RemovedByBaseObjectSwapper);
                    progress?.Report($"Large references: {lr.Listed:N0} listed in {lr.Elapsed.TotalSeconds:F1}s. Report: {lr.ReportFile}");
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Warn($"Large references failed: {ex.Message}");
                }
            }
            else LargeReferenceStage.Remove(output);

            if (req.Underside && terrain is not null)
            {
                try
                {
                    var u = UndersideStage.Run(game, terrain.Heights, scan.Grids, output, req.UndersideStep, progress, Warn, ct, natives, largeEsl, assets);
                    progress?.Report($"Underside: {u.Worldspaces} worldspaces, {u.Blocks:N0} blocks, {u.Triangles:N0} triangles in {u.Elapsed.TotalSeconds:F1}s"
                                     + (u.Plugin is null ? "" : $". Enable {UndersidePluginWriter.FileName} in your mod manager{(u.PluginLight ? " (flagged ESL, no plugin slot)" : " (too many records for an ESL: it is a regular plugin and takes a slot)")}."));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Warn($"Underside failed: {ex.Message}");
                }
            }
            else if (natives.Count > 0)
            {
                try
                {
                    var r = UndersidePluginWriter.Write(game, [], output, natives, largeEsl);
                    if (r.NativeRefs is { Count: > 0 } ne) NativeGridObjectWriter.Write(output, ne);
                    progress?.Report($"Native grid objects: {r.NativeReferences:N0} references on {r.NativeBases:N0} base records written to {UndersidePluginWriter.FileName} (waterfalls, windmill fans, water wheels, effects); the SKSE plugin no longer draws them. Enable {UndersidePluginWriter.FileName}{(r.EffectsPlugins == 0 ? "" : r.EffectsPlugins == 1 ? $" and {UndersidePluginWriter.EffectsFileName}" : $" and the {r.EffectsPlugins} PenguLOD Effects*.esp files")} in your mod manager{(r.IsLight ? " (flagged ESL, no plugin slot)" : " (too many records for an ESL: a regular plugin that takes a slot)")}.");
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Warn($"Native grid objects failed: {ex.Message}");
                }
            }
            else UndersideStage.RemoveAll(output);
            if (tree3d?.PublishHybridTextures(output) is > 0 and var hybridTextures)
                progress?.Report($"Native hybrid trees: published {hybridTextures:N0} trunk diffuse/normal textures with the LOD output.");
            // DynDOLOD's "File Not Found Textures": a LOD mesh naming a texture that exists nowhere draws purple.
            if (gen.MeshesLoaded > 0)
            {
                var texMissing = generator.AuditTextures(output, tex => StubTextures.IsStandIn(assets, tex));
                if (texMissing.Count > 0)
                {
                    foreach (var kv in texMissing.OrderByDescending(k => k.Value.Meshes).Take(25))
                        progress?.Report($"Missing texture: {kv.Key} (used by {kv.Value.Meshes:N0} LOD mesh{(kv.Value.Meshes == 1 ? "" : "es")}, first {kv.Value.FirstMesh})");
                    int stubs = 0;
                    foreach (var kv in texMissing)
                    {
                        // A missing texture draws purple, and some game builds crash on it in the lighting shader. A plain stand-in at the same path
                        // fixes both; it is only written where nothing exists (the output is cleared on every run, and installing the real one wins on the next).
                        try { StubTextures.Write(output, kv.Key); stubs++; }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                    }
                    Warn($"{texMissing.Count:N0} textures named by LOD meshes exist nowhere (loose, BSA or output). Plain stand-ins were written to the output for {stubs:N0} of them so the game neither draws them purple nor crashes on them. Most used: "
                         + string.Join(", ", texMissing.OrderByDescending(k => k.Value.Meshes).Take(3).Select(k => k.Key)) + ". All are listed above in the log; install the mod that ships the real ones and generate again.");
                }
                else progress?.Report("Texture audit: every texture named by the LOD meshes exists.");
                var texBad = generator.AuditTextureFiles(output);
                if (texBad.Count > 0)
                {
                    foreach (var kv in texBad.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase).Take(25))
                        progress?.Report($"Unloadable texture: {kv.Key}: {kv.Value.Problem} (used by LOD mesh {kv.Value.FirstMesh})");
                    Warn($"{texBad.Count:N0} textures named by LOD meshes cannot be loaded by the game (a shader using one crashes the game): "
                         + string.Join(", ", texBad.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase).Take(3).Select(k => $"{k.Key} ({k.Value.Problem})")) + ". All are listed above in the log.");
                }
            }
            try
            {
                var skse = SksePluginInstaller.Install(output, game.DataFolder, req.SkseDll, gameRootFolders: game.GameRootFolders);
                if (skse.Installed || req.SkseDll == SkseDllChoice.None) progress?.Report(skse.Message);
                else Warn(skse.Message);
                if (skse.Message.Contains("WARNING")) Warn(skse.Message);
            }
            catch (IOException ex) { Warn($"SKSE plugin: couldn't copy PenguLOD.dll into the output ({ex.Message})."); }
            catch (UnauthorizedAccessException ex) { Warn($"SKSE plugin: couldn't copy PenguLOD.dll into the output ({ex.Message})."); }
            manifest.Save(output);

            progress?.Report($"Generated {gen.BlocksWritten:N0} blocks, {gen.Triangles:N0} triangles ({gen.TrianglesCulled:N0} buried ones removed), {gen.MeshesLoaded:N0} meshes in {gen.Elapsed.TotalSeconds:F1}s"
                             + (deleted > 0 ? $"; removed {deleted} stale blocks" : ""));
            foreach (var line in SizeBreakdown.Lines(gen, output)) progress?.Report(line);
            if (gen.BlocksFailed > 0) Warn($"{gen.BlocksFailed} blocks failed to write (first: {gen.BlockErrors.First().Key}: {gen.BlockErrors.First().Value}).");
            if (grass is not null)
            {
                if (grass.TypesFromModelTexture > 0)
                    progress?.Report(grass.BillboardsRendered > 0
                        ? $"Grass LOD: {grass.TypesFromModelTexture} grass types have no TexGen billboard; {grass.BillboardsRendered} billboards were rendered from their models (textures\\pengulod\\grass)."
                        : $"Grass LOD: {grass.TypesFromModelTexture} grass types have no TexGen billboard and use their own model texture instead.");
                if (grass.Atlas is { } atlas)
                    progress?.Report($"Grass LOD: {atlas.Tiles} billboards in one {atlas.Size}x{atlas.Size} atlas (tiles up to {(atlas.SizeCap == int.MaxValue ? "full size" : atlas.SizeCap + " px")}, {atlas.Reduced} scaled down), so each block needs one grass material.");
                Classify(grass.MissingBillboards, "grass", "Re-run TexGen with grass billboards enabled.");
                if (grass.RenderFailures.Count > 0)
                {
                    var first = grass.RenderFailures.OrderBy(kv => kv.Key, StringComparer.Ordinal).First();
                    Warn($"Grass LOD: {grass.RenderFailures.Count} grass models could not be rendered and have no grass LOD (first: {first.Key}: {first.Value}). "
                         + "Correct the model or install its texture, then generate again.");
                }
                if (grass.ModelsNotFound.Count > 0)
                    Warn($"The grass cache names {grass.ModelsNotFound.Count} grass models that no enabled mod provides ({string.Join(", ", grass.ModelsNotFound.OrderByDescending(kv => kv.Value).Take(4).Select(kv => Path.GetFileName(kv.Key)))}). "
                         + "The cache was probably made with a different set of grass mods (or with one disabled since): rebuild the grass cache (NGIO / FasterNGIO) with the grass mods you use now, otherwise those areas get no grass LOD and no real grass either.");
            } 
            if (gen.MeshWarnings is { Count: > 0 })
            {
                foreach (var (mesh, detail) in gen.MeshWarnings.OrderBy(kv => kv.Key).Take(20))
                    progress?.Report($"LOD material warning: {mesh}: {detail}");
                Warn($"{gen.MeshWarnings.Count} models retained their static surfaces while omitting effect layers or shaderless shapes; see meshWarnings in the scan report.");
            }
            if (gen.MeshErrors.Count > 0)
            {
                foreach (var (mesh, err) in gen.MeshErrors.Take(20)) progress?.Report($"Mesh problem: {mesh}: {err}");
                Warn($"{gen.MeshErrors.Count} LOD meshes could not be used; see the Missing meshes tab.");
            }
        }

        var objectReport = automaticObjects?.Report;
        if (objectReport is not null)
        {
            progress?.Report($"Automatic object LOD: {objectReport.Count(r => r.Mesh is not null):N0} source levels available, {objectReport.Count(r => r.Mesh is null):N0} skipped. See automaticObjects in the scan report.");
            if (objectReport.Any(r => r.Mesh is null)) Warn("Some automatic object LOD levels were skipped; installed levels are preserved. See the object coverage report for model-specific reasons.");
            if (req.Generate) File.WriteAllText(Path.Combine(req.OutputFolder!, "PenguLOD.objects.json"), JsonSerializer.Serialize(objectReport, PersistentPipeline.Json));
        }
        if (req.Generate) File.WriteAllText(Path.Combine(req.OutputFolder!, "PenguLOD.resources.json"), JsonSerializer.Serialize(resources.Report, PersistentPipeline.Json));
        return new ScanSummary(
            scan.Stats,
            assets.ArchiveCount,
            assets.ArchivedFileCount,
            assets.IndexTime,
            sw.Elapsed,
            scan.Grids.ToDictionary(kv => kv.Key, kv => kv.Value.Settings, StringComparer.OrdinalIgnoreCase),
            quads,
            hashes,
            plan,
            bucketer.SkippedOutsideGrid,
            game.PluginsLoaded,
            game.MissingPlugins,
            warnings,
            gen,
            deleted,
            scan.Trees?.Count ?? 0,
            scan.MissingBillboards,
            trees,
            grass?.CellsFound ?? 0,
            grass?.MissingBillboards.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase),
            skippedByTexGen,
            scan.Dynamic?.Count ?? 0,
            tree3dStats,
            scanner.BaseObjectSwaps,
            objectReport, resources.Report);

        // "plugin.esm\\model_000a7329" -> "plugin.esm;000a7329"
        static string TexGenKey(string missingKey) => TexGenLists.Key(missingKey);

        // A billboard TexGen made for the same tree record under another model name ("plugin\model_formid" is what is missing).
        static string? StaleTexGenBillboard(AssetIndex assets, string missingKey)
        {
            int slash = missingKey.IndexOf('\\'), us = missingKey.LastIndexOf('_');
            if (slash < 0 || us < slash) return null;
            var plugin = missingKey[..slash].ToLowerInvariant();
            var stem = missingKey[(slash + 1)..us].ToLowerInvariant();
            var suffix = "_" + missingKey[(us + 1)..].ToLowerInvariant() + ".dds";
            foreach (var path in assets.EnumeratePaths("textures\\terrain\\lodgen\\" + plugin + "\\"))
            {
                var name = GamePath.GetFileName(path).ToLowerInvariant();
                if (name.EndsWith(suffix, StringComparison.Ordinal) && name.Length > suffix.Length && name[..^suffix.Length] != stem)
                    return $"{missingKey[..slash]} {missingKey[(us + 1)..]}: TexGen's billboard is for the model '{name[..^suffix.Length]}', the tree now uses '{stem}'";
            }
            return null;
        }

        // TexGen_SSE_Tree_Billboards.txt / TexGen_SSE_Grass_Billboards.txt: "plugin;FORMID;EditorID[,Complex]"
        static HashSet<string> ReadTexGenLists(AssetIndex assets) => TexGenLists.Read(assets);

        void Warn(string w)
        {
            warnings.Add(w);
            progress?.Report("WARNING: " + w);
        }
    }

    /// <summary>For each material key, the blocks (one bit each) whose references draw it, for packing atlas pages by place.</summary>
    internal static Dictionary<string, ulong[]> MaterialBlocks(IReadOnlyDictionary<QuadKey, IReadOnlyList<LodReference>> quads, IReadOnlyDictionary<string, LodMesh> meshes)
    {
        var blocks = quads.Keys.OrderBy(q => q.ToString(), StringComparer.Ordinal).ToArray();
        int words = (blocks.Length + 63) / 64;
        var usage = new Dictionary<string, ulong[]>(StringComparer.Ordinal);
        for (int b = 0; b < blocks.Length; b++)
            foreach (var r in quads[blocks[b]])
            {
                if (r.Meshes.For(blocks[b].Level) is not { Length: > 0 } path || path.StartsWith('~')) continue;
                if (!meshes.TryGetValue(LodMeshKey.Make(path, r.TextureVariant), out var mesh)) continue;
                foreach (var part in mesh.Parts)
                {
                    if (!usage.TryGetValue(part.Material.Key, out var bits)) usage[part.Material.Key] = bits = new ulong[words];
                    bits[b >> 6] |= 1UL << (b & 63);
                }
            }
        return usage;
    }

    private static bool AdaptiveEnabledInIni(AssetIndex assets, string? outputFolder)
    {
        static bool HasAdaptive(string text)
        {
            foreach (var raw in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (raw.StartsWith(';') || raw.StartsWith('#')) continue;
                int eq = raw.IndexOf('=');
                if (eq <= 0) continue;
                if (!raw[..eq].Trim().Equals("bAdaptiveQuality", StringComparison.OrdinalIgnoreCase)) continue;
                var val = raw[(eq + 1)..].Trim();
                return val.Equals("1", StringComparison.OrdinalIgnoreCase) || val.Equals("true", StringComparison.OrdinalIgnoreCase);
            }
            return false;
        }
        if (outputFolder is not null)
        {
            var local = Path.Combine(outputFolder, "SKSE", "Plugins", "PenguLOD.ini");
            if (File.Exists(local))
            {
                try { return HasAdaptive(File.ReadAllText(local)); } catch (IOException) { }
            }
        }
        if (assets.TryOpen(@"skse\plugins\pengulod.ini", out var stream))
        {
            using (stream) using (var reader = new StreamReader(stream))
                return HasAdaptive(reader.ReadToEnd());
        }
        return false;
    }
}
