# Lighting Architecture

The normative ownership and change standard is
[`TERRAIN_LIGHTING_STANDARD.md`](TERRAIN_LIGHTING_STANDARD.md). This document
records the current pipeline and implementation behavior; where current code
differs from the standard, the difference is conformance debt, not a new rule.

Документ описывает фактическую архитектуру освещения и границу между lighting, terrain и streaming.

## Главный dataflow

```text
Camera / Player
    ↓
TerrainViewportCalculator
    ↓
StreamingGovernor → target origin
    ↓
TerrainResidencyProbe → window data ready to build: on-disk chunk reads finished;
missing chunks wait only on a transport that accepts region requests
    ↓
MapRegionProcessor → WorldLayer.SetRegion
    ↓
TerrainRenderer cache + mesh + textures
    ↓ publish committed frame/change records
ITerrainLightingExchange
    ↓ consume fresh committed frame
LightingEngine.LateUpdate
    ↓
LightingUpdateCoordinator
    ↓
GeometryField → GeometryCache
    ↓
Static CascadeTrace → CascadeResolve
    ↓
Dynamic Lighting
    ↓
Bounce
    ↓
Composite
    ↓
WorldLightTexture
```

Окно terrain и окно lighting связаны координатами world region, но имеют разные кэши и разные invalidation rules. Новый origin нельзя публиковать в presentation, пока все используемые terrain и lighting resources не готовы.

## Источник эмиссии террейна

Свечение клетки берётся из её исходной текстуры одним способом: peak-channel
яркость в linear пространстве проходит через `smoothstep(0.25…0.60)`,
коэффициент умножается на альфу источника и на авторский glow клетки. Выбора
по имени блока или SurfaceEffect нет. Material/glow field интегрирует исходные
тексели (до 16×16 на field-тексель при 2 пикселях на клетку), поверхность
получает отдельную добавку силы 1; транспортный GlowScale 12 к ней не
применяется. Переключателя методов и кэшированных масок в отладке нет.

## Статус миграции границы

Требования, записи изменений и committed frame snapshots передаются через
`ITerrainLightingExchange` в `Kern.Contracts`. Единственная реализация
`TerrainLightingExchange` зарегистрирована в `GameLifetimeScope`; Terrain публикует
изменения после commit, а Lighting подтверждает их после успешного переноса в своё
состояние. Terrain не вызывает конкретный `LightingEngine`. Порядок и владение
описаны нормативно в `TERRAIN_LIGHTING_STANDARD.md`.

Исторические результаты Gate A–D ниже относятся к проверочному снимку 2026-09-24,
описанному в прежней редакции архитектурных заметок. Указанные рядом отдельные
evidence-файлы в текущем checkout отсутствуют. Результаты описывают состояние на
дату проверки и не являются результатом текущего прогона:

- **Gate A:** DTO, contributor interface, field contexts и exchange contract были
  проверены standalone suite; Unity assembly/DI compile на тот момент не запускался.
- **Gate B:** Terrain journal был подключён к Lighting-owned pending invalidation;
  записи подтверждались после применения. Вызовы `InvalidateRegion` и
  `InvalidateStaticCache` из Terrain были удалены.
- **Gate C:** исходная интеграция включала planning requirements, committed
  publication, generation-scoped snapshots, Lighting-owned tick и success-only
  acknowledgement. Unity frame-order, teleport presentation, GPU output rect и
  material binding остались непроверенными.
- **Gate D:** targeted boundary lint и полный architecture linter проходили на
  том снимке; зафиксированные 15 warnings относятся только к нему.

Текущая проверка кода на 2026-11-08: standalone
`Kern.WorldLightingExchangeTests` — 54 теста прошли; ручные поиски запрещённых
Terrain → concrete LightingEngine references совпадений не нашли. Общий
`scripts/run-ci.sh` остановился на source lint: 5 ошибок локализационных ключей и
25 предупреждений. Это не повторяет Gate D full-linter acceptance и не меняет
записанную историю Gate A–D. Taxonomy inventory также расходится с текущим деревом;
его результат описан в `.agents/project-context.md`. Ни текущий source lint, ни
standalone suite не заменяют Unity compile/PlayMode и GPU-проверки, которые не
выполнялись.

Исторические отчёты: `docs/architecture/evidence/terrain-lighting-architecture-linter-2026-09-24.txt`,
`docs/architecture/evidence/terrain-lighting-linter-classification-2026-09-24.md` и
`docs/architecture/evidence/terrain-lighting-architecture-linter-initial-2026-09-24.txt`.
Эти файлы в текущем checkout отсутствуют; их имена сохранены только как след
первоначальных заметок, поэтому проверить по ним исторические результаты нельзя.

## Terrain/Lighting lifecycle evidence (`TL-LIFE`)

| Owner | Lifecycle transition | Method and resources/publication |
| --- | --- | --- |
| `TerrainRenderer` | uninitialized → ready | `Awake` binds mesh/material owners; `Start` captures camera; `EnsureSubscriptions` binds world and texture notifications. |
| `TerrainRenderer` | ready → active | `LateUpdate` consumes Lighting requirements, commits/presents Terrain, then publishes committed change/frame snapshots. |
| `TerrainRenderer` | active → disposing → disposed | `OnDestroy` disposes subscriptions, presentation mesh state, diagnostics, and Terrain window resources. |
| `LightingEngine` | uninitialized → ready | `EnsureInitialized` creates Lighting resources and publishes Terrain planning requirements. |
| `LightingEngine` | ready → active | `LateUpdate` processes only a fresh exchange frame; successful coordinator update is followed by change/frame acknowledgement and output publication. |
| `LightingEngine` | active → disposing → disposed | `OnDestroy` releases coordinator/GPU lifecycle resources and prevents further tick work. |
| `TerrainLightingExchange` | scope creation → active → scope disposal | `GameLifetimeScope` registers exactly one singleton; it stores values and watermarks only and owns no Unity/GPU resources or callbacks. |

Frame-order, teleport presentation, shader output rect, binding validation and GPU
resource lifecycle remain unverified until a specifically authorized Unity runtime
operation is run.

## Runtime ownership

```text
LightingEngine
  ├── LightingUpdateCoordinator  — причины invalidation и порядок кадра
  ├── LightingGpuLifecycle       — GPU resources
  ├── LightingPresentation       — global shader state / WorldLightRect
  └── LightingFrameExecutor      — порядок lighting stages
        ├── GeometryLightingSolver
        ├── StaticLightingSolver
        ├── DynamicLightingSolver
        └── IndirectLightingSolver

TerrainRenderer
  ├── TerrainViewportCalculator  — размер и origin terrain window
  ├── TerrainCellCache           — CPU ring cache, one CellType byte per cell
  ├── TerrainCellBuilder         — cell buffer fill, door overlay index
  └── TerrainCellBuffers         — ushort per cell (both layers) + 256-row type table

DummyMapStreamer
  ├── StreamingGovernor          — target window
  ├── WorldLayer.ReadChunk        — chunk source
  └── MapRegion packet            — delivery to client storage
```

## Terrain texture addressing and diagnostics

`TerrainSampling.hlsl` is the shared atlas-addressing path for the visible
terrain and lighting-field albedo. Displaced carriers recover per-cell atlas
UVs from the decoded cell geometry. Continuous sheet materials instead use the
fragment's actual cell-space position, so the texture follows distortion and
stays continuous across displaced cell boundaries. Tile-group selection takes
priority over the `World` anchor: pack columns are neighbour-selected variants,
so their column, UV reflections/rotation and per-tile sampling bounds are retained.
Wall, Corner and Door outlines hold grid nodes, keeping these pack UVs on the
undistorted 32×32 lattice. If a displaced fragment
crosses a cell edge, the resolver applies the periodic address available from
the current material layout. A grouped autotile retains its per-cell variant
because the neighbor's distinct descriptor and UV transform are not part of
the fragment contract; at a displaced edge, its transformed UV is clamped to
the selected variant edge instead of wrapping to the opposite side and making
a seam. The visible pass, material/glow field, AO field, and tile-identity
diagnostic use this same resolver.

