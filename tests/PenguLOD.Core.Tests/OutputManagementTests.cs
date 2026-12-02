using System.Text.Json;
using PenguLOD.Core.Pipeline;
using PenguLOD.Core.World;
using PenguLOD.Meshes.Authoring;
using PenguLOD.Meshes.Nif;
using PenguLOD.Plugins;
using PenguLOD.Testing;

namespace PenguLOD.Core.Tests;

public sealed class OutputManagementTests : IDisposable
{
    [Fact]
    public void AFilteredTextureRunArchivesItsPublishedPreview()
    {
        using var f = new TextureFixture();
        var textures = f.Request with { OutputFolder = Folder("preview"), Stitched = false, Trees = true, ModelFilter = "tree" };
        var result = GenerationPipeline.Run(new(Textures: textures, ZipOutputs: true), Folder("cache"));
        Assert.True(result.Success, result.Error);
        using var zip = System.IO.Compression.ZipFile.OpenRead(Assert.Single(result.Archives));
        Assert.Contains(zip.Entries, entry => entry.FullName.EndsWith(".dds", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void CompletedStagesCanBeZippedOnReuseWithoutWrappingTheDataDirectory()
    {
        using var f = new TerrainFixture();
        var request = new GenerationPipelineRequest(Textures: f.Textures.Request, Terrain: f.Request);
        string cache = Folder("cache");
        var original = GenerationPipeline.Run(request, cache);
        Assert.True(original.Success, original.Error);
        Assert.Empty(original.Archives);
        Assert.False(File.Exists(f.Output + ".zip"));

        request = request with { ZipOutputs = true };
        File.WriteAllText(Path.Combine(f.Output, "meta.ini"), "manager-specific");
        string ini = Path.Combine(f.Output, "SKSE", "Plugins", "PenguLOD.ini");
        Directory.CreateDirectory(Path.GetDirectoryName(ini)!);
        File.WriteAllText(ini, "[LOD]");
        var result = GenerationPipeline.Run(request, cache);
        Assert.True(result.Success, result.Error);
        Assert.All(result.Journal.Stages, stage => Assert.True(stage.Reused));
        Assert.Equal(2, result.Archives.Count);
        foreach (var stage in result.Journal.Stages)
        {
            string root = stage.Plan.OutputFolder;
            Assert.Contains(root + ".zip", result.Archives);
            using var zip = System.IO.Compression.ZipFile.OpenRead(root + ".zip");
            var expected = stage.Output!.Files.Keys.ToList();
            if (root == f.Output) expected.Add("SKSE/Plugins/PenguLOD.ini");
            Assert.Equal(expected.Order(StringComparer.Ordinal), zip.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal));
            foreach (var entry in zip.Entries)
            {
                using var stream = entry.Open();
                Assert.Equal(OutputSnapshot.HashFile(Path.Combine(root, entry.FullName)),
                    Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream)));
            }
        }

        // A failed replacement leaves the last usable ZIP intact.
        var terrain = result.Journal.Stages.Single(s => s.Plan.Id == StageIds.Terrain);
        string archiveHash = OutputSnapshot.HashFile(f.Output + ".zip");
        terrain.Output!.Files[terrain.Output.Files.Keys.First()] = "unexpected";
        Assert.Throws<IOException>(() => OutputArchive.Write(terrain, null, default));
        Assert.Equal(archiveHash, OutputSnapshot.HashFile(f.Output + ".zip"));

        File.Delete(f.Output + ".zip");
        using (System.IO.Compression.ZipFile.Open(f.Output + ".zip", System.IO.Compression.ZipArchiveMode.Create)) { }
        string foreignHash = OutputSnapshot.HashFile(f.Output + ".zip");
        var conflict = GenerationPipeline.Run(request, cache);
        Assert.False(conflict.Success);
        Assert.Equal("zip-outputs", conflict.FailedStage);
        Assert.Equal(foreignHash, OutputSnapshot.HashFile(f.Output + ".zip"));
        Assert.Single(conflict.Archives);
    }

