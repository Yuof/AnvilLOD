# Settings reference

Every option in the desktop, page by page. For a first run, follow the
[user guide](USER-GUIDE.md). The mesh, texture and rule tools are in the
[tools reference](TOOLS.md).

Settings are saved automatically. Defaults are those of a fresh install. A changed setting
applies to the next run; install the new output to see it in game.

## Pages

- [Generation Overview](#generation-overview)
- [Game & resources](#game--resources)
- [Textures](#textures)
- [Terrain](#terrain)
- [Grass cache](#grass-cache)
- [Object LOD](#object-lod)
- [Diagnostics](#diagnostics)
- [Preferences](#preferences)
- [In-game quality controls](#in-game-quality-controls)

A **billboard** is an image of a tree or grass tuft placed on a few flat surfaces.
A **3D LOD model** has more geometry and usually costs more to draw. An **atlas**
combines several textures into one sheet so compatible surfaces can be drawn
together. **Game units** measure distance or size in Skyrim; they are not metres.

## Generation Overview

**Overview** is the run screen. Check the stages you want and set their output
folders. Each **Settings** button opens that stage's page. The folders shown here
and on the stage pages are the same settings.

| Stage | What it generates |
| --- | --- |
| Grass cache | Grass placements for the selected grass worldspaces. |
| Textures | The texture categories selected on Textures. |
| Terrain | Terrain and, when enabled, water LOD. |
| Object LOD | Object, tree and grass LOD using the Object LOD settings. |

The stages run in that order. Give each stage a separate output folder. Newly
generated inputs are passed to later stages automatically. The **Terrain and
object LOD** worldspace field accepts comma-separated editor IDs, such as
`Tamriel, DLC2SolstheimWorld`; blank or `*` includes all worlds with LOD settings.
**Grass cache** has an independent worldspace selection. Textures use the load order.

**Choose…** beside a worldspace field reads the selected game source and lists its
worldspaces with their ID, in-game name, plugin, parent worldspace and LOD grid size. Tick
the ones to generate, or the box for every worldspace. The filter matches any of those
columns, so typing a plugin name such as `arnima` and pressing **Select shown** picks one
mod's worldspaces. Worldspaces without LOD settings are listed last and cannot be ticked
for terrain and object LOD; the grass cache can take any worldspace. The list is read
again each time, so it follows the enabled mods.

**Check setup** checks the selected stages. **Run selected stages** starts them,
or resumes a matching saved run. The run button is disabled when no stages are
selected. Individual stage pages have their own generation button at the bottom
of the window; those buttons run only that stage.

### Presets

**High**, **Balanced** and **Performance** set the values DynDOLOD and TexGen
ship with, for the settings that have a counterpart there. The preset names
DynDOLOD's mesh rules: High, Medium or Low. The texture sizes come from the
**Screen**, as in TexGen and DynDOLOD, which choose them from the game's resolution.
Which outputs are generated, paths, worldspaces and the game source stay as they
are. The activity log lists what a preset changed, and the line under the buttons
says which preset the current settings match. The same three buttons are on
**Object LOD**.

**Screen** is **From the game** by default: the resolution is read from the game's
own settings, SSE Display Tweaks' `Resolution` when one is set, else `iSize H` in
SkyrimCustom.ini or SkyrimPrefs.ini (the profile's, when Mod Organizer 2 keeps
them there). Choose a height when the game's settings are not where PenguLOD
looks, or to generate for another screen.

| Setting | 720p | 1080p | 1440p | 2160p | From |
| --- | --- | --- | --- | --- | --- |
| Stitch base size (Textures) | `128` | `256` | `256` | `512` | TexGen base size |
| Tree world units per pixel (Textures) | `17` | `11` | `8` | `5.5` | TexGen units per pixel |
| Maximum billboard size (Textures) | `512` | `1024` | `1024` | `2048` | TexGen maximum texture size |
| Atlas cell size | `128` | `256` | `256` | `512` | DynDOLOD max tile size full |
| Maximum standalone LOD texture size | `512` | `1024` | `1024` | `2048` | DynDOLOD max tile size LOD |

At 4320p TexGen uses a base size of `1024` and billboards up to `4096`; PenguLOD's
largest atlas cell is `512` and its largest billboard `2048`.

These are the same in every preset:

| Setting | Value | From |
| --- | --- | --- |
| Minimum tree height / Minimum grass height (Textures) | `256` / `32` | `TexGen_SSE.INI` |
| Unplaced tree resolution scale (Textures) | `1.7` | `TexGen_SSE.INI` |
| Tree ambient / direct light (Textures) | `0.55` / `1.35` | TexGen tree billboards |
| Trunk ambient / direct light (Textures) | `1.5` / `0.5` | TexGen rendered billboards |
| PBR scale (Textures) | `0.65` | TexGen |
| Samples per cell side (Occlusion) | `2` | DynDOLOD occlusion quality 2 |
| Visibility radius (Occlusion) | `100` | `DynDOLOD_SSE.ini` |
| Observer height offset (Occlusion) | `0` | `DynDOLOD_SSE.ini` `OcclusionHeight` |

**DynDOLOD defaults** is the state of a new DynDOLOD and TexGen: Balanced
(DynDOLOD starts on its Medium rules), and what the two have ticked. It turns on
tree billboards, dynamic and animated grid objects and `Occlusion.esp`, and the
stitched, tree and trunk textures. It turns off 3D tree LOD, grass billboard LOD,
LOD 32, candle and glow rules, window glow, parent-to-city copies and grass
billboard textures. Terrain underside and seasonal LOD stay as they are: DynDOLOD
ticks them by what is installed.

PenguLOD's own defaults are not one of the presets: a new setup has a smaller
billboard limit and minimum grass height than TexGen. Settings without a
counterpart in DynDOLOD or TexGen, such as grass density, triangle budgets and
terrain sizes, are left as they are. Regenerate the stages whose settings changed;
changed textures need object LOD regenerated too.

A saved preset holds every generation setting on Textures, Terrain, Grass cache
and Object LOD, including which outputs are generated. It holds no path, worldspace
selection, game source, run option or preference, and not **SKSE DLL installation**
or **ESL record limit**, so a preset from another setup is safe to load.

| Control | What it does |
| --- | --- |
| Saved presets, **Load preset**, **Delete preset** | Applies or removes a preset saved by name. |
| **Save current settings** | Saves the generation settings under the name in the box. A preset of the same name is replaced. |
| **Load preset file…** | Applies a preset file from anywhere. An exported settings file works too; only its generation settings are taken. |
| **Open presets folder** | The folder of the saved presets, `presets` beside the settings file. Copy a file in or out to share a preset. |
| **Import DynDOLOD settings…** | Reads a preset saved by DynDOLOD or TexGen and sets the PenguLOD settings that mean the same. |

A saved preset is not the file that **Export settings…** writes and the command
line reads with `--settings`: that file also holds the paths and the game source.

**Import DynDOLOD settings…** takes a file from `Edit Scripts\DynDOLOD\Presets` in
the DynDOLOD folder. The activity log lists what changed and which choices have no
PenguLOD setting.

| From a DynDOLOD preset | PenguLOD setting |
| --- | --- |
| Low / Medium / High | Mesh rules preset |
| Level 32 | LOD 32 |
| Tree LOD, Ultra | Tree billboards, 3D tree LOD |
| Dynamic LOD | Dynamic objects, Animated grid objects |
| Occlusion data and its quality | Generate Occlusion.esp, Samples per cell side (quality 1, 2, 3 as `1`, `2`, `4`) |
| Max tile size LOD | Maximum standalone LOD texture size |
| Max tile size full | Atlas cell size, at most `512` |
| Grass LOD and its density | Grass billboard LOD, Grass density |
| Terrain underside | Terrain underside |
| Seasons | Seasonal LOD |
| Candles, FXGlow | Candle rules, Glow effect rules |
| Windows | Night-time window glow |
| Parent > Child | Parent-to-city copies |
| The ticked worldspaces | Worldspaces |

| From a TexGen preset | PenguLOD setting |
| --- | --- |
| Stitched and its base size | Stitched object textures, Stitch base size |
| Tree, HD tree | Tree billboards, HD front and side billboards |
| Grass, HD grass | Grass billboards, HD front and side billboards |
| Rendered billboards | Hybrid tree trunk textures |
| Billboard max size | Maximum billboard size |
| Units per pixel (stored in tenths) | Tree world units per pixel |
| Tree and rendered-billboard direct and ambient light | Tree and trunk light |
| Rendered PBR scale | PBR scale |

The billboard tile size, brightness offsets, underside quality and height, the
grass mode, TexGen's minimum texture size and its rendered object textures are not
imported.
The preset's mesh rules are not imported either: PenguLOD reads DynDOLOD's rule
files itself. To use the preset's own rules, choose the preset as **Custom rule
file** on **Game & resources**.

### Run options

| Setting | What it does |
| --- | --- |
| Check setup before generation | Checks missing inputs, output conflicts and other blocking problems. On by default. |
| Reuse completed stages | Reuses successful stages when settings, inputs and output checks match. On by default. |
| Create mod manager ZIPs | Off by default. After all selected stages succeed, writes a ZIP beside each selected output, including reused stages. Install the ZIP directly in your mod manager. Archives keep the Data-relative layout, receipts and runtime INI. MO2’s meta.ini stays in the output folder. A preview ZIP contains only the preview output. Later runs replace ZIPs created by PenguLOD. |
| Keep existing worlds and levels | Expands a partial run when needed to preserve the current output's coverage. Off by default. **Review output scope** shows the additional work. Use a new folder for an isolated test. |
| Previous outputs to keep | How many replaced copies of each output are kept beside it, in folders with a `.previous-` suffix. 1 by default. 0 keeps none. |
| Days to keep previous outputs | A previous output is removed this many days after it was replaced, when a run starts or PenguLOD opens. 14 by default. 0 sets no limit. |
| Verify all source files | Reads every source asset instead of checking sizes and modification times for large assets. Off by default. |

**Export run configuration** saves the selection for the [CLI](CLI.md).
**Open saved job** opens the run's records. Results show stage status, reuse,
generation time and verification time. Detailed timings remain in the run report.

## Game & resources

These inputs are shared by all generation stages.

| Setting | What it does |
| --- | --- |
| Source | **Mod Organizer 2** reads an MO2 instance and its enabled mods. **Data folder / Vortex** reads the deployed game files. |
| Game edition | Choose **SE / AE** or **VR**. |
| Mod Organizer 2 instance | The folder containing `ModOrganizer.ini`, or an Amethyst Mod Manager staging folder. |
| Profile | The profile to read. Blank uses the selected instance profile. **Read profiles** fills the list. |
| Game / Data folder | For a deployed installation, choose the game folder or its `Data` folder. |
| plugins.txt | The enabled-plugin list for a deployed installation. An empty file is valid for a vanilla game. |
| Primary resource folder (optional) | Recipes, rules and render models outside enabled mods. Usually the DynDOLOD program folder, the one that holds `DynDOLODx64.exe`; not the DynDOLOD Resources mod, which belongs in the mod manager. See [resource packs](RESOURCE-PACKS.md). |
| Additional resource folders · one per line | Later external folders take precedence over earlier ones. Enabled mods take precedence over external packs. |
| Custom rule file | An optional override file for object LOD rules. |

### Amethyst Mod Manager

An Amethyst staging folder (`~/Games/Amethyst/<game>`, with `mods`, `overwrite`, `profiles` and
`Root_Folder`) is read like an MO2 instance, from its files, without Amethyst deploying it.

- The game folder and Wine prefix come from Amethyst's settings for the game
  (`~/.config/AmethystModManager/games/<game>/paths.json`, or the Flatpak's config folder).
  **Game folder override** and **Wine / Proton prefix** replace them.
- Without a profile chosen, the profile Amethyst has open is read.
- After an Amethyst deploy, the game's own files are read from `Data_Core`, where the deploy
  moved them, not from the deployed Data folder.
- Each profile's mod list, plugin order and `profile_state.json` apply: mods locked on (`*`),
  profiles with their own mods folder, a top-level `Data` folder in a mod, folders promoted
  with **Top Level**, files set to **Disable** or **Root**, and profile INI files.
- Mods under a separator that deploys to a custom folder are left out, with a warning.
- Not applied: Amethyst's custom routing rules and the per-profile game folder or prefix of a
  non-default profile.

Put PenguLOD's output folders in the staging folder's `mods` folder, then enable them in
Amethyst.

### Advanced source paths

Leave these blank when the normal source selection works.

| Setting | What it does |
| --- | --- |
| Wine / Proton prefix | On Linux, resolves Windows drive letters stored by the mod manager. Choose the game's `pfx` folder or its containing compatdata folder. |
| Game folder override (MO2) | Replaces the game location saved in the instance. Shown only for a Mod Organizer 2 source and kept separately from the Data-folder path, so **Detect Steam installation** never changes it. The section opens automatically when an override is set. |
| Mods folder override | Replaces the instance's mod-storage location. |
| Profiles folder override | Replaces the profile location. |
| Overwrite folder override | Replaces the instance's Overwrite location. |
| Skyrim.ini override | Uses a specific game INI. |

**Scan load order** checks object and tree coverage and opens **Scan results**.
It does not generate output. **Scan results** also contains resource sources,
missing models and tree geometry counts.

## Textures

Texture generation reads the selected load order. Overview's worldspace selection
does not limit it. Changes here normally need **textures, then object LOD** to be
regenerated and installed together. Each texture run replaces that folder's
generated set, so keep all the categories you want selected.

### Inputs and categories

| Setting | What it does |
| --- | --- |
| Texture output | Destination for the generated texture mod. Keep it separate from object LOD output. |
| Use generated textures for LOD | Makes later LOD jobs read this folder. You must still install it as a mod for the game. |
| Stitched object textures | Builds object texture sheets from supplied copy and stitching recipes. On by default. |
| Tree billboards | Renders distant tree images from the winning tree models. On by default. |
| Grass billboards | Renders grass images needed by grass billboard LOD. Off by default. |
| Hybrid tree trunk textures | Renders trunk images aligned to installed hybrid tree LOD models. On by default; requires matching render resources and LOD models. This is separate from authoring new native hybrid trees. |
| Rendered object textures (experimental) | Uses supported object templates to render new LOD textures. Off by default. Unsupported rendering can retain a valid supplied texture pair, with a warning. |

### Material calibration

These controls adjust the appearance baked into rendered textures. PBR means
physically based rendering; use its calibration controls for PBR source materials.
Keep defaults for the first comparison, then adjust one control at a time.

| Setting | What it does |
| --- | --- |
| Bake source normal maps | Carries fine surface shading from the source model into the render. On by default. |
| Calibrate PBR albedo | Adjusts source textures already identified as PBR albedo for the distant shader. On by default. |
| PBR scale | Brightness scale for calibrated PBR colour. Default `0.65`; lower is darker. |
| PBR gamma | Adjusts PBR midtones. Default `1.15`; higher darkens midtones, lower brightens them. |
| PBR occlusion strength | Amount of shading taken from the PBR ambient-occlusion map. Default `0.5`; `0` ignores it, `1` uses its full effect. |
| Tree ambient light / Tree direct light | Light for tree billboards. Billboards are lit from straight above: ambient reaches every surface, direct light adds to the surfaces that face up. Defaults `0.6` and `1.35`; TexGen's are `0.55` and `1.35`, which the presets set. More ambient brightens the whole tree; more direct light brightens the tops of crowns and branches. |
| Trunk ambient light / Trunk direct light | The same for hybrid tree trunk textures. Defaults `1.5` and `0.5`, as in TexGen; bark faces sideways and gets almost no direct light, so its ambient part is high. |
| Grass ambient light / Grass direct light | Light for grass billboards. Grass is lit softly from the front and above, on both sides of a blade. Defaults `0.7` and `0.3`. |

### Quality

| Setting | What it does |
| --- | --- |
| HD front and side billboards | Gives crossed tree and grass cards different front and side images. On by default. Can improve silhouettes and add drawing cost compared with sharing one image. |
| Size tree textures for the largest placed reference | Gives trees that are placed at a large scale enough texture detail, up to the maximum size. On by default. |
| Unplaced tree resolution scale | Resolution multiplier for trees without a placed reference to measure. Default `1`. Changes texture detail, not the tree's size in game. |
| Grass texture layout | **Auto** detects ordinary or packed grass textures. Use **Basic** or **Packed** only to correct detection for the grass rendered by this job. |
| Complex grass detection threshold | Sensitivity used by Auto layout detection. Default `0.1`; normally leave it alone and use the layout override for a known mismatch. |
| Stitch base size | Base texture resolution for recipes and rendered objects. Default `256`; recipes can combine it into a larger sheet. Higher values use more texture memory. |
| Maximum billboard size | Caps the width and height of rendered billboards. Default `512`. Higher values help large trees but use more texture memory. |
| Tree world units per pixel | Detail per pixel of tree billboards before the size cap. Default `6`, which gives about the image sizes TexGen makes; lower values produce sharper, larger textures. |
| Trunk world units per pixel | The same for hybrid tree trunk textures. Default `4`, which gives the image sizes TexGen makes. |
| Grass world units per pixel | The same for grass billboards. Default `2`, which gives a typical tuft a 64 x 32 image; grass is around 100 units wide, so it needs a much lower value than trees. |
| Brightness multiplier | Overall generated-texture brightness. Default `1`; below `1` darkens, above `1` brightens. |
| Minimum tree height | Skips billboard rendering for trees shorter than this height in game units. Default `256`. |
| Minimum grass height | Skips billboard rendering for grass shorter than this height in game units. Default `16`. |
| Model path filter | Restricts billboards and rendered objects to matching paths for a preview. Stitching still processes all matching recipes. Leave blank for a complete output. |

Supplied billboard rules can override automatic sizing and minimum-height filters.
Use a separate folder for a filtered preview; it is not a complete texture mod.

**Generate textures** runs only this stage. Select **Textures** and **Object LOD**
on **Overview** to run both. After a successful run, select a written or retained
result and choose **Preview selected texture** to inspect it.

## Terrain

Terrain uses Game & resources and the worldspaces shared with Object LOD. These settings affect the distant
landscape, separately from the object settings. Regenerate terrain after changing
them; also regenerate object LOD when its terrain input changes.

### Output and coverage

| Setting | What it does |
| --- | --- |
| Terrain output | Destination for the terrain mod. Keep it separate from the other outputs. |
| Fill missing landscape from existing terrain LOD | Uses existing terrain tiles where source landscape is unavailable. On by default. |
| Fill uncovered land at the default height | Enabled by default. Fills uncovered terrain at the worldspace default height. In worlds with their own landscape, recorded exterior cells with no landscape geometry use that height and the default landscape material. Texture-only LAND paints its layers and vertex colours over that surface. Adjoining LAND supplies the shared edge. Unrecorded cells can use existing terrain meshes. Turning this off restores mesh fallback in empty cells and stops generation on uncovered gaps. |
| Use the default texture for missing landscape textures | Paints layers whose texture is not installed, or whose record cannot be resolved, with the default landscape texture and reports them. On by default. Off: the run stops before the first tile and lists every missing texture. |
| Generate seasonal terrain from Seasons of Skyrim swaps | Builds seasonal variants from installed swaps. Off by default. This is the same switch as **Seasonal LOD** in Object LOD. |
| Winter / Spring / Summer / Autumn | The seasons to generate, all on by default. The same choice as the **Seasonal LOD** season boxes in Object LOD. |
| Generate water LOD | Builds distant water surfaces. On by default. |
| Use generated terrain for object LOD | Makes object LOD use this terrain output, including for hidden-geometry removal. A pipeline that generates both stages passes it on automatically. |

### Textures and materials

| Setting | What it does |
| --- | --- |
| Texture size | Size of terrain texture tiles. Default `512`. Use a power of two from `64` to `2048`; higher values use more texture memory. |
| Brightness | Terrain texture brightness multiplier. Default `1`; lower darkens distant ground. |
| Vertex colour strength | How strongly the landscape's painted colours affect the result. Default `1`; `0` ignores them. |
| Texture repeats per cell | How often the landscape texture pattern repeats. Default `24`; higher makes the pattern appear smaller. |
| Edge skirt depth | Extends terrain edges down to hide gaps between detail levels. Default `512` game units; `0` disables skirts. |
| Source normal strength | Strength of fine shading from landscape normal maps. Default `1`; `0` uses terrain slope alone. |
| Calibrate PBR albedo | Adjusts identified PBR landscape colour for distant terrain. On by default. |
| Look for textures/pbr equivalents | Searches for PBR replacements for ordinary landscape textures. Off by default. Enable only when the game uses those PBR materials. |
| PBR scale | Brightness scale for calibrated PBR terrain. Default `0.65`; lower is darker. |
| PBR gamma | PBR terrain midtone adjustment. Default `1.15`; higher darkens midtones. |
| PBR ambient occlusion | Amount of source ambient-occlusion shading. Default `0.5`; `0` ignores it, `1` uses its full effect. |

### Terrain shadows

| Setting | What it does |
| --- | --- |
| Export Community Shaders heightmaps | Creates terrain-height textures for Terrain Shadows. On by default. Requires complete rectangular height coverage. Keep these generated DDS files loose when installing. |
| Maximum heightmap dimension | Caps heightmap resolution. Default `8192`; higher uses more memory and retains finer terrain detail. |

**Generate terrain** runs this stage alone. **Open terrain output** opens its
folder. Generating heightmaps does not change the game's shader settings.

## Grass cache

A grass cache records placements. Grass billboard textures and distant grass LOD
are separate outputs. The bundled generator creates the cache without launching
Skyrim; install it as a mod and keep the appropriate NGIO setup for the game.
The bundled generator is for Skyrim SE and AE only. For Skyrim VR, make the cache in
game with NGIO and leave **Use generated grass cache for LOD** off.

| Setting | What it does |
| --- | --- |
| Grass cache output | Destination for the cache mod. PenguLOD creates its `grass` subfolder. |
| Worldspaces | `all`, or world editor IDs separated by commas. Independent of the terrain and object LOD worldspaces. |
| Use generated grass cache for LOD | Makes later LOD jobs read the cache PenguLOD generated in this output folder. Turned on after a complete grass cache run. Turn it off to use a cache installed as a mod, such as one made in game with NGIO: grass LOD then reads `grass\*.cgid` from the enabled mods. |
| Placement | **Smooth** blends placement across cell and texture boundaries. **Vanilla** follows the game's placement style. Default Smooth. |
| Collision rejection | Prevents grass growing through obstructing geometry. **Auto** selects an available method; **CPU** uses the bundled method. **GPU** requires a compatible external FasterNGIO build. |
| Seasons | **Auto** detects seasonal configuration; **On** requests seasonal cache generation; **Off** generates the ordinary cache. Independent of the Seasonal LOD switch. |
| Small-area preview | Generates a limited test area in one selected worldspace. Off by default. Use a separate output; a preview cannot serve as the complete cache for a full LOD run. |
| Cell X | Horizontal cell coordinate at the centre of the preview. |
| Cell Y | Vertical cell coordinate at the centre of the preview. |
| Radius in cells | Preview extent around the centre. `0` is one cell; default `1` is a 3 × 3 area. |

### Advanced grass settings

| Setting | What it does |
| --- | --- |
| FasterNGIO executable override | Uses an external compatible grass generator. Leave blank to use the bundled one. |
| GrassControl.ini override | Uses a specific NGIO configuration instead of the one found in the selected profile. |
| Minimum grass size | Placement-density control: lower values produce denser grass. Default `0` uses the profile's setting. Despite the name, it does not set blade height. |
| Writer threads | Number of workers writing cache files. Default `1`; increasing it can help on fast storage but does not add placement workers. |
| Use visible geometry for rejection (experimental) | Checks visible model surfaces as well as the normal collision data. Off by default; can avoid more intersections but takes more work. |

Use **Preferences → Worker threads** for general processing parallelism. Grass
cache generation currently supports SE/AE, not VR. Changing the cache settings
does not change game or NGIO configuration files.

**Generate grass cache** runs this stage alone. Select multiple stages on
**Overview** to run them together.

## Object LOD

These settings govern object LOD, including its trees and grass. Open a settings
group or use **Find a setting…** to search labels and help text. Resource folders
and the custom rule file are on **Game & resources**.

| Setting | What it does |
| --- | --- |
| Object LOD output | Destination for object, tree and grass LOD. Separate from the other stages' output. |
| Worldspaces | Shared with Terrain and Overview. Accepts worldspace IDs or `*` for all worlds. |
| Clear previous output before generation | Rebuilds the output without reusing previous blocks. Off by default. |

**Generate object LOD** runs this stage alone. **Scan load order** checks coverage
and opens **Scan results** without generating output.

### Presets

**High**, **Balanced** and **Performance** are the presets described under
[Overview](#presets). They also set texture settings.

| Button | What it does |
| --- | --- |
| Objects only | Returns every option on this page to its default, then turns off tree and grass LOD, Community Shaders grass, dynamic/grid objects, native grid objects, Animated Ships support and missing-billboard rendering. |
| Reset options | Returns every option on this page to its default, including High mesh rules. Terrain's seasonal switch is shared with this page and resets too. |

### Objects

| Setting | What it does |
| --- | --- |
| Mesh rules preset | Chooses **Low**, **Medium** or **High** entries from available mesh rules. Higher usually includes more detail or objects; the supplied rules determine the difference. Default High. |
| LOD 4 | Generates the nearest object LOD band. On by default. |
| LOD 8 | Generates the next object LOD band. On by default. |
| LOD 16 | Generates distant object LOD. On by default. |
| LOD 32 | Generates world-map object blocks where supported. On by default. |
| Map object mesh | `-2` is Auto, including detection of A Clear Map of Skyrim. `-1` uses only explicit LOD32 rules. `0`, `1` or `2` supplies that model level when a rule has no LOD32 choice. |
| Remove buried triangles | Removes model surfaces hidden below terrain. On by default; generally reduces drawing cost without a visible loss. |
| Remove underwater triangles | Removes surfaces entirely below water. On by default; requires Remove buried triangles because they use the same terrain check. |
| Match full-model textures | Matches alternate textures and snow variants to the full objects. On by default. A model whose textures cannot be mapped keeps its supplied LOD textures and produces a warning. |
| Repair non-opacity alpha | Creates opaque LOD texture copies for solid surfaces whose source alpha has another purpose. On by default; helps prevent unintended transparency. |
| Detailed ships | Uses simplified full ship models at LOD4/8. On by default, off in Balanced; adds detail and geometry. |
| Object brightness | Multiplies object LOD colour. Default `1`; lower darkens it. Source textures are left intact. |
| Ice inset | Moves glacier LOD surfaces inward to reduce overlap with nearby full models. Default `6` game units; `0` disables it. |
| Fit mountain surfaces | Fits mountain LOD surfaces during the transition. On by default; needs a positive Mountain inset. |
| Mountain inset | Inward adjustment for mountain LOD. Default `12` game units. Too much can make transitions visible. |
| Other object inset | Inward adjustment for buildings, walls and rocks at LOD4/8. Default `0`, disabled. |
| Snow shader | `0`: HD snow at LOD4; `1`: plain snow everywhere; `2`: HD snow everywhere. Default `0`. |
| Snow coverage | `0`: follow mesh-painted coverage; `1`: full snow coverage; `2`: full coverage with lighter colour. Default `1`. |

The LOD numbers are distance bands, not view-distance sliders. Keep all levels for
a complete output. The game controls when each level is shown.

### Automatic object LOD

| Setting | What it does |
| --- | --- |
| Build missing object LOD models | Creates missing model levels requested by active rules. Off by default. Installed LOD models and exclusions take priority. Can substantially increase scenery coverage and drawing cost. |
| LOD 4 object triangle budget | Maximum triangles per newly generated near model. Default `2500`; a model that cannot fit the budget is skipped at that level. |
| LOD 8 object triangle budget | Limit for newly generated middle-distance models. Default `1000`; cannot exceed the nearer level's budget. |
| LOD 16 object triangle budget | Limit for newly generated far models. Default `400`; also used for a requested level 3 model. |
| Minimum object size | Skips automatic generation for models whose largest dimension is below this many game units. Default `128`; increasing it excludes smaller objects. |
| Object reduction multiplier | Amount of simplification. Default `1`; lower retains more detail, higher allows more reduction. Triangle budgets still apply. |

These limits apply to newly generated source models, not the whole world or all
installed LOD models. Many copies of a modest model can still be expensive.

### Trees

| Setting | What it does |
| --- | --- |
| Tree billboards | Enables tree LOD from installed or rendered billboards. On by default; keep enabled when using 3D trees too. |
| Render missing billboards | Creates tree billboards from full models when no suitable billboard is installed. On by default. |
| Tree brightness | Multiplies tree LOD colour. Default `1`; lower darkens trees. |
| 3D tree LOD | Uses matching 3D tree models in the nearest LOD band. Off by default. Improves tree shape but can add considerable geometry and drawing cost. |
| 3D trees at LOD 8 | Extends 3D trees into the next band. Off by default; usually a larger cost than limiting 3D trees to LOD4. Farther bands use billboards. |
| Allow plain-name tree models | Accepts models matched by name without an exact source-model match. Off by default; enable only when those models suit the installed tree replacer. |
| Prefer named tree LOD | Gives explicitly named LOD meshes priority over exact source-model matches. Off by default. |
| Build missing 3D tree models | Simplifies full trees when a matching installed LOD model is missing. On by default, but requires 3D tree LOD. Trees that cannot meet the limits use billboards. |
| Author native hybrid trunks | For suitable generated trees, replaces the trunk with aligned images while keeping a reduced 3D crown. Off by default. Installed hybrid models take priority. |
| Maximum native trunk texture size | Resolution cap for newly authored trunk images. Default `512`; higher uses more texture memory. |
| Native trunk world units per pixel | Detail of newly authored trunk images before the cap. Default `2`; lower means higher resolution. |
| Reduce redundant leaf cards | Removes overlapping foliage surfaces from selected 3D trees while limiting visible gaps. On by default. |
| Tree geometry target (%) | Percentage of source triangles to aim to retain. Default `65`; lower requests stronger reduction. Coverage limits can retain more. `100` reduces only as needed for the triangle budget. |
| LOD 4 foliage coverage loss (%) | Allowed loss of foliage coverage in sampled near views. Default `1`; higher permits more thinning. `0` removes only redundant coverage. |
| LOD 8 foliage coverage loss (%) | Same limit for the farther 3D band. Default `3`. |
| LOD 4 tree triangle budget | Maximum triangles per near LOD tree model. Default `4000`; `0` removes the cap. Trees that cannot fit within the coverage limits use billboards. |
| LOD 8 tree triangle budget | Maximum triangles per far LOD tree model. Default `1600`; `0` removes the cap. |
| LOD 4 trunk error | Allowed shape deviation when reducing near trunks, in game units. Default `4`; higher permits more simplification. |
| LOD 8 trunk error | Allowed deviation for far trunks. Default `24`. |
| Trees on world map | When using 3D tree LOD, adds billboard versions of those trees to the world map. On by default. |

Tree simplification and triangle budgets apply to selected 3D tree models,
including installed LOD assets. Native hybrid trunk controls apply only when
authoring a missing model. New trunk textures are included in the object LOD
output; original source files remain unchanged.

### Grass LOD

| Setting | What it does |
| --- | --- |
| Grass billboard LOD | Builds distant grass from a cache and grass billboards. On by default; both inputs must be available. |
| Grass density | Fraction of cached placements kept for billboard LOD. Default `0.08` means 8%; Balanced uses `0.05`. Lower reduces distant grass density and cost. |
| Grass size | Scale of retained billboard tufts. Default `1`; larger tufts cover more ground but can overlap more. |
| Grass tip brightness | Brightness at tuft tips. Default `0.3`; lower darkens the upper grass. Distant grass has none of the shading real grass gets from its neighbours, so values near `1` look far too bright. |
| Grass root brightness | Brightness at tuft bases. Default `0.18`; lower darkens the roots. |
| Community Shaders grass | Generates simpler grass meshes when the Grass Optimizations feature is installed. On by default. This is separate from billboard grass and the game's shader settings. |
| Leave grass to Grass Optimizations | With the Grass Optimizations feature installed, leaves billboard grass out of the LOD blocks, as AnvilLOD does by default. The feature's LOD meshes only cover the game's grass distance, so beyond it there is no grass unless you extend the grass distance. Off by default. `--cs-grass-only` on the command line. |

Changing Grass density does not rebuild or thin the source cache. It only changes
the grass included in this LOD output.

### World and runtime

| Setting | What it does |
| --- | --- |
| Dynamic objects | Generates LOD that can follow supported quest or enable-state changes. On by default; needs the PenguLOD SKSE plugin in game. |
| Animated grid objects | Includes nearby distant animations such as windmills, waterfalls and fires. On by default. Uses the SKSE plugin unless supported by game references. |
| Use game references for grid objects | Writes supported animated objects to `PenguLOD.esp` so the game can display them. On by default. |
| Use game references for effects | Writes supported fires, torches and streams to effects plugins. Off by default. |
| Animated Ships support | Supports the Animated Ships mod. On by default; requires that mod and Use game references for grid objects. |
| Parent-to-city copies | Makes suitable outside-world objects visible from walled cities using the SKSE controller. Off by default. |
| Include child worldspaces | Includes walled-city scenery in the surrounding world's LOD. On by default. |
| Night-time window glow | Adds nighttime windows using installed glow models and the SKSE controller. Off by default. |
| Candle rules | Loads additional supplied candle rules. Off by default; needs the corresponding resources. |
| Glow effect rules | Loads additional supplied fire and light-glow rules. Off by default; needs the corresponding resources. |
| Water stand-ins | Includes lit replacement surfaces for supported streams and ponds. Off by default. Separate from Terrain's water LOD. |
| Seasonal LOD | Builds variants using installed Seasons of Skyrim swaps. Off by default. Shared with Terrain's seasonal switch; grass-cache seasons are selected separately. |
| Seasonal LOD: winter / spring / summer / autumn | With Seasonal LOD on, the seasons to generate. All on by default. A season left out gets no seasonal terrain, object, tree or grass LOD and shows the normal LOD in game. Shared with the Terrain page; the grass cache stage is not affected. See [seasons](SEASONS.md#generate-only-some-seasons). |
| Strict seasonal swaps | Stops generation when a seasonal INI names a record that is not in the load order. Off by default: such lines are skipped and reported, as the game does. |
| Include initially disabled objects | Includes objects initially disabled by plugins. Off by default. Enabling it can bake unwanted removed objects into LOD. |
| Include enable-parented objects | Includes objects whose visibility is controlled by another reference. On by default. |
| SKSE DLL installation | **None** means you install the SKSE plugin yourself; it does not turn off runtime features. **Auto** or a named version copies a matching DLL into the output when one is available. The generator packages do not include the DLL. |
| ESL record limit | **Auto** detects the game's limit. `2048` is the older limit; `4096` requires Skyrim 1.6.1130 or newer. Normally leave Auto. |
| Large-reference master | Writes additional eligible large references to `PenguLOD.esm`, allowing full models to remain visible farther away. Off by default; can add drawing cost. No master is needed when there are no additional eligible entries. |
| Flag large-reference master as ESL | Uses a light plugin slot when the generated master fits. On by default. |

Disable previous generated object LOD mods, including their plugins, before a new
generation. The runtime features need the [SKSE plugin](PROVENANCE.md#game-runtime).

### Object atlases

| Setting | What it does |
| --- | --- |
| Pack object texture atlases | Combines compatible object textures into sheets so more surfaces can be drawn together; textures used in the same places share a sheet. Off by default. Unsupported surfaces keep separate textures, and so does a surface the texture repeats over when cutting it at tile edges would add more than a tenth to its triangles. |
| Atlas cell size | Texture detail allotted to each atlas entry, including its border. Default `256`; smaller values use less texture space but may blur surfaces. |
| Optimize object LOD textures | Creates compressed, size-limited LOD copies for surfaces outside atlases. Off by default. Leaves full-model source textures unchanged. |
| Maximum standalone LOD texture size | Resolution cap for those separate LOD copies. Default `1024`; smaller values save texture memory but can soften large or repeating surfaces. |

Atlas and standalone-texture changes rebuild the selected object blocks. Smaller
files or fewer texture groups do not guarantee higher FPS: visible geometry,
transparency and the rest of the scene also matter. Compare the same viewpoint
before lowering several quality controls together.

### PBR and terrain additions

| Setting | What it does |
| --- | --- |
| PBR object LOD | Uses suitable PBR albedo textures and generated equivalents for object LOD. Off by default. Enable when they match the materials used by the game. |
| PBR brightness | Multiplier on object PBR conversion brightness. Default `1`; separate from the Textures and Terrain calibration. |
| PBR texture size | Maximum side length for converted object PBR textures. Default `512`. |
| PBR waterfalls | Selects full models for PBR-patched waterfalls. Independent of PBR object LOD; enable it only when the installed waterfall models need it. |
| Terrain underside | Adds a lower terrain surface for volumetric lighting. Off by default; this does not generate the landscape LOD itself. |
| Underside sample step | Spacing used for that surface. Default `16`; smaller values add geometry. `8` is the finest step; presets saved with `4` load as `8`. |

### Occlusion

Occlusion tells the game which distant blocks terrain hides from a location. This
feature is experimental. Install its plugin last and check hills and valleys for
scenery disappearing too early. A plugin from 0.6.0-beta.2 or earlier hides scenery
that is in view; [generate it again](TROUBLESHOOTING.md#objects-and-trees-are-missing-from-nearby-hills-but-the-terrain-is-there).

| Setting | What it does |
| --- | --- |
| Generate Occlusion.esp | Builds the visibility plugin. It also gives statics without object bounds the bounds of their model, so the game does not hide them in loaded cells. Off by default. |
| Cells to update | Which cells get occlusion data. Default **DynDOLOD**: the modes DynDOLOD uses for each worldspace. See below. |
| Visibility radius (cells) | Maximum distance considered visible. Default `100`; reducing it can cut off distant scenery. |
| Block clearance | Height terrain must rise above the viewing line before it hides a block. Default `3072` game units; higher hides fewer blocks. |
| Parent clearance | The corresponding allowance for larger 8- and 16-cell blocks. Default `3072`. |
| Samples per cell side | Number of test positions along each side of a cell. Default `2`; higher checks more positions and takes longer. |
| Observer height offset | Raises the test viewpoint by this many game units. Default `0`; useful when checking visibility from elevated positions. |
| Parent target points | Number of high points tested on larger blocks. Default `32`; more takes longer and can find additional visible areas. |
| Block target points | Number of target points tested on ordinary blocks. Default `32`; `0` tests every available point. |
| Observer sample points | Number of observer positions used. Default `0` tests every available position; a cap reduces checking work. |

**Cells to update** takes DynDOLOD's occlusion modes. A mode is **All**, or any of:

- `-TVDT` or `+TVDT`: only cells without occlusion data, or only cells that already have it. An `Occlusion.esp` from an earlier run does not count.
- `-Flat`: not cells whose landscape is perfectly flat.
- `+Border`: only cells linked to a region with the Border Region flag, which is the playable area. A worldspace without such a region gets nothing.

**DynDOLOD** uses `-TVDT -Flat +Border`, with `-Flat +Border` for Tamriel and
`-TVDT -Flat` for Sovngarde and the Soul Cairn, as DynDOLOD ships. When the primary
resource folder is the DynDOLOD program folder, the modes and the worldspaces switched
on or off (`OcclusionMode`, `OcclusionMode_<worldspace>`, `Occlusion_<worldspace>`)
are read from its `DynDOLOD_SSE.ini`. Any other choice applies to every worldspace.

Walled cities and other child worldspaces that show their parent's LOD get the data
of the parent's cell at the same place; `+Border` does not apply to them. Worldspaces
with the Small World flag or a small LOD grid are left alone unless `Occlusion_<worldspace>=1`
switches them on. Cells outside the worldspace's bounds are never updated.

## Diagnostics

Diagnostics checks the stages selected on Overview. It does not generate their
outputs or predict game FPS.

| Setting | What it does |
| --- | --- |
| Scan model and billboard coverage | Checks up to 1,000 distinct models in the selected worlds for usable LOD assets. Off by default; adds scanning time. |
| Verify generated file contents | Reads every recorded output file to check integrity. Off by default; can take several minutes on a large generation. |
| Inspect asset precedence (optional) | Shows which mod or archive supplies a game-relative path, such as `meshes\landscape\trees\tree.nif`, and which sources it overrides. |

**Run diagnostics** performs the checks. **Open diagnostic report** opens the
result; **Export diagnostic report** saves a copy. Known personal paths are
replaced in the report, but review it before sharing.

## Preferences

| Setting | What it does |
| --- | --- |
| Texture compute | **Cpu** uses CPU texture encoding. **Auto** uses Vulkan only after a quality check and measured speed advantage. **Vulkan** requests it with a CPU fallback. Applies to supported large opaque textures; foliage and small images still use CPU. |
| Worker threads | Processing workers. Default `0` uses available processors minus one. Lower the count to leave more room for other work; higher does not always finish faster. |
| Run history and cache folder | Location of saved jobs, logs and reusable work. Blank uses the default shown by the app. Changing it can make previous saved jobs unavailable from the new location. |

**Check texture acceleration** tests optional Vulkan encoding. This affects
generation time, not game rendering. Grass collision rejection has its own setting.
**Detect Steam installation** looks for a local Skyrim installation.

**Export settings…** saves source paths and generation choices for comparison or
reuse. **Import settings…** replaces the current settings and backs them up first.
Check imported paths before running on another machine or profile.

The normal settings location is `~/.config/PenguLOD/settings.json` on Linux and
`%APPDATA%\PenguLOD\settings.json` on Windows. Preferences shows the actual path
in use, including a custom location.

## In-game quality controls

The separate PenguLOD SKSE plugin provides these controls; available menus depend
on its version. They can help compare costs without regenerating.

| Control | What to expect |
| --- | --- |
| Tree, 3D-tree and grass layer boxes | Hide or show the generated layer at each LOD level. Hiding a 3D tree layer does not replace it with billboards. Hidden geometry can remain loaded in memory. |
| Grass density tiers | Show a subset of the already generated grass. They cannot add placements omitted during generation. |
| Dynamic LOD → Enabled | Controls the runtime controller. Turning it off does not remove the static distant world. |
| Save INI | Keeps runtime choices for later sessions. Restore hidden layers before saving if they were only part of a test. |

For a fair comparison, restore the layers you intend to use, restart after
replacing generated files, and test the same camera view and conditions. See the
[user guide](USER-GUIDE.md#8-check-in-game).

## Reports & outputs

[Measure and compare saved output, verify a matching set, or review a package update](REPORTS-AND-OUTPUTS.md).
These tools use their own folder fields and do not change generation settings.