Animation masks use the geometry-recovered per-cell UV. Decals instead use the
actual cell-space position, so distortion changes their coverage without
stretching their artwork. Both the visible and material-field passes compose
decals into sampled albedo before presentation animation and illumination;
the material field keeps that albedo time-independent. Continuous-sheet albedo
also uses the actual displaced cell-space position.
The cell's decal family and placement occupy separate surface-data components;
the placement code remains exactly representable in half precision. The texture
service announces decal-atlas completion as a dedicated event. Terrain rebinds
the material and publishes a lighting-visible texture reset after the refreshed
terrain view is committed.
The screen and field passes also choose the same point/linear atlas sampler from
`_PixelArtFiltering`; otherwise alpha cutouts and edge texels can disagree even
when their UVs match.

`TerrainDebugView.BackgroundTileIdentity` clips foreground fragments and colors
the resolved background atlas tile from its packed atlas slot and absolute
32-pixel atlas-grid coordinate. This is an injective 17-bit key for eight
atlases and the configured 4096-pixel atlas limit; animated frames are
classified from the final sampled UV. An invalid or out-of-range address is
magenta. Culling of fully covered background cells is bypassed only in the
visible terrain pass while this view is active. Material/glow and AO field
passes keep their normal culling and occupancy inputs.

The other terrain debug categories clip foreground fragments to the same
displaced silhouette as the visible pass. Coverage alone retains the full
foreground carrier to expose its cutouts; background quads remain rectangular
in all views.

Background autotile descriptors are computed from the neighbours' background
types, not borrowed from the foreground descriptor. The background type is a
pure function of the cell's own type (`TerrainCellLayers.ResolveBackground`):
a floor lies on itself, the passable part of a pack lies on road, everything
else lies on ground (Empty). There is no flood fill.

## Lighting stages and contracts

### GeometryField / GeometryCache

Geometry, static albedo/glow, static/dynamic direct and the final lightmap
default to 32 texels per cell, independent of camera zoom and sparse cascade
probe budgets. The explicit `LightingConfigHolder.DefaultQuality` data block in
VisualTuning sets the defaults. `LightingQualityTuningController` owns validated
session overrides; fields share its `FieldPixelsPerCell`, while the world raster
and contact AO retain 32 pixels per cell. `CascadeProbePixelsPerCell` controls
only the requested first-cascade probe density. Layouts store probe spacing in dense
field texels; static DDA reads dense material/glow and ResolveDirect
bilinearly interpolates first-cascade entries to dense receivers without DDA.
AO also calculates 32 texels per cell directly in its terrain fragment pass.
Allocation limits fail explicitly instead of lowering these field densities.

Field row order has one owner, `LightingFieldOrientation` (Kern.Contracts).
Every field raster — terrain cells, `LightingGeometryRegistry` contributors
(World Surface, World Entity) — binds `BindRaster` and transforms with
`LightingFieldRaster.hlsl`; no field pass reads camera matrices or calls
`SetViewProjectionMatrices`, so Unity's implicit projection conversion never
participates. The projection is the unflipped device projection with an explicit
z slab of ±1 around the field mesh (z 0…0.1; no depth buffer, ZTest Always).
Memory row 0 therefore holds the top of the world rect exactly when
`RowsTopDown` (`graphicsUVStartsAtTop`). Readers take the order from the same
owner: `_MaterialYFlip` for compute, `_KernFieldRowsTopDown` for terrain AO,
`RowsTopDown` for bloom/post glow UVs and `MemoryRow` for readbacks.
`LightingFieldOrientationValidator` rasterizes a top-half quad with the field
transform once per domain and reads its rows with compute `Load`; disagreement
throws instead of publishing mirrored fields. A mirrored field moves opposite
to the camera on every region reanchor or zoom-driven region resize.

Two lattices share one world rect. The transport lattice (`_FieldSize`,
`FieldPixelsPerCell`) holds material/albedo/glow, the cell proof mask, every
DDA traversal, cascade probes and dynamic polar fans. The receiver lattice
(`_LightSize`, `LightPixelsPerCell`) holds static direct, dynamic direct and its
per-source tiles, the surface-air cache and the published lightmap.
`LightPixelsPerCell` is a power of two not above `FieldPixelsPerCell`, so
`_FieldTexelsPerLightTexel` is an integer and each receiver centre
(`LightPxCenterToFieldPx`) is one exact transport position. ResolveDirect,
SolveDynamicLighting, ComposeDynamicLighting, ResolveTransmissionDebug,
BuildSurfaceAirCache and CompositeLighting dispatch over the receiver lattice;
receiver rectangles, the dynamic compose union and the partial composite rect
are light texels, while polar ray lengths stay in field texels. Lowering the
receiver density reduces receiver work quadratically and never lowers the
material that rays traverse.
Unchanged coverage/settings reuse textures and the selected probe layout;
a replaced material resource invalidates the solve even at unchanged dimensions.


**Reads**

- terrain/contributor geometry;
- world region.

**Writes**

- `_MaterialField`;
- `_StaticGlowField`;
- `_CellSolidMask`;
- `_AmbientOcclusionField` (quality-independent contact falloff field for terrain AO);
- bounce geometry caches.

The Classic graphics preset records only `_AmbientOcclusionField` when terrain
or contributor geometry or the stable world region changes. It allocates no
radiance atlas, material field, or lightmap and publishes a neutral white light
texture with the AO field. Standard records the same AO field in the full
lighting frame. Both presets therefore use the same terrain AO pass and shader
sample, while only Standard solves radiance transport.

Terrain mesh lighting metadata has one encoder,
`TerrainLightingData.cs`, and one shader decoder,
`TerrainLightingData.hlsl`. `TerrainAmbientOcclusion.hlsl` owns both AO sampling
and the receiver rule: every non-physical terrain surface receives AO, while
physical foreground mass does not darken itself. AO uses one spatial source:
the contact falloff field, sampled once at the receiver's transformed world position.
That field is rasterized from the same displaced cell geometry as the visible
terrain, including organic bends. AO occupancy follows the cell polygon and the
same first-frame atlas alpha cutoff as the material field, so transparent parts
of building cells do not cast contact occlusion. The cell-neighbor mask is not combined into AO, so
nominal grid directions cannot add shadows at locations where displaced geometry
no longer touches the receiver.

The lighting material field samples atlas albedo using the same geometry/UV
resolver and filtering as the visible terrain, but pins animated atlas selection
to its authored first frame and does not apply color animation (crystal shimmer,
faceted glints, pulse, rainbow, or crust life). Those are presentation effects, not static
transport inputs: rebuilding a region at another `_Time.y` must not produce a
different albedo snapshot or shift static indirect lighting. Terrain decals and
relief remain part of the material-field albedo as spatially stable inputs. The
material/glow fragment rejects absent polygon coverage and atlas alpha before
applying decals. Expanded raster carriers cannot publish albedo or decal glow
outside the visible material silhouette.
AO-field occupancy uses the authored first atlas frame, so time-varying animation
does not change static contact occupancy on a field rebuild.

The displaced silhouette has one geometric predicate in
`TerrainGeometry.hlsl`: four corner vertices for regular cells, or those corners
plus four bend vertices for organic cells. Stored corners and derived bend
vertices are quantized to the 1/32-cell geometry grid before raster coverage.
Visible/material coverage tests the continuous raster sample against that
polygon; per-cell fragment quantization would move opposite sides of a shared
edge apart and open gaps. Relief-rim distance and AO field contact also retain
continuous fragment positions and measure the same quantized polygon; AO fades
over half a cell from its signed distance. The crystal phase map uses those same
pixel centers. The organic carrier quad gets its bounds from the same corner
and bend point functions used by the polygon predicate, so there is no second bend,
pivot, or rounding implementation that can clip the polygon it encloses. During
the AO-field draw only, the carrier expands by half a cell plus half an AO-field
texel in world units, converted to cell-local units by the terrain shader. This
keeps the full contact falloff available at extreme corners;
material/glow and visible passes use zero carrier padding.