    [Fact]
    public void NearTreeCoverageCountsSelectedPlacementsAndMeasuredBaseBlocks()
    {
        var near = new QuadKey("Forest", LodLevel.Lod4, -4, 0);
        var far = near with { Level = LodLevel.Lod8 };
        static LodReference Tree(string mesh) => new("1", "2", null, "Forest", "trees", default, default, 1,
            new(mesh, mesh, null, null), LodReferenceFlags.None);
        var generated = Tree(Tree3DSource.Prefix + "4|native|oak.nif");
        var installed = Tree(Tree3DSource.Prefix + "4|lod|fir.nif");
        var card = Tree(TreeCardSource.Prefix + "pine.dds");
        var quads = new Dictionary<QuadKey, IReadOnlyList<LodReference>>
        { [near] = [installed, generated, generated, card, Tree("rock.nif")], [far] = [generated] };
        var costs = new OutputCostReport();
        var block = new BlockCost(near.RelativePath.Replace('\\', '/'), "Forest", 4, "base", 100,
            [new("objects", 20, 50, 1), new("tree3d", 85, 100, 1), new("treecard", 4, 8, 1)]);
        costs.Blocks.AddRange([block, block with { File = "Forest.4.-4.0.WIN.bto" }, block with { File = far.RelativePath }]);
        Assert.Equal(new(1, 2, 1, 85), Lod4TreeCoverage.Measure(quads, costs, default));
        costs.Blocks[0] = block with { Layers = null, Unavailable = "mesh unreadable" };
        Assert.Null(Lod4TreeCoverage.Measure(quads, costs, default).TreeTriangles);
    }