The cell data wire format has one owner per side: `TerrainCellData.cs` packs
one `ushort` per cell (two per buffer `uint`): the foreground type (0 = not
loaded) and the background type before the layer decision (the floor itself,
pack road or ground). One two-`uint4` row per cell type carries the atlas
rect, tile, frames, animation, light colour, glow, flags and the
neighbourhood properties (solid, tile group, pack wall/corner, opacity,
texture space (per cell or world), rim mass); row 0 stays zero. Two cells
form one mass without a rim exactly when their rim masses are equal and
non-zero. The ring is one cell wider than the
window on every side; the margin holds only the neighbour's foreground type.
`TerrainCellData.hlsl` reads the cell, its eight neighbours and each
neighbour's flags/neighbourhood row pair once, and derives everything else
with the rules of the former CPU quad builder: whether the background is drawn
or fully occluded, autotile descriptors of both layers, pack wall variants,
the solid-neighbour mask, relief code and concave corners, organic edge bends,
the four grid nodes (`TerrainNode`, integer classic jitter or integer value
noise in 1/256 cell, bit-exact with
`TerrainVertexDistortionCalculator.ComputeNode`), animation phase, decal and
world cell. The autotile table (`TileBitmaskConverter`) is uploaded as a small
buffer; distortion parameters are eight global `float4`s
(`TerrainCellData.PackDistortion`). The cell ID mesh vertex is four halves
(x, y, layer, corner index) — 8 bytes.
`TerrainGeometryContract.hlsl` owns shader-side 1/32 quantization.
`TerrainCellPacker.ResolveTypeSurface` is the single source for per-type
values. Doors are drawn by a second mesh of the same cell addresses (layer 2:
grid address without the view offset) with the same cell material. The
former CPU vertex builder lives in `Assets/Scripts/Tests/Editor/World/Terrain/Reference`
as the frozen visual reference for equivalence tests.
Node offsets are integers in 1/256 cell on both sides, so CPU reference and
shader agree bit for bit.
`TerrainGeometry.hlsl` evaluates the polygon and signed distance, while
`TerrainContour.hlsl` owns contour and relief consumers. This keeps
carrier construction, raster coverage, relief, AO, and crystal sampling on the
same cell-local geometry convention.

**AO stage contract (`TL-STAGE`):** `GeometryLightingSolver.RecordAmbientOcclusionField`
records a `DrawMesh` through `TerrainMeshManager.RenderLightingAmbientOcclusionField`
into one target using the dedicated `LightingAmbientOcclusionField` pass
(`Terrain.shader`). Shared vertex decoding and field-atlas alpha sampling live
in `TerrainLightingFieldCommon.hlsl`; AO owns only the occupancy fragment and
writes the red channel to the R8 target. Overlapping masses use Max blending to retain
the strongest contact value. Background and non-physical cell quads are culled
in the field vertex stage before rasterization. Remaining fragments outside
the contact radius or with transparent source alpha do not blend into the target.
The separate `LightingMaterialField` pass
writes the transport material/glow MRT and keeps hard physical occupancy in
material alpha. The visible color pass keeps its pixel-grid silhouette, while
the AO field uses signed distance to the same displaced edges and a smooth
half-cell falloff. This avoids directional copies of the silhouette and their
stepped outer edge. Flat cells use an analytic box distance; displaced cells
traverse polygon edges once and retain the nearest edge point. AO samples
exterior atlas alpha at that point, so a continuous sheet cannot switch to an
unrelated texel outside the displaced silhouette. Fragments beyond the
half-cell support skip the atlas read. Registered
contributors receive only the AO target: glow-only world entities issue no
AO draw, while world surfaces use a dedicated single-channel occupancy pass. World
surface lighting meshes are rebuilt when the field rect or world dimensions
change and reused by the material and AO draws; the
`Kern.Surface.RebuildLightingMeshes` marker shows this rebuild. The field
includes redrock and the transition strip. The transition strip and the
perspective strip are lighting-field sources only: their Universal2D fragments
are discarded, so camera motion changes nothing visible and does not invalidate
the static material or AO fields. The horizon is a visible-only, unlit quad that
covers exactly the view of the gameplay camera and prints the colour target of
the 3D backdrop scene (see "Surface backdrop" below); it follows the active
camera every frame. The field is sized from the lighting cell grid and AO
texture-dimension limit; there is no scratch target, compute kernel, dispatch,
or mip generation. The target is
cleared to transparent before a full rebuild. For committed journaled terrain
regions with an unchanged field rect, resource layout and contributor revision,
Lighting retains the attachment with explicit Load/Store, clears only the dirty
support rectangle using `LightingFieldRectClear.shader`, and scissors the
production AO draws to that rectangle. `ClearRenderTarget` is never used for
partial clearing because Metal ignores scissor for attachment clears. Each
changed region is expanded by three cells (neighbour-dependent geometry
plus displacement and contact support), clipped and mapped independently to
render-target pixels using the target's own row origin from
`LightingFieldOrientation`. Rectangles merge when their bounding union does not
increase the summed raster area. Rectangle count does not force a larger
bounding draw across separated supports.
Contributors receive the borrowed
`LightingAmbientOcclusionContext.RasterRect` and must preserve existing contents.
A dirty field before region activation, an unjournaled revision, contributor
change, entering the mode, resource recreation or a region movement without a
reusable static-atlas overlap requires a full rebuild. Activation's own
`FieldDirty` does not disable regional updates.

A region reanchor that reuses the static-atlas overlap now also reuses the AO
field: `LightingResourceManager.RecordAmbientOcclusionScroll` copies the
retained target through a same-format scratch target (`CommandBuffer.CopyTexture`,
memory-row origin from `LightingFieldOrientation`), the coordinator records the
bands that entered the region as active invalidations, and only those bands plus
the three-cell support halo are cleared and redrawn. The same conditions gate it
as the atlas scroll: unchanged resource dimensions, staged revision equal to the
committed terrain revision, no contributor change and a field that was not dirty
before activation. The Classic AO-only updater still rebuilds the whole field on
region movement.
`GeometryLightingSolver` owns the field; a stable frame reuses the published field. `LightingPresentation`
publishes the field and world mapping. The
visible terrain fragment in `Terrain.shader` samples mip zero at
`TransformObjectToWorld(cell.positionOS)` and applies receiver floor/strength.
Cost is one full field raster on rebuild. A regional update issues one clear
triangle and one scissored terrain/contributor draw set per rectangle, with
no count-based cap. Pixel work is the sum of rectangle areas and cannot increase
when rectangles merge. The R8
target stores one byte per AO texel; the field uses signed-distance contact
falloff for physical fragments, and one bilinear sample per
receiving screen fragment; stable frames do not
rasterize the field. Classic-preset rebuilds also write their dimensions and
reason into `FrameEventLog`; `FrameStallMonitor` samples the
`Kern.Lighting.AmbientOcclusionField` marker beside render-thread stalls.
The half-cell carrier expansion grows a regular cell's field footprint from
one cell square to at most four cell squares on an invalidating rebuild; the
`Kern.Terrain.RenderAmbientOcclusionField` marker exposes that draw. AO field
storage is one byte per texel, with no additional texture or dispatch.
A full rebuild additionally issues the same production regional-clear draw into
one already-cleared pixel of the actual AO target before geometry. It costs
three procedural vertices and one red-channel write, adds no attachment or dispatch,
and exercises this pipeline before any regional update can first need it.
This matters when the recorded graphics-state collection predates the new clear
shader: previously its first draw was deferred to digging. The shipped recorded
collection now includes the observed clear state with no vertex streams, one
color attachment, one sample and no depth attachment; the warmup contract test
checks that the procedural state is present. The initial draw complements the
recorded collection without synthesizing a pipeline descriptor.
`Kern.Lighting.AmbientOcclusionField.Full` and `.Partial` expose the two recording
paths; `PrimeClearPipeline` marks the full-rebuild initialization draw; `FrameEventLog` records bounding dimensions, summed pixel area, draw count and full target
size. Scissoring reduces fragment coverage; mesh vertex work repeats per rectangle and target
load/store bandwidth remain. Runtime correctness and timing are pending. The
previously referenced regional AO evidence HTML is absent from this checkout.
The surface pass preserves its existing hard physical occupancy; only terrain
geometry currently supplies distance-based contact beyond its visible edge.

**May**

- sample geometry;
- rebuild field textures;
- build geometry-dependent caches.

**Must not**

- run static cascade DDA;
- publish final lighting.

### CascadeTrace

**Kernel**

- `SolveCascade`.

**Reads**

- `_MaterialField`;
- `_StaticGlowField`;
- farther cascade in `_RadianceAtlas`.

**Writes**

- current cascade in `_RadianceAtlas`.

**May**

- run DDA/radiance transport;
- process cascades far-to-near.

**Must not**

- depend on DynamicLight buffers;
- write final lightmap.

### CascadeResolve

**Kernel**

- `ResolveDirect`.

**Reads**

- `_RadianceAtlas`.

**Writes**

- static direct texture.

**Must not**

- run DDA;
- rebuild geometry;
- sample dynamic light transport.

### DynamicLighting

**Kernels**

- `TraceDynamicPolar`;
- `SolveDynamicLighting`;
- `ComposeDynamicLighting`.

Dynamic lights are recomputed for every exact source position change. They are not tied to a cell transition and are not throttled by a timer.

<p>An opt-in <code>DiagnosticUniformSourceTraversal</code> experiment reuses
<code>_CleanCellPrefix</code> in <code>GatherDynamicSource</code>. Four prefix
reads prove the guarded receiver/emitter box is clean air or clean stone;
only then does each angular sample integrate the continuous emitter analytically.
Mixed boxes retain DDA. The existing geometry-cache owner binds the prefix buffer
to <code>SolveDynamicLighting</code>; no resource, dispatch, invalidation source,
or polar-cache format is added. The experiment is disabled by default pending
production GPU/image gates. The previously referenced 2026-10-06 change-contract
HTML is absent from this checkout; production verification remains outstanding.</p>

Source edits invalidate upload-set evaluation, not the whole composite. After
reach/capacity filtering, an unchanged uploaded set leaves the GPU result valid;
the coordinator acknowledges the source state without recording a lighting frame.
Movement, color/intensity changes, entry and removal that change GPU inputs still
invalidate dynamic radiance. An explicit `CompositeDirty` refresh always covers
the full field, even when dynamic movement/removal occurs in the same frame;
the dynamic union is retained for subsequent partial updates.

The moving one-cell emitter is sampled by a fixed `N×N` grid in the continuous
complete source-square bounds, including its part outside the lighting field.
`DynamicEmitterPoint` uses the same continuous bounds as `DynamicRadianceFromPolar` when assigning receiver
rays to emitter samples. Do not round those bounds to field-texel centres: that
kept emitter samples stationary across sub-texel robot motion, then jumped them
when an edge crossed a texel. A transport regression checks the expected
sub-texel displacement against the production HLSL function. Outside-field material
is explicitly air: DDA integrates the emitter's outside portion analytically,
before field entry or after complete field exit. It never clamps the source to an
edge texel. The production Metal test `OutsideFieldSource_KeepsCompleteEmitter`
compares five boundary positions against an independent continuous-square integral.

**Dynamic transport stage contract (`TL-STAGE`):** `TraceDynamicPolar` reads
`_MaterialField`, `_CellSolidMask`, `_DynamicLights`, `_WorldRect`, and
`_FieldSize`; it writes per-light optical depth to `_DynamicPolar`. Its dispatch is
`ceil(rayFan/64) × DynamicEmitterPointCount × 1`; the polar target is
`(rayFan+2) × rayLength × (capacity × DynamicEmitterPointCount)` Tex2DArray, with
one layer per emitter point and two angular wrap columns in each layer.
`rayLength` rows are receiver (light-lattice) texels: the march visits every
transport texel but stores one radial depth sample per light texel
(`_FieldTexelsPerLightTexel` transport texels per row), so a denser material
field no longer multiplies the polar storage and writes. The far gather blends
the two neighbouring rays by transmission, not by optical depth
(`PolarTransmission`): a blocked or sealed ray beside an open one yields a
penumbra instead of blackening the whole angular gap between them.
Equal RGB extinction uses RFloat (one exact float32 optical depth); unequal RGB extinction uses ARGBFloat. The lookup replicates the scalar depth before applying RGB source radiance. No half-depth conversion or HDR clamp is used. `DynamicLightTileCache` owns and releases this scratch resource. A quarter-capacity slot shrink also releases the obsolete polar layers. Radius samples
are never shortened to fit stacked emitters; an unsupported requested length
fails explicitly. Every source uses the requested `DynamicPolarDirectionCount`;
source count, ray length and frame cost do not reduce angular quality.
`SolveDynamicLighting` reads those outputs plus
`_StaticGlowField` and writes a per-source Tex2DArray layer, or
`_DirectTexture` for one light. It dispatches `ceil(rect.width/8) ×
ceil(rect.height/8) × 1` over the source reach rect. Receivers come from that CPU rect:
the analytic air reach (weakest extinction) intersected with the camera coverage.
Inside it, `TraceDynamicPolar` also writes an angular horizon
(`_DynamicHorizon`, `[slot][emitter point][direction]`): the radius past which
that ray's transmitted light, with the source-entry depth and chord-weight bounds
added back, is below `InvisibleDynamicRadiance`, or where the ray is sealed. Each
fan thread owns one entry and overwrites it on every trace — no CPU clear and no
atomics. `SolveDynamicLighting` reads it through the read-only binding
`_DynamicHorizonInput` and skips a far-zone receiver only when it lies beyond the
horizon of every ray its gather can blend, over all emitter points (angle widened
by the emitter-point spread, one radial row of interpolation added); the near zone
is never skipped. The former scheme — a `SetBufferData` clear of the slot followed
by `InterlockedMax` from the fan — read back zeros: light ended at the near-zone
square (and, with the earlier single reach radius, at the 10.5-cell floor circle).
The buffer lives with the polar texture in `DynamicLightTileCache`. `ComposeDynamicLighting`
reads cached light layers, 32-byte tile descriptors and source colors and writes
`_DirectTexture` over
the union rect with the same 8×8 groups. The solver records `LightingDdaSegments`,
`LightingDdaTexelVisits`, ray work units, and dispatch pixels; stable frames with
unchanged sources issue no dynamic transport dispatch. Source motion changes only
the sub-texel emitter coordinates and does not add dispatches, ray samples, or
buffer/texture storage.

`DynamicLightingTransportMode.JumpFloodSdfSphereTracing` is an opt-in experiment
along the same `TraceDynamicPolar` stage. `GeometryLightingSolver` builds a signed
RFloat distance texture from `_MaterialField` with boundary seeds, logarithmic
jump-flood passes and one step-1 refinement. The field uses transport-texel
coordinates and is invalidated whenever the material field is rebuilt; its
texture and two packed-seed buffers are released with lighting field resources.
The polar ray marcher uses the sampled distance as an approximate free-space
clearance, advances through air, then resumes the existing material DDA for the
remaining ray. Because JFA can miss the mathematically nearest seed, this mode
is not assumed equivalent from source inspection: keep exact DDA as the default
until the production image tolerance and GPU timing gates pass. Selection
preflights random-write RFloat support and positive field dimensions; it
reports rejection without changing the selected mode. Estimated build work does
not reject a requested resolution. Dynamic-only invalidation
forces the newly selected transport path to run. SDF construction is recorded as
`Kern.Lighting.DynamicSdf.JumpFloodBuild`; it is a geometry-rebuild cost, not a
per-light cost.