    private readonly string _root = Path.Combine(Path.GetTempPath(), "pengulod-output-tests-" + Guid.NewGuid().ToString("N"));
    private string Folder(string name) => Path.Combine(_root, name);
    private string Put(string folder, string path, byte[] bytes)
    {
        string file = Path.Combine(Folder(folder), path.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!); File.WriteAllBytes(file, bytes); return file;
    }
    private string Stage(string folder, string stage, string path, string value = "fixture", OutputDependency[]? dependencies = null)
    {
        Put(folder, path, System.Text.Encoding.UTF8.GetBytes(value));
        OutputSetReceipt.Record(Folder(folder), stage, "source", OutputSnapshot.Capture(Folder(folder)), dependencies);
        return Folder(folder);
    }
    private static byte[] Mesh(string layer = "objects", int parts = 1) => LodNifWriter.Write("PL:" + layer + ":4",
        Enumerable.Range(0, parts).Select(i => TextureFixture.Card("card" + i, @"textures\red.dds")).ToArray());
    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }

    [Fact]
    public void MeasuresAllSavedBlocksAndSeparatesMissingCountsFromEmptyBlocks()
    {
        Put("lod", "meshes/terrain/World/objects/World.4.0.0.bto", Mesh("tree3d", 2));
        Put("lod", "meshes/terrain/Other/objects/Other.8.0.0.WIN.bto", Mesh("grass"));
        Put("lod", "meshes/terrain/World/objects/World.4.4.0.bto", Mesh(parts: 0));
        Put("lod", "meshes/terrain/World/objects/World.4.8.0.bto", [1, 2, 3]);
        var report = OutputCostReport.Analyze(Folder("lod"));
        Assert.Equal(4, report.Blocks.Count); Assert.Equal(6, report.Groups.Sum(g => g.Triangles)); Assert.Equal(3, report.Groups.Sum(g => g.MeshGroups));
        Assert.Contains(report.Groups, g => g.World == "Other" && g.Layer == "grass" && g.Season == "WIN");
        Assert.Null(Assert.Single(report.Blocks, b => b.File.EndsWith("8.0.bto")).Layers);
        Assert.Empty(Assert.Single(report.Blocks, b => b.File.EndsWith("4.0.bto")).Layers!);
        Assert.Equal(report.Blocks.OrderBy(b => b.File, StringComparer.Ordinal), report.Blocks);
        string path = Folder("report.json"); report.Write(path);
        Assert.Equal(report.Groups, OutputCostReport.Read(path).Groups);
    }

    [Fact]
    public void GeometryReaderRejectsTruncatedBuffers()
    {
        var bytes = Mesh(); var nif = NifFile.Read(bytes); var shape = nif.Blocks.First(b => b.Type == "BSTriShape");
        // ObjectNet (12), AVObject (60), shape header (40): data size at byte 112.
        BitConverter.GetBytes(uint.MaxValue).CopyTo(bytes, shape.Offset + 112);
        Assert.Throws<InvalidDataException>(() => NifCostReader.Read(bytes));
    }

    [Fact]
    public void ComparisonsOnlySumCommonPathsAndReportSettingsAndUnknownMeasurements()
    {
        var before = new OutputCostReport { Blocks = [new("a", "W", 4, "base", 10, [new("objects", 100, 80, 10)]), new("removed", "Other", 4, "base", 99, null)], Settings = new() { ["grass"] = "0.05" } };
        var after = new OutputCostReport { Blocks = [new("a", "W", 4, "base", 8, [new("objects", 60, 50, 4)]), new("added", "W", 8, "base", 500, null)], Settings = new() { ["grass"] = "0.06" } };
        var delta = OutputCostReport.Compare(before, after);
        Assert.Equal(-40, Assert.Single(delta.CommonBlocks).Triangles); Assert.Equal(-6, delta.CommonBlocks[0].MeshGroups);
        Assert.Single(delta.Settings); Assert.Single(delta.AddedBlocks); Assert.Single(delta.RemovedBlocks); Assert.NotEmpty(delta.Warnings);
        after.Blocks[0] = after.Blocks[0] with { Layers = null };
        Assert.Null(OutputCostReport.Compare(before, after).CommonBlocks[0].Triangles);
    }

    [Fact]
    public void MatchingDependenciesPublishTogetherAndKeepPreviousPackage()
    {
        string textures = Stage("tex", "textures", "textures/lod/tree.dds", "texture");
        var dependency = new OutputDependency("textures", OutputSetReceipt.Read(textures).Stages[0].Files);
        string lod = Stage("lod", "lod", "meshes/terrain/World/objects/World.4.0.0.bto", dependencies: [dependency]);
        Assert.False(OutputManagement.Verify([lod]).Valid); Assert.True(OutputManagement.Verify([lod, textures]).Valid);
        var plan = OutputManagement.Plan([textures, lod], Folder("package")); Assert.True(plan.CanPublish, plan.Summary());
        Assert.Null(OutputManagement.Publish(plan)); Assert.True(OutputManagement.Verify([Folder("package")]).Valid);
        string terrain = Stage("terrain", "terrain", "meshes/terrain/World/World.4.0.0.btr");
        var update = OutputManagement.Plan([terrain], Folder("package")); Assert.True(update.CanPublish, update.Summary());
        string? previous = OutputManagement.Publish(update);
        Assert.True(Directory.Exists(previous)); Assert.Equal(3, OutputSetReceipt.Read(Folder("package")).Stages.Count);
        Assert.Equal(2, OutputSetReceipt.Read(previous!).Stages.Count);
    }

    [Fact]
    public void ChangedTexturesRequireDependentLodRegeneration()
    {
        string textures = Stage("tex", "textures", "textures/lod/tree.dds", "old");
        string lod = Stage("lod", "lod", "PenguLOD.esm", dependencies: [new("textures", OutputSetReceipt.Read(textures).Stages[0].Files)]);
        Stage("tex", "textures", "textures/lod/tree.dds", "new");
        var plan = OutputManagement.Plan([textures, lod], Folder("package"));
        Assert.False(plan.CanPublish); Assert.Contains(plan.Errors, s => s.Contains("matching textures"));
        Assert.Throws<InvalidDataException>(() => OutputManagement.Publish(plan)); Assert.False(Directory.Exists(Folder("package")));
    }

    [Fact]
    public void PartialWorldReplacementRequiresExpandedGenerationScope()
    {
        string target = Stage("package", "lod", "meshes/terrain/Other/objects/Other.16.0.0.bto");
        string incoming = Stage("new", "lod", "meshes/terrain/World/objects/World.4.0.0.bto");
        Assert.False(OutputManagement.Plan([incoming], target).CanPublish);
        var request = new GenerationPipelineRequest(Lod: new(new(), new(Worldspaces: ["World"]), target, Levels: [LodLevel.Lod4]));
        var scope = GenerationScope.Review(request);
        Assert.True(scope.RequiresExpansion); Assert.Contains("Other", scope.Request.Lod!.Scan.Worldspaces!);
        Assert.Contains(LodLevel.Lod16, scope.Request.Lod.Levels!); Assert.Single(request.Lod!.Scan.Worldspaces!);
        Assert.Throws<InvalidDataException>(() => GenerationPipeline.Run(request, Folder("cache")));
        Assert.False(Directory.Exists(Folder("cache")));
    }

    [Fact]
    public void ScopeReviewReportsLegacyStagesAndCoverageWithoutChangingTheirFiles()
    {
        Put("grass", "AnvilLOD.grass.json", "old manifest"u8.ToArray());
        Put("grass", "grass/WorldAx0000y0000.cgid", [1]);
        Put("grass", "grass/WorldBx0000y0000.cgid", [2]);
        Put("textures", "AnvilLOD.textures.json", "old textures"u8.ToArray());
        Put("lod", "AnvilLOD.esm", "old master"u8.ToArray());
        Put("lod", "meshes/terrain/Other/objects/Other.16.0.0.bto", [3]);
        var before = OutputSnapshot.Capture(_root);
        var stages = new GenerationScopeStage[] {
            new("grass", Folder("grass"), ["WorldA"]), new("textures", Folder("textures")),
            new("terrain", Folder("new-terrain"), ["World"]), new("lod", Folder("lod"), ["World"], [LodLevel.Lod4]) };
        var report = GenerationScope.ReviewOutputs(stages);
        Assert.Equal(3, report.Warnings.Count);
        Assert.Contains(report.Warnings, w => w.Contains("Grass cache") && w.Contains(Folder("grass")) && w.Contains("AnvilLOD.grass.json"));
        Assert.Contains(report.Warnings, w => w.Contains("Textures") && w.Contains(Folder("textures")));
        Assert.Contains(report.Warnings, w => w.Contains("Object LOD") && w.Contains(Folder("lod")));
        Assert.True(report.RequiresExpansion);
        Assert.Equal(new[] { "WorldA", "WorldB" }, report.Stages.Single(s => s.Id == "grass").Worldspaces);
        Assert.Contains(LodLevel.Lod16, report.Stages.Single(s => s.Id == "lod").Levels!);
        Assert.Equal(new[] { "WorldA" }, stages[0].Worldspaces);
        Assert.False(Directory.Exists(Folder("new-terrain")));
        Assert.Equal(before.Digest, OutputSnapshot.Capture(_root).Digest);

        using var cancel = new CancellationTokenSource(); cancel.Cancel();
        Assert.Throws<OperationCanceledException>(() => GenerationScope.ReviewOutputs(stages, cancel.Token));
        Assert.Equal(before.Digest, OutputSnapshot.Capture(_root).Digest);
    }

    [Fact]
    public void ScopeReviewAcceptsEmptyAndMissingOutputsAndPreservesGenerationExpansion()
    {
        Directory.CreateDirectory(Folder("empty"));
        var empty = GenerationScope.ReviewOutputs([new("grass", Folder("missing"), ["all"]), new("textures", Folder("empty"))]);
        Assert.False(empty.RequiresExpansion); Assert.Empty(empty.Warnings);
        Assert.False(Directory.Exists(Folder("missing"))); Assert.Empty(Directory.GetFileSystemEntries(Folder("empty")));

        Put("grass", "AnvilLOD.grass.json", [1]);
        Put("grass", "grass/Otherx0000y0000.cgid", [2]);
        var request = new GenerationPipelineRequest(Grass: new(new(), Folder("grass"), Worldspaces: "World"));
        var plan = GenerationScope.Review(request);
        Assert.True(plan.RequiresExpansion); Assert.Single(plan.Warnings);
        Assert.Equal("Other,World", plan.Request.Grass!.Worldspaces);
        Assert.Equal("World", request.Grass!.Worldspaces);
        Assert.Throws<InvalidOperationException>(() => GenerationDestination.Validate(new(), Folder("grass")));
        Assert.Throws<IOException>(() => GenerationScope.ReviewOutputs([new("grass", Path.Combine(Folder("grass"), "AnvilLOD.grass.json"))]));
    }

    [Fact]
    public void CancelledOrStalePlansLeaveDestinationUntouched()
    {
        string target = Stage("package", "lod", "PenguLOD.esm", "old");
        string incoming = Stage("new", "lod", "PenguLOD.esm", "new");
        var before = OutputSnapshot.Capture(target); var plan = OutputManagement.Plan([incoming], target); Assert.True(plan.CanPublish);
        using var cancel = new CancellationTokenSource(); cancel.Cancel();
        Assert.Throws<OperationCanceledException>(() => OutputManagement.Publish(plan, ct: cancel.Token)); before.Verify(target);
        Stage("new", "lod", "PenguLOD.esm", "changed");
        Assert.Throws<IOException>(() => OutputManagement.Publish(plan)); before.Verify(target);
        Assert.Empty(Directory.GetDirectories(_root, ".pengulod-build-*"));
    }

    [Fact]
    public void RefusesUnownedFilesAndEscapingReceiptPaths()
    {
        string incoming = Stage("new", "lod", "PenguLOD.esm");
        Put("package", "user.txt", [1]); Assert.False(OutputManagement.Plan([incoming], Folder("package")).CanPublish);
        var receipt = OutputSetReceipt.Read(incoming);
        receipt.Stages[0].Files.Add("../outside.txt", new string('A', 64)); receipt.Write(incoming);
        Assert.False(OutputManagement.Verify([incoming]).Valid); Assert.False(OutputManagement.Plan([incoming], Folder("safe")).CanPublish);
        Assert.Equal(new byte[] { 1 }, File.ReadAllBytes(Path.Combine(Folder("package"), "user.txt")));
    }

    [Fact]
    public void CancellationDuringPreparationKeepsThePreviousPackage()
    {
        string target = Stage("package", "lod", "PenguLOD.esm", "old");
        string incoming = Stage("new", "lod", "PenguLOD.esm", "new");
        var before = OutputSnapshot.Capture(target); var plan = OutputManagement.Plan([incoming], target);
        using var cancel = new CancellationTokenSource();
        var progress = new InlineProgress(message => { if (message.StartsWith("Preparing package:")) cancel.Cancel(); });
        Assert.Throws<OperationCanceledException>(() => OutputManagement.Publish(plan, progress, cancel.Token));
        before.Verify(target); Assert.Empty(Directory.GetDirectories(_root, ".pengulod-build-*"));
    }

    [Fact]
    public void EqualWorldAndLevelListsCannotHideAMissingWorldLevelPair()
    {
        Stage("package", "lod", "meshes/terrain/A/objects/A.4.0.0.bto");
        Stage("package", "lod", "meshes/terrain/B/objects/B.8.0.0.bto");
        Stage("new", "lod", "meshes/terrain/A/objects/A.8.0.0.bto");
        Stage("new", "lod", "meshes/terrain/B/objects/B.4.0.0.bto");
        Assert.False(OutputManagement.Plan([Folder("new")], Folder("package")).CanPublish);
    }

    [Fact]
    public void LegacyReportsAreNotMistakenForEmptyMeasuredOutput()
    {
        Directory.CreateDirectory(_root); string report = Folder("legacy.json");
        File.WriteAllText(report, "{\"generation\":{\"Triangles\":42}}");
        Assert.Throws<InvalidDataException>(() => OutputCostReport.Read(report));
    }

    [Fact]
    public void ReceiptVerificationRejectsIncompleteAndConflictingOutputs()
    {
        string a = Stage("tex", "textures", "textures/a.dds");
        OutputSetReceipt.Record(a, "textures", "source", OutputSnapshot.Capture(a), complete: false);
        Assert.False(OutputManagement.Verify([a]).Valid);
        string b = Stage("lod", "lod", "textures/a.dds", "other");
        Assert.Contains(OutputManagement.Verify([a, b]).Findings, f => f.Message.Contains("Conflicting"));
    }

    [Fact]
    public void SymlinksAreRejectedWithoutReadingOrChangingTheirTargets()
    {
        if (OperatingSystem.IsWindows()) return;
        string source = Stage("lod", "lod", "PenguLOD.esm");
        File.CreateSymbolicLink(Path.Combine(source, "link"), "/etc/passwd");
        Assert.False(OutputManagement.Verify([source]).Valid);
        Assert.False(OutputManagement.Plan([source], Folder("package")).CanPublish);
        Assert.Throws<IOException>(() => OutputCostReport.Analyze(source));
    }

    [Fact]
    public void PipelineReceiptsIncludeGeneratedTextureDependenciesAndRetainedCosts()
    {
        using var f = new TerrainFixture();
        string lod = Path.Combine(f.Root, "lod"), cache = Path.Combine(f.Root, "cache");
        var request = new GenerationPipelineRequest(Textures: f.Textures.Request,
            Lod: new(f.Game, new(Worldspaces: ["FixtureWorld"], TreeLod: false, GridObjects: false, DynamicLod: false),
                lod, Generate: true, GrassLod: false, SkseDll: SkseDllChoice.None, CleanOutput: false), Preflight: false);
        var first = GenerationPipeline.Run(request, cache); Assert.True(first.Success, first.Error);
        var receipt = OutputSetReceipt.Read(lod); Assert.Contains(receipt.Stages[0].Dependencies, d => d.Stage == "textures");
        Assert.True(OutputManagement.Verify([lod, f.Textures.Output]).Valid);
        Assert.True(File.Exists(Path.Combine(lod, OutputCostReport.FileName)));
        var second = GenerationPipeline.Run(request, cache); Assert.True(second.Success, second.Error);
        Assert.All(second.Journal.Stages, s => Assert.True(s.Reused));
    }

    private sealed class InlineProgress(Action<string> action) : IProgress<string>
    { public void Report(string value) => action(value); }

    [Fact]
    public void CaseChangedDeploymentCanBeVerifiedAndCopiedWithoutChangingSources()
    {
        if (OperatingSystem.IsWindows()) return;
        string stage = Stage("case", "lod", "PenguLOD.esm");
        File.Move(Path.Combine(stage, "PenguLOD.esm"), Path.Combine(stage, "pengulod.esm"));
        File.Move(Path.Combine(stage, OutputSetReceipt.FileName), Path.Combine(stage, OutputSetReceipt.FileName.ToLowerInvariant()));
        Assert.True(OutputManagement.Verify([stage]).Valid);
        var plan = OutputManagement.Plan([stage], Folder("package") + Path.DirectorySeparatorChar);
        Assert.True(plan.CanPublish, plan.Summary()); OutputManagement.Publish(plan);
        Assert.True(OutputManagement.Verify([Folder("package")]).Valid);
        Assert.True(File.Exists(Path.Combine(stage, "pengulod.esm")));
    }

    [Fact]
    public void PreviewCannotWriteItsPlanInsideAnInputOrTheDestination()
    {
        string source = Stage("source", "lod", "PenguLOD.esm");
        var plan = OutputManagement.Plan([source], Folder("package"));
        Assert.Throws<ArgumentException>(() => plan.Write(Path.Combine(source, "plan.json")));
        Assert.Throws<ArgumentException>(() => plan.Write(Path.Combine(plan.Destination, "plan.json")));
        Assert.False(Directory.Exists(plan.Destination));
    }

    [Fact]
    public void PackageUpdatePreservesDestinationModManagerMetadataAndDetectsChanges()
    {
        string source = Stage("source", "lod", "PenguLOD.esm"), destination = Folder("package");
        Directory.CreateDirectory(destination);
        string metadata = Path.Combine(destination, "meta.ini");
        File.WriteAllText(metadata, "installation metadata");
        var plan = OutputManagement.Plan([source], destination);
        // The mod manager may rewrite meta.ini at any time; publication keeps the installed copy instead of refusing.
        File.WriteAllText(metadata, "updated installation metadata");
        OutputManagement.Publish(plan);
        Assert.Equal("updated installation metadata", File.ReadAllText(metadata));
        Assert.True(OutputManagement.Verify([destination]).Valid);
        // Generated files are still guarded: a changed source invalidates the plan.
        var next = OutputManagement.Plan([source], destination);
        File.WriteAllText(Path.Combine(source, "PenguLOD.esm"), "changed");
        Assert.Throws<IOException>(() => OutputManagement.Publish(next));
    }

    [Fact]
    public void ReportExportRejectsSymlinkToInputFile()
    {
        if (OperatingSystem.IsWindows()) return;
        string source = Stage("source", "lod", "PenguLOD.esm");
        string link = Path.Combine(Folder("source"), "export-link.json");
        File.CreateSymbolicLink(link, Path.Combine(source, "PenguLOD.esm"));
        Assert.Throws<IOException>(() => OutputManagement.ValidateReportPath(link, [source]));
    }

    [Fact]
    public void GrassAndTexturePipelineCanRegenerateFoldersWithReceipts()
    {
        using var fixture = new GrassFixture(); using var limits = RunLimits.Enter(2);
        var request = new GenerationPipelineRequest(Grass: fixture.Request, Textures: fixture.Textures.Request,
            Resume: false, Preflight: false);
        string cache = Path.Combine(fixture.Root, "pipeline-cache");
        var first = GenerationPipeline.Run(request, cache); Assert.True(first.Success, first.Error);
        Assert.Contains("tamriel", OutputSetReceipt.Read(fixture.Output).Stages[0].Scope.Worlds, StringComparer.OrdinalIgnoreCase);
        var second = GenerationPipeline.Run(request, cache); Assert.True(second.Success, second.Error);
        Assert.All(second.Journal.Stages, stage => Assert.False(stage.Reused));
        Assert.True(OutputManagement.Verify([fixture.Output, fixture.Textures.Output]).Valid);
    }

    [Fact]
    public void OutputsBelowASymlinkedParentCanBeVerifiedPlannedAndPublished()
    {
        if (OperatingSystem.IsWindows()) return;
        Directory.CreateDirectory(Folder("real"));
        string alias = Folder("alias"); Directory.CreateSymbolicLink(alias, Folder("real"));
        string stage = Path.Combine(alias, "stage"), package = Path.Combine(alias, "package");
        Directory.CreateDirectory(stage); File.WriteAllText(Path.Combine(stage, "PenguLOD.esm"), "fixture");
        OutputSetReceipt.Record(stage, "lod", "source", OutputSnapshot.Capture(stage));
        Assert.Single(OutputSetReceipt.Read(stage).Stages);
        Assert.True(OutputManagement.Verify([stage]).Valid);
        var plan = OutputManagement.Plan([stage], package); Assert.True(plan.CanPublish, string.Join('\n', plan.Errors));
        OutputManagement.Publish(plan);
        Assert.True(OutputManagement.Verify([package]).Valid);
        Assert.Single(GenerationScope.ReviewOutputs([new("lod", stage)]).Stages);
    }

    [Fact]
    public void OutputFolderThatIsItselfASymlinkIsRejected()
    {
        if (OperatingSystem.IsWindows()) return;
        string stage = Stage("stage", "lod", "PenguLOD.esm");
        string link = Folder("stage-link"); Directory.CreateSymbolicLink(link, stage);
        Assert.Throws<IOException>(() => OutputSetReceipt.Read(link));
        Assert.Contains(OutputManagement.Plan([stage], link).Errors, e => e.Contains("symbolic link"));
        Assert.Contains(OutputManagement.Plan([link], Folder("package")).Errors, e => e.Contains("symbolic link"));
    }

    [Fact]
    public void ReceiptWithoutTreeLod4BandIsExtendedWhenRead()
    {
        // 0.6.0-alpha.4 recorded only the requested levels although tree blocks are always LOD4.
        Put("lod", "meshes/terrain/Tamriel/objects/Tamriel.8.0.0.bto", Mesh());
        Put("lod", "meshes/terrain/Tamriel/trees/Tamriel.4.0.0.btt", [1, 2, 3]);
        var requested = new OutputScope(["Tamriel"], [8], ["tamriel:8"]);
        OutputSetReceipt.Record(Folder("lod"), "lod", "source", OutputSnapshot.Capture(Folder("lod")), scope: requested);
        var stage = OutputSetReceipt.Read(Folder("lod")).Stages[0];
        Assert.Contains("tamriel:4", stage.Scope.Bands); Assert.Contains("tamriel:8", stage.Scope.Bands);
        Assert.Equal([4, 8], stage.Scope.Levels);
    }

    [Fact]
    public void ReceiptStillRejectsUncoveredObjectBands()
    {
        Put("lod", "meshes/terrain/Tamriel/objects/Tamriel.4.0.0.bto", Mesh());
        Put("lod", "meshes/terrain/Tamriel/objects/Tamriel.8.0.0.bto", Mesh());
        OutputSetReceipt.Record(Folder("lod"), "lod", "source", OutputSnapshot.Capture(Folder("lod")),
            scope: new OutputScope(["Tamriel"], [8], ["tamriel:8"]));
        Assert.Throws<InvalidDataException>(() => OutputSetReceipt.Read(Folder("lod")));
    }

    [Fact]
    public void ScopeUnionKeepsRequestedEmptyBandsAndWrittenTreeBands()
    {
        var union = OutputSetReceipt.Union(new OutputScope(["Tamriel"], [8, 16], ["tamriel:16", "tamriel:8"]),
            OutputSetReceipt.Scope(["meshes/terrain/Tamriel/trees/Tamriel.4.0.0.btt"]));
        Assert.Equal(["Tamriel"], union.Worlds); Assert.Equal([4, 8, 16], union.Levels);
        Assert.Equal(["tamriel:16", "tamriel:4", "tamriel:8"], union.Bands);
        Assert.Equal(LodLevels.All, LodLevels.Selected([]));
    }

    [Fact]
    public void PartialGrassReplacementRequiresThePreviousWorlds()
    {
        using var fixture = new GrassFixture();
        string previous = Stage("previous", "grass", "grass/WorldAx0000y0000.cgid");
        Stage("previous", "grass", "grass/WorldBx0000y0000.cgid");
        string incoming = Stage("incoming", "grass", "grass/WorldAx0000y0000.cgid");
        Assert.False(OutputManagement.Plan([incoming], previous).CanPublish);
        var request = new GenerationPipelineRequest(Grass: fixture.Request with { OutputFolder = previous, Worldspaces = "WorldA" });
        var plan = GenerationScope.Review(request);
        Assert.True(plan.RequiresExpansion); Assert.Equal("WorldA,WorldB", plan.Request.Grass!.Worldspaces);
        Assert.Equal("WorldA", request.Grass!.Worldspaces);
    }
}