The tile array has `roundUp64(maxReceiverWidth) × roundUp64(maxReceiverHeight) ×
capacity` texels; source slot is its layer index, independent of uploaded-list order.
It does not multiply viewport dimensions by the number of tile packing columns.
Equal RGB extinction uses RFloat brightest-channel radiance (float32), reconstructed
with the source RGB/brightest-channel ratio in composition; unequal RGB extinction
and the explicit vector reference use ARGBHalf RGB radiance. Final direct output
remains ARGBHalf. Linear HDR values are never capped. One source keeps a 1×1×1
binding and writes directly to the RGB output. Format/layout changes invalidate both
receiver and optical-depth caches. Width, height, array support, writable format and
layer limits are checked explicitly. Composition avoids only the exact zero domain
already imposed by the receiver writer; it performs no DDA.

Neutral-medium exponential/glow arithmetic has its own `_NeutralExtinction`
flag, separate from the storage-format flag: comparing scalar/vector storage must
not change transport math. Zero glow intervals skip the glow integral while
still integrating material transmission. Reanchor/material changes invalidate parked
sources' ray depth as well as receiver radiance; receiver-only camera coverage changes
retain valid rays. No source is removed on stopping and no time-based update limit is used.

### Bounce

**Kernels**

- `BuildBounceTaps`;
- `BuildBounceFilter`;
- `SolveDiffuseBounce`.

Geometry-dependent cache building may use DDA. Bounce solve only gathers cached data.

### Composite

**Kernel**

- `CompositeLighting`.

Combines static direct, dynamic direct and ambient inputs. It must not perform geometry traversal.

Surface incident-light presentation uses the geometry-owned first-air cache at each 1/32-cell
receiver. `BuildSurfaceAirCache` searches only the authored
`SurfaceReflectionReachCells` support (0.5 cells), instead of a whole cell.
Composite weights the borrowed face light by the receiver's actual distance:
`(1 - smoothstep(0, reach, depth)) * exp(-airExtinction * depth)`.
This fades the face contribution per texel and avoids copying one face intensity through
the entire wall cell. Direct transport is unchanged. Dynamic composite dirty
bounds include the same support plus two rounding texels. Geometry changes
rebuild the cache; source movement updates the composite without rebuilding it.
`SurfaceIncidentLighting` takes the maximum of the center incident light and
weighted exposed-face estimates. Composite blends that estimate with the center
sample by occupancy; it does not add the center sample to itself. The published
lightmap carries incident scene-linear light, without receiver albedo. The visible
terrain pass applies albedo once. Applying albedo inside the lightmap would square
the receiver's color when the terrain samples it and also tint nearby receivers
of that lightmap.
Face depth is measured from the exposed face to the receiver centre,
`(step - 0.5)` receiver texels; the search covers exactly the steps whose centre
lies inside the reach. Measuring to the first air centre made the weight depend
on density: at two texels per cell every face texel sat at the reach and got none.
At density 32 and reach 0.5 this bounds cache building at 64 neighbor material
loads/solid receiver (four directions times sixteen texels), versus 128 before.
Composite retains its four cache entries, eight possible direct-light loads
and existing resources/dispatches; the added distance/fade arithmetic has no
production GPU timing yet.

Dynamic near-field gathering uses a fixed full-circle angular phase while the
receiver is inside the continuous source square. A center direction is needed
only outside it. This avoids `atan2(0,0)` and source-motion-dependent angular
phase at internal receivers; emitter position and continuous source bounds
remain exact. The eight-ray sample count and DDA visitation policy are unchanged.

## Static invalidation policy

Current policy is conservative:

- initial state, resource resize, quality/config changes and unjournaled geometry changes use full static solve;
- regional invalidation uses the dependency mask when the retained atlas is valid. An invalidation rectangle covering the entire field uses a dense solve; no dirty-area fraction is treated as a ray-work estimate;
- with the mask, `StaticLightingDirty.FillProbeRects` plans the entire far-to-near chain. Each rectangle includes both local ray reach and the clamped bilinear support of the far tier's dispatch rectangle. Rectangles expand to the full grid only when required by their geometric bounds and dependencies; the per-entry early-out still rejects unchanged rays. Telemetry splits `cascadeFullEntries` vs `cascadePartialEntries`;
- region movement with an overlapping integer-scale field and valid static inputs uses `CascadeScrollRecorder.RecordWorldReanchor`. It copies probes on matching world lattice phases, marks newly addressed entries, and runs dependency-masked solves far-to-near. Each local DDA segment is tested against the common old/new field domain, dirty regions, and an exact GPU comparison of the old/new material and glow inputs. Two integral-image scans provide constant-cost conservative ray-box queries. Terrain window movement publishes arriving and departing contributor coverage through the existing exchange. Static DDA uses integer probe anchors plus relative offsets so translation does not round endpoints before subtraction. Changed far intervals and a changed clamped bilinear lookup invalidate near intervals. A phase mismatch clears/recomputes that cascade instead of changing its lattice;
- all pending overlapping edits move into the active solve when the material field is rebuilt on reanchor. They cannot be deferred after publishing geometry against reused transport. Full-reset records invalidate static and dynamic radiance validity as well as the field. Resource resize and global/contributor input changes require a dense solve;
- `DiagnosticForceDenseReanchor` is an explicit production differential-test reference;
- dynamic light movement does not invalidate static cascades.

The stationary-edit dependency-mask path cannot bound a near tier by its own
interval alone. A newly placed emitter changes far-tier radiance outside that
local rectangle; skipping the dependent near probes retains stale atlas values
and clips the resolved light into a square. Far dependencies are now propagated
before clipping or skipping any dispatch. For a field-covering last interval,
this can require candidate checks across the whole chain; the GPU changed-entry
mask still avoids unnecessary DDA. It is not a dense retrace of every candidate.
The placed/removed-emitter regression compares the exact packed atlas against a
full solve with bilinear correction both enabled and disabled. Reinstating the
old local-only rectangles must fail. The previously referenced 2026-10-28
source/numerical evidence bundle is absent from this checkout; production-path
gates remain outstanding.

Reanchor stage ownership, lifecycle, invalidation proof and validation results are tracked in
[`WORLD_RENDER_GRID_EVIDENCE.html`](WORLD_RENDER_GRID_EVIDENCE.html). Reanchors dispatch every
atlas entry for the candidate checks; they reduce DDA work, not the candidate dispatch domain.
The copy costs 12 bytes read plus 12-byte interval/4-byte mask writes per entry and adds a lazy
12-byte scratch interval per entry. Previous material/glow and two prefix buffers add 20 bytes per field texel; a reanchor copies both fields and records two scan dispatches. Stable frames do not copy, allocate, or run static solves.
The diagnostic transport-counter switch resets and snapshots actual static-solve counters, adding two DDA atomic counters only during explicit captures;
it does not change rays or quality. Production GPU/performance acceptance remains pending until measured.

## Streaming policy

`StreamingPolicy.Default` currently uses:

- allocation quantum: 32 cells;
- map window dimension: 128 cells before other sizing/padding rules;
- minimum dimension: 2;
- maximum dimension: 384;
- shrink hysteresis: 2 quanta.

`StreamingGovernor` advances the target origin by the policy quantum when the viewport approaches the prefetch margin. Terrain and lighting therefore still have discrete origin transitions, even though movement itself is continuous.

Terrain requests its actual target plus halo through the optional `IWorldRegionRequester` capability of the offline transport. The player-centred streaming window alone does not guarantee terrain coverage. Cold client chunks are requested with nonblocking `ReadChunk` before readiness is evaluated. Presentation follows the current camera within the committed cache while a new window is pending.

`DummyMapStreamer.SendMapWindowAsync` is shared by player-centred and explicit terrain requests. It starts the missing disk reads before awaiting them and prepares one atomic packet. There is no artificial yield per four prepared chunks; packet delivery and `WorldLayer.SetRegion` remain batch/synchronous. Cancellation or a failed read prevents partial publication. This fixes forced waiting, not the full static-solve cost.

## Non-negotiable invariants

- DDA ownership stays in transport stages only.
- Static lighting must not be limited by frequency or cell transitions.
- Dynamic light tracing follows exact smooth dynamic light position.
- Server Y-down and Unity Y-up conversion goes through `WorldCoordinateConverter`.
- A new terrain/lighting window is published only after its required resources are resident and coherent.
- Dirty regions retain their identity until the consuming stage has used them.
- Telemetry distinguishes frame-local deltas from cumulative counters.
- Every new expensive path must expose dispatch, thread, texture and DDA cost.

## Known active defect

The unresolved movement defect is a synchronization/performance defect at the boundary between:

```text
streaming packet → WorldLayer.SetRegion
             → terrain cache/mesh update
             → lighting invalidation/solve
             → presentation
```

Symptoms are a frame hitch and one-frame square/unloaded areas. The current dump proves repeated full static transport, but does not yet prove that transport is the sole hitch source.

## Safe diagnostic order

1. Capture one movement crossing with frame-local and cumulative counters.
2. Split timings for packet preparation, packet apply, terrain phases and lighting phases.
3. Verify resident-window completeness and resource versions.
4. Fix the first proven expensive or incoherent boundary.
5. Only then revisit partial cascade propagation or atlas reuse.

### Single-source retained output

With one uploaded dynamic source, `SolveDynamicLighting` writes directly to
`DirectTexture`; that texture is also the retained source result.
`DynamicLightTileCache` allocates only a one-texel UAV binding for its shared
kernel, and the kernel does not write that binding. Stable one-source frames do
not compose tiles. Multiple-source frames retain their existing per-source
radiance atlas and additive composition. Switching either way replaces the
layout, clears slot identity and invalidates every current source before
publication. Geometry, exact source state, generation and field-layout
invalidation still apply. This removes a duplicate field-sized HDR allocation
and write for one source; it does not reduce density or full ray distance.

### Incremental composition and receiver blocks

With several sources on a retained atlas, the solver remembers which receiver
rectangle each source last contributed to `DirectTexture`. A solve recomposes
only the union of the old and new rectangles of sources that were re-traced,
changed rectangle, appeared or disappeared; every other pixel's sum is
unchanged. `ComposeDynamicLighting` writes every pixel of its rectangle, zeros
included, so a vacated area needs no clear. A solve that changed no rectangle
skips the composite. A replaced atlas, a static re-solve or a single source
keeps the full-union path.

`LightingReceiverCoverage` grows the visible receiver rectangle outward to
blocks of `SnapCells` (8) cells. Sources whose reach crosses a screen edge clip
their receivers to it; following the camera texel by texel retraced almost
every source on every frame of walking, now it happens once per block.

### Visibility bound

`InvisibleDynamicRadiance` (uniform `_InvisibleDynamicRadiance`) is derived from
the active output, published by the display post-process pass through
`DisplayOutputPrecision`: half the first code above black (8-bit sRGB in SDR,
10-bit PQ at the calibrated paper white in HDR), divided by the exposure gain,
the Neutral toe slope (1.07) and the source count rounded up to a power of two.
It never drops below half the smallest float16 (2.98e-8), where the radiance
textures store zero. HDR is the finer output: at 350-nit paper white its step at
black is about 2600× smaller than SDR's, so the bound sits at the float16 floor
and dynamic reach is longer than in SDR. A changed bound re-culls sources and
re-traces every ray, horizon and receiver tile.

## Explicit quality tuning (2026-10-01)

VisualTuning contains the seven quality values and cost/unit comments only. The
immutable `LightingQualityTuning` value is in Kern.Contracts; validation, session
state and revision ownership are in LightingQualityTuningController in Kern.World.
The existing «Цена света» tool stages a local draft and applies it with one button.
It can copy the data initializer for permanent source editing; it does not write
assets or user display settings. Defaults and existing artistic intensities remain
as authored. AO and world density are independent of these light-field overrides.

LightingEngine consumes a changed snapshot on the next committed terrain demand.
Field/probe/static-angle changes disable publication, release the old lighting
resources and rebuild before publishing. Dynamic-only changes release source ray
and receiver caches, reupload registered sources, and recompute dynamic/composite
without invalidating material or static transport. ResetUploadState preserves the
source dictionary, including stationary sources. Equal snapshots cause no work.
The renderer receives live requested probe density even if the client preset was
created before the change. Resource identity includes dense field dimensions, authored probe density and
static direction ceiling. Dynamic emitter layers derive from points-per-axis²,
so an emitter-count change cannot reuse an array with the previous addressing.

The cost tool reports requested and actual first-cascade density and per-cascade
angles. Production allocation preserves the authored density and angular ceiling;
the conservative DDA estimate is diagnostic only. The atlas-entry and texture
size limits fail explicitly without lowering quality. GPU per-stage timings
remain unavailable where the profiler does not provide them. Quality overrides
and diagnostic references are recorded in the global frame harness settings.
The manual panel calls `LightingEngine.TryApplyQualityTuning`, which preflights
the same candidate layout as allocation against current world coverage. An
oversized request leaves the quality revision and published resources unchanged
and returns an actionable reason. Allocation validates before releasing resources
and publishes its candidate cascade list after the old fields are released.

## Exact uniform-cell transport and spatial revisions (2026-10-01)

BuildCellSolidMask proves constant occupancy over every mip-zero material texel.
RGBAHalf contains flags only: R proves clean air (zero occupancy and zero
glow in every texel); G proves constant occupancy and no static glow; B proves all texels satisfy
the solid-occupancy threshold; A proves constant occupancy independently of
glow. Traversal loads original UNorm alpha once per proven cell, avoiding
half-precision alpha encoding. Static glow collection uses G; dynamic/optical
depth traversal uses A. Every nonuniform cell still visits every crossed base
texel. Constant extinction integrates exactly to each cell boundary, retaining
closed-corner tests, RGB coefficients, source-square entry/exit and every polar
radius sample. No new texture, pass, frequency cap or automatic quality step is
introduced. Geometry owns the proof cache and invalidates it on material/glow
or field generation/origin changes.

Summed-area tables (`uint2` per cell, `BuildCleanCellRows`/`BuildCleanCellColumns`,
rebuilt with the mask) count cells that are not clean air (x: mask R) and not
clean stone (y: mask G and occupancy exactly 1, i.e. full, uniform, glow-free).
The cascade merge traces up to 16 child paths per entry, from the probe's interval
start to each neighbouring far probe's interval start. When a four-load query
(`NonCleanCellCount`) proves the box containing all of them is one clean medium,
each path is evaluated in closed form (`CleanMediumTransmittance`): zero radiance
and `exp(-σ · length)` with σ of air or stone, the product DDA would accumulate.
Space outside the cell grid is air, so a box crossing the grid edge never proves
stone. Any surface, silhouette edge or emitter in the box keeps the traced path.
Corner seals cannot fire inside one medium (an L-turn needs air on both sides;
an exact lattice-point crossing by a child path between arbitrary probe positions
has measure zero). These merge paths are most of a full static solve; the stone
proof removes them from probes buried in rock as the air proof does in caverns.

Corner sealing is decided by rasterized geometry on the transport lattice, not by
cell centres (`CornerSealed`, DDA.hlsl, used by `TraceLightSegmentLocal` and
`TraceDynamicPolar`). Two solid texels touching at one lattice corner form a closed
wall. A ray is stopped (transmittance 0; polar depth 1e6 for the rest of the ray)
when it crosses exactly through such a corner, or when it goes air → solid M →
air entering M across one axis and leaving across the other while the texel
diagonally opposite M across that corner is solid. Uniform cells take part as
whole regions using their exact boundary lines. Cells that share a grid vertex
but whose displaced or rounded silhouettes leave air at that corner stay open.
The old cell-centre rule fired only on exact cell-vertex crossings, so a ray
cutting the corner of one block passed between two diagonal blocks almost
unattenuated.

Lighting records the latest revision staged through the contiguous terrain change
journal. A matching revision uses its queued spatial facts; an unjournaled revision
still forces a full rebuild. The coordinator activates all edits in the stable
transport region plus its one-cell diagonal halo, including padding outside the
camera viewport. Proven irrelevant changes advance the consumed source revision
without recomputing unchanged fields. Their sequence/revision/region is logged
before acknowledgement. Reanchors compare old/new geometry and intersect every
retained ray dependency against their common field, so discarded outer coverage
cannot silently enter reused intervals. Unknown contributor revisions continue
to invalidate the full field. Classic AO follows the same spatial rule.

Production Metal tests now verify authored cascade density/directions, scalar vs
vector depth over 200704 receiver pixels, continuous/standing sources, per-texel
wall falloff, point-scaled zoom and eight world-region crossings including negative
X. Static atlas reuse matches the independent full-solve production reference
with zero changed packed words and zero static/world image error at every move.
Measured performance acceptance and physical HDR-output coverage are recorded
separately in WORLD_RENDER_GRID_EVIDENCE.html; these image checks alone do not
establish the 5 ms whole-frame target.

## Stationary-source transport invalidation (2026-10-01)

`DynamicLightTileCache.InvalidateAll` invalidates both receiver radiance and
polar optical depth. The latter depends on material/glow geometry, world
field origin, dimensions and generation, not only source pose and colour.
Previously geometry/reanchor invalidation cleared `_slotValid` but retained
`_slotPolarValid`; a parked source consequently reused optical depth from the
old transport domain. Camera receiver-coverage changes within the same field
retain rays through the separate rectangle comparison; they do not call this
full input invalidation. Source pose/colour changes still invalidate through
`NeedsPolarTrace`, without invalidating static cascades.

Production `StationarySource_ReanchorMatchesFreshTransport` holds the exact
source pose and compares retained output against a fresh same-input solve over
four field reanchors. Its right-hand 32×128 strip is newly revealed terrain
outside the original field; the test also requires nonzero recorded polar work
on every reanchor. The fixture explicitly uses a 0.5-cell near zone to exercise
polar lookup, restores session quality on teardown, and leaves raster/field
density 32, probes 4 and directions 64. It cannot pass by comparing only an
unchanged overlap or a dark image. Results and resource dimensions are recorded
in `lighting-parked-revealed-band-results.xml`.

`CommandBufferSampleScope` owns both BeginSample and EndSample; callers create
one scope per stage. Production Metal execution verifies the nesting, including
early returns. This changes profiling ownership, not radiance or pass count.

The traversal benchmark's deterministic image phase sets dithering at the
begin-camera-render boundary before URP captures camera data. The display owner
otherwise re-enables its authored temporal input periodically. The subscription
and original camera setting are restored before timed frames and in finally.
Reference-to-reference drift is asserted separately from reference-to-optimized
error; failing either prevents any performance acceptance.


### Original surface albedo (2026-10-08)

The original Transit/Perspective meshes and authored BaseMap projection remain active.
Until 2026-11-26 `KernOriginalSurfaceAlbedo` applied linear albedo tint
`(1, 0.38, 0.30)` in both Universal2D and LightingMaterialField; the tint is
removed (see "Surface backdrop" below). Occupancy, AO and HDR glow are unchanged.
Synthetic horizon relief/clouds/depth writes are removed. World reload updates the
existing horizon material altitude alongside the three ground materials.
Production captures, independent numeric field oracle and limits:
[original surface evidence](../design/surface-original-improvement.html).

The original surface color now samples a world-anchored 32×32 raster per cell.
Horizontal source density is 32 texels/cell; each original two-cell band is
resampled onto 64 presentation rows. Existing alpha UVs, occupancy/AO and glow
remain independent. The material field reads this raster with URP's
linear-repeat sampler; the texel size lives in UnityPerMaterial.

### Surface backdrop (2026-11-28)

The visible surface above the world is a 3D scene behind the 2D world.
`SurfaceBackdropScene` owns a perspective camera that renders into an HDR colour
target (`ARGBHalf`, 24-bit depth, transparent clear) once per frame before the
gameplay camera. `SurfaceRenderer` prints that target through the horizon quad,
which always covers exactly the gameplay camera's view, so target pixels land on
screen pixels.

`BackdropCameraPose` mirrors the gameplay camera: a one-cell block on the front
plane of the scene projects to one gameplay cell and the ground of the scene
lands on the surface line, at every zoom and camera height. The vertical field
of view is capped at 60 degrees; beyond it the eye dollies back. The scene is
anchored to the world (its x is the world cell) and cut in front of the nearest
block row: a ray that crosses the cut below the surface line draws nothing of
the scene, so the 2D world shows through. The rule holds for the sky and for
everything behind the broken edge (`KernBackdropPassesUnderTheSurface`,
`BackdropEdgeDepth`) and follows the surface line, not the horizon of the eye.
From deep underground the horizon lies far below the line: a rule that followed
it left a strip of sky showing through the rock, and with the sky gone the hazed
undersides of the far spires hung under the crust in its place. Only the broken
edge itself answers rays from below. The cut sits 1200 units in front of the
gameplay camera, beyond its far plane, so the 2D camera never draws the scene
meshes.

The wasteland meets the 2D world along a broken crust, not along a line.
Every column of the front row that stands (`BackdropContent.ReadColumn`)
hangs foundation blocks below the surface line: a ragged lip of single blocks with a
gap here and a tooth there, clusters two to four cells deep where the crust
broke off low, and open ground between them. The edge lies in shadow
(`KernBackdropEdgeLight`), as the foot of the heaps does in the reference: the
heaps darken over their last four and a half cells above the surface line and
the foundation blocks sink into dusk cell by cell. Behind them hangs the cut face
of the ground (`BackdropCrust.shader`, the second submesh of a ruins chunk):
the stone of the ruins packed dark in the shadow of the overhang, darker than
the blocks in front of it, one quad per column. Its face ends a little under
the foundation blocks of its column, each column at a depth of its own; under
its foot the overhang throws a shadow on the 2D world that thins out over two
cells. The crust is drawn after the opaque scene and writes straight colour
with coverage, so the horizon quad blends the 2D world through it. The
horizon quad draws above the blocks of the terrain
(`WorldRenderLayers.SurfaceBackdropSortingOrder`), so the broken edge covers
the rock that reaches the surface; whatever moves within two or three cells
under the crust passes behind its shadow.

Content is procedural and deterministic (`BackdropContent`): one-cell ruins in
48 depth rows streamed in 16-cell chunks, a wasteland floor and four bands of
rock spires streamed in 128-cell chunks, at most three chunks per frame. The
ruins are heaps of rubble: about one heap every fourteen cells, a dome of four
to nine blocks over twelve to twenty-four cells along the world that reaches
six to twenty cells into the depth, so that it is a mound and not a ridge. A mound three blocks
higher stands on a quarter of the heaps and a tower four blocks higher, three
cells wide, on a few; the heaps overlap, and where none reaches, the rubble of
the plain shows through. Over the first ten rows a tenth of the cells stand a
block higher and a tenth a block lower, so that no course of blocks runs on
along the heaps. Lamps stand on the heaps behind the front row. The spires
(`BackdropRockFieldFactory`) are pillars that narrow as they rise, in ledges,
and break at the crown into peaks that end at different heights; the spires of
a cluster stand shoulder to shoulder and step down from the tallest. The
surface holds no glowing blocks: they belong to the dungeons below. The sky is
the painted sky of the reference (`Visual/World/Surface/Backdrop/sky.png`),
read by azimuth and elevation; its lower rows dissolve into the glow of their
own stretch of sky, so the spires painted in it sink into the mist. The sun
disc and the lamps are HDR and feed the bloom.

The stone of the ruins is a grey khaki that breaks from soot to bone
(`BackdropMeshFactory.StoneAlbedos`, seven tones with fixed shares), and
`BackdropStone.hlsl` shades every face as a stone of its own: a dark seam
around the face, bevels whose normal leans towards the edge, its own stretch of
mottling, lumps about a fifth of a cell across and grit half that, so the stone
does not break into pixel noise where the player comes close, and a crack in
every other block. The blocks are cells of a lattice whose corners each give
way by up to 0.07 cell (`BackdropMeshFactory.Corner`), a corner being the same
place for every block around it: no two blocks are exact cubes, and the heaps
read as heaps rather than as masonry.
`BackdropMeshWriter` writes the meshes; a face carries its own coordinates on
itself and the stretch of the texture of its block. The key is the sun: it
stands at the elevation of the sun disc, behind the ruins, so only the tops of
the blocks and the ground catch it. The blocks take a fill of their own from
above and from the side of the viewer (`BackdropSceneLayout.FillLight`), and
the crown of every face leans up into it (`KernBackdropCrown`): the top 45
percent of a front is one step brighter than the body below it, the step
softening over a pixel and lying a little higher or lower on every block, so
each block reads as a cube with a lit top and a front in shade, as the blocks
of the heaps in the reference do, even where the eye stands too low to see the
real tops. The spires take a weak light from the side of the viewer as well
(`KernBackdropRockFill`), so their flutes show against the sky; the floor keeps
to the sun and the sky, and the crust to the sky alone. No face of a block
falls below the shade floor (`KernBackdropShadeFloor`): the sides it turns away
from both the key and the fill, and the foot of its faces where the bevel leans
away from the fill, stay dark stone and do not turn into black holes. The seam
and the fine detail thin out where they get narrower than a pixel, so the
blocks hold at every zoom. The ruins stand in clear air over the first ten
cells behind the cut (`BackdropSurfaceHazeStart`) and lose themselves in the
haze of the wasteland up to 44 cells behind it (`BackdropRuinsHazeRange`), so
the heaps keep their colour and the rows behind them sink away from the
viewer.
`BackdropAtmosphere.hlsl` authors colours as the display-linear light the frame
should reach the display with and inverts the URP Neutral curve under the +1
stop exposure, so the post chain prints them unchanged. Ground mist is
integrated along the view ray: it begins 26 cells behind the cut and thins with
the height above the ground, so lowlands and the feet of the spires vanish into
it while their crowns stay dark. Its colour is the haze line of the reference,
brighter towards the sun, and the lowest degrees of the sky pass into it.

Cost: one extra camera render per frame (a full-screen sky sample per covered
pixel, static meshes of about 2.1k faces per ruins chunk and 3k per rock
chunk, and the crust at one translucent quad per column of the front row), a
half-float colour target of the camera's pixel size with its depth
buffer (2064x964: about 24 MB), a 512x512 noise texture and a 2746x280 sky
texture. No allocation per frame while the camera stays inside its chunk range.
Performance on the production path is unverified.

Transit and Perspective no longer render: both stay enabled as the lighting-field
sources, and the transition texture still provides the alpha coverage of that
field. `KernOriginalSurfaceAlbedo` is removed: the material field publishes the
authored albedo unchanged through the same 32x32 raster, with unchanged
occupancy, AO and glow. `SurfaceSceneMaterialFieldPlayModeTests` is the
independent oracle — reflectance `(0.64, 0.16, 0.08)`, raster
`(0.9921875, 0.2578125, 0.08)`, emission `(1.28, 0.32, 0.16, 2)`.

## Raised terrain geometry (2026-10-27)

`TerrainWindowPublishedView` derives and publishes `TerrainVolumeTopology` from
accepted cell/type facts at commit. Exact shape-input comparison excludes
material-only bits. For a fixed window and type-shape table, changed cells and
their one-cell neighbourhood rebuild their contour entries; shared distorted
nodes are recomputed for that neighbourhood. Window moves, resize, distortion
changes and type-shape changes rebuild the full window. The topology version
changes only when the edge list or window changes, avoiding mesh uploads for
edits that leave the contour unchanged.
Square/wavy sides and cached, merged pixel contours for round blocks contribute
exposed edges. Internal physical faces do not contribute side geometry.

`TerrainVolumeMesh` presents stationary ground, actual side quads and foreground
in three ordered submeshes. When the viewport layout and wall count are unchanged,
only wall vertices are uploaded; the fixed ground/foreground vertices and indices
are retained. A wall-count or viewport-layout change rebuilds the complete mesh.
Ground/base vertices remain at height zero; wall tops
and face vertices share camera-relative forward perspective in `TerrainDepth.hlsl`.
Eye height is 32 cells, maximum physical height .5 cell, and projected vertex
movement snaps to 1/32 cell with a .5-cell displacement cap. Homogeneous clip W
preserves perspective side UV interpolation. Robot position is not an input.

Every shader vertex entry requires POSITION only. Physical fields retain their
8-byte half4 address format. Screen vertices are 16-byte float4 addresses; side
vertices pack exact integer cell addresses and biased 7-bit pixel endpoints into
POSITION. The GPU decodes this before view rejection and the normal window-relative
cell lookup. No TEXCOORD vertex stream is required, including for doors and older
recorded warmup vertex declarations. CPU/GPU known-value tests cover the encoding.

Visible-offset changes update globals without rebuilding the mesh. Out-of-view
side vertices exit before cell-buffer reads. Exposed ground is retained near
openings; interior solid masses retain background culling. Material/glow and AO
field geometry, clearing, color space, formats, revisions and solver order remain
unchanged. No new light resource or source is introduced.

`GraphicsSettingsController.UpdateTerrainDepthSettings` applies presentation
uniforms without a lighting reset. `SubmittedDepthCarrierQuads` retains its API
name and now counts actual submitted side quads. Topology/mesh logs report reason,
version, edge/vertex counts, CPU construction time and payload bytes. Verification
and outstanding production-image/GPU evidence are not available in this checkout;
production-path verification remains outstanding.

### Bloom extraction and reconstruction (2026-10-27)

World bloom applies its threshold to each original HDR scene pixel before the
world-anchored quarter-resolution 4×4 reduction. Emission eligibility is sampled
with point filtering; a pixel of scene-linear luminance `HdrSourceLuminance`
(1.5, paper-white units, before exposure) is a source by itself, so the HDR sun
disc and the lamps of the backdrop bloom without a glow texel. Pyramid reduction
uses a normalized 3×3 tent at fixed
source-texel radius 1; reconstruction uses the authored radius with the same
center/axis/diagonal weights. Additive RGB composition, HDR formats and the
existing energy normalization remain unchanged. This increases shader work
without changing texture allocations or pass count. The previously referenced
2026-10-27 bloom evidence record is absent from this checkout.

### Transient mining, heal and hurt sources (2026-10-27)

Mining sparks and native Heal/Hurt clips publish dynamic point sources from
per-frame linear RGB/coverage integrals and luminous centroids. Bz metadata is
computed by the animation decoder before releasing CPU pixels; native quad
clips reuse their source pixels at import. TransientEffectLight owns source
lifetime and shares negative IDs with cell-destruction sources. Active effects
resubmit every Update; unchanged values are deduplicated by the existing light
manager, and generation resets are repaired without advancing the animation.
No static glow or geometry revision is added. The previously referenced
2026-10-27 effect-emission evidence record is absent from this checkout.
