#nullable enable

using UnityEngine;

namespace Kern.World;

/// <summary>
/// Procedural content of the backdrop: heaps of rubble along the cut in front, a plain and
/// a rock field behind. Every query is a pure function of the world cell, so the scene is
/// identical for every client and every visit. The ruins stand on the lattice of the world
/// itself, like the cubes of the crust of the reference: a block is one world cell, and
/// heights and hangs count blocks.
/// </summary>
internal static class BackdropContent
{
    /// <summary>Blocks of the lowest heap of rubble along the cut.</summary>
    public const int LowestHeap = 4;

    /// <summary>Blocks of the highest heap, before a mound or a tower stands on it.</summary>
    public const int HighestHeap = 9;

    /// <summary>Blocks a tower adds to the heap it stands on.</summary>
    public const int TowerRise = 4;

    /// <summary>Blocks in the tallest column of the ruins: a tower on the highest heap.</summary>
    public const int TallestColumn = HighestHeap + TowerRise;

    /// <summary>Deepest that the foundation blocks of the crust hang below the surface line.</summary>
    public const int DeepestHang = 4;

    // The broken edge of the crust along the world: a broad field picks the clusters that
    // broke off deep, a rough one splinters their rims. A column hangs one block deeper for
    // every threshold its edge value exceeds.
    private static readonly (float Scale, int Seed, float Weight)[] s_edgeFields =
    {
        (7f, 61, 0.68f),
        (2.3f, 65, 0.32f),
    };

    private static readonly float[] s_edgeThresholds = { 0.41f, 0.52f, 0.60f, 0.68f };

    // The lip of single blocks along the edge is ragged: this share of the columns below the
    // first threshold still hang one block, and this share of the lip broke off with them.
    private const float SingleHangShare = 0.5f;
    private const float BrokenLipShare = 0.3f;

    // Heaps of rubble stand along the cut, about one every HeapSpacing cells. A heap is a
    // dome over the cells: it rises to its height, LowestHeap to HighestHeap blocks, at its
    // centre cell and falls to the ground over HeapNarrowest to HeapWidest of the spacing
    // along the world and over that again HeapShallowest to HeapDeepest into the depth, so
    // it is a mound and not a ridge. Its centre lies HeapNearest to HeapFarthest cells
    // behind the cut. The domes overlap; where none reaches, the plain shows through.
    private const float HeapSpacing = 14f;
    private const float HeapCentreJitter = 0.6f;
    private const float HeapNarrowest = 0.45f;
    private const float HeapWidest = 0.85f;
    private const float HeapShallowest = 0.5f;
    private const float HeapDeepest = 0.85f;
    private const float HeapNearest = 2.5f;
    private const float HeapFarthest = 8f;
    private const float HeapReach = HeapSpacing * (HeapWidest + HeapCentreJitter * 0.5f) + 1f;

    // On MoundShare of the heaps stands a mound: a second dome, MoundRise blocks taller and
    // MoundWidth of the heap's half-width wide, set off the centre of the heap. On
    // TowerShare stands a tower: TowerRise blocks more, over about three cells.
    private const float MoundShare = 0.25f;
    private const int MoundRise = 3;
    private const float MoundWidth = 0.42f;
    private const float MoundOffset = 0.5f;
    private const float MoundDepth = 0.45f;
    private const float TowerShare = 0.06f;
    private const float TowerHalfWidth = 1.6f;
    private const float TowerOffset = 0.4f;

    // The first LooseRows from the cut lie loose: the crust closes there, and this share of
    // their standing columns lost their top block.
    private const int LooseRows = 10;
    private const float CollapseShare = 0.18f;

    // The heaps are a jumble of cubes, as the crust of the reference: every column stands up
    // to Jumble blocks off its neighbours, and lumps about LumpScale cells across lift or
    // lower whole patches by a block, so no course of tops runs on along a heap.
    private const float LumpScale = 2.5f;
    private const float Lump = 1f;
    private const float Jumble = 2f;

    // The crust closes along the cut: every column of the loose rows stands at least this
    // many blocks, so the heaps pass into the 2D world over rubble and never over open
    // ground, as the crust of the reference does.
    private const int CrustFloor = 2;

    // Behind the heaps lies a plain of low rubble that sinks into the mist, with mounds of
    // its own on it.
    private const float PlainMoundCut = 0.56f;
    private const float GroundRubbleShare = 0.35f;

    // A lamp stands on this share of the standing blocks of the heaps behind the front row:
    // about one every five cells of the world, as in the reference.
    private const float LampShare = 0.025f;

    private readonly struct Heap
    {
        public Heap(
            int centreX,
            int centreZ,
            float halfWidth,
            float halfDepth,
            int height,
            int crownX,
            float crownHalfWidth,
            int crownRise)
        {
            CentreX = centreX;
            CentreZ = centreZ;
            HalfWidth = halfWidth;
            HalfDepth = halfDepth;
            Height = height;
            CrownX = crownX;
            CrownHalfWidth = crownHalfWidth;
            CrownRise = crownRise;
        }

        public int CentreX { get; }

        public int CentreZ { get; }

        public float HalfWidth { get; }

        public float HalfDepth { get; }

        public int Height { get; }

        /// <summary>Cell a mound or a tower stands on: the centre of the heap when none does.</summary>
        public int CrownX { get; }

        /// <summary>Half-width of a mound or a tower along the world; zero without one.</summary>
        public float CrownHalfWidth { get; }

        /// <summary>Blocks the mound or the tower adds to the heap.</summary>
        public int CrownRise { get; }
    }

    public readonly struct RuinsColumn
    {
        public RuinsColumn(int height, bool collapsedTop, int hang)
        {
            Height = height;
            CollapsedTop = collapsedTop;
            Hang = hang;
        }

        /// <summary>Blocks stacked on the ground; the top one is missing when it collapsed.</summary>
        public int Height { get; }

        public bool CollapsedTop { get; }

        /// <summary>Foundation blocks that hang below the surface line in front of the cut.</summary>
        public int Hang { get; }

        public int TopIndex => Height - 1;

        /// <summary>Blocks stacked on top of the one at <paramref name="y"/>.</summary>
        public int Above(int y) => Mathf.Max(0, Height - 1 - y - (CollapsedTop ? 1 : 0));

        public bool IsSolid(int y) =>
            y >= -Hang && y < Height && !(y == TopIndex && CollapsedTop);
    }

    /// <summary>
    /// The column of blocks on the cell <paramref name="x"/> of the world in row
    /// <paramref name="z"/> of the depth. A row lies beyond the ruins and holds nothing from
    /// <see cref="BackdropSceneLayout.RuinsDepthCells"/> out. The front row stands in front
    /// of the cut face of the ground, so its blocks hang below the surface line as
    /// foundation blocks, where the eye sees them against the 2D world.
    /// </summary>
    public static RuinsColumn ReadColumn(int x, int z)
    {
        if (z < 0 || z >= BackdropSceneLayout.RuinsDepthCells)
        {
            return default;
        }

        int height = ColumnHeight(x, z);
        bool collapsedTop = height > 1 && Hash01(x, height - 1, z, 41) < CollapseShare;
        int hang = z < BackdropSceneLayout.CrustSetback && height > 0 ? Hang(x) : 0;
        return new RuinsColumn(height, collapsedTop, hang);
    }

    // Blocks on a cell of the ruins: the tallest heap over it or a mound of the plain, or a
    // loose block of its rubble, each standing at a height of its own around it; the crust
    // never opens over the loose rows.
    private static int ColumnHeight(int x, int z)
    {
        int height = Mathf.Max(PlainHeight(x, z), HeapHeight(x, z));
        if (height == 0 && Hash01(x, z, 33, 0) < GroundRubbleShare)
        {
            height = 1;
        }

        if (height > 0)
        {
            float lump = Fbm2(x / LumpScale, z / (LumpScale * 0.5f), 131) - 0.5f;
            float jumble = Hash01(x, z, 135, 0) - 0.5f;
            height += Mathf.RoundToInt(lump * 2f * Lump) + Mathf.RoundToInt(jumble * 2f * Jumble);
        }

        if (z < LooseRows)
        {
            height = Mathf.Max(height, CrustFloor);
        }

        return Mathf.Clamp(height, 0, TallestColumn);
    }

    // Blocks of the tallest heap over a cell: the dome of a heap, or of the mound or the
    // tower on it.
    private static int HeapHeight(int x, int z)
    {
        int first = Mathf.FloorToInt((x - HeapReach) / HeapSpacing);
        int last = Mathf.CeilToInt((x + HeapReach) / HeapSpacing);
        float top = 0f;
        for (int index = first; index <= last; index++)
        {
            Heap heap = ReadHeap(index);
            top = Mathf.Max(top, heap.Height * Dome(x, heap.CentreX, heap.HalfWidth) * Dome(z, heap.CentreZ, heap.HalfDepth));
            if (heap.CrownRise > 0)
            {
                float crownDepth = Mathf.Min(heap.HalfDepth * MoundDepth, heap.CrownHalfWidth * 2f);
                top = Mathf.Max(
                    top,
                    (heap.Height + heap.CrownRise) * Dome(x, heap.CrownX, heap.CrownHalfWidth) * Dome(z, heap.CentreZ, crownDepth));
            }
        }

        return Mathf.RoundToInt(top);
    }

    private static Heap ReadHeap(int index)
    {
        float centre = index * HeapSpacing + (Hash01(index, 82, 0, 0) - 0.5f) * HeapSpacing * HeapCentreJitter;
        int height = LowestHeap + (int)(Hash01(index, 87, 0, 0) * (HighestHeap + 1 - LowestHeap));
        float halfWidth = HeapSpacing * Mathf.Lerp(HeapNarrowest, HeapWidest, Hash01(index, 88, 0, 0));
        int centreZ = Mathf.RoundToInt(Mathf.Lerp(HeapNearest, HeapFarthest, Hash01(index, 83, 0, 0)));
        float halfDepth = halfWidth * Mathf.Lerp(HeapShallowest, HeapDeepest, Hash01(index, 89, 0, 0));
        int centreX = Mathf.RoundToInt(centre);

        float roll = Hash01(index, 91, 0, 0);
        if (roll < TowerShare)
        {
            return new Heap(
                centreX, centreZ, halfWidth, halfDepth, height,
                Mathf.RoundToInt(centre + (Hash01(index, 93, 0, 0) - 0.5f) * halfWidth * TowerOffset), TowerHalfWidth, TowerRise);
        }

        if (roll < TowerShare + MoundShare)
        {
            return new Heap(
                centreX, centreZ, halfWidth, halfDepth, height,
                Mathf.RoundToInt(centre + (Hash01(index, 92, 0, 0) - 0.5f) * halfWidth * MoundOffset), halfWidth * MoundWidth,
                MoundRise);
        }

        return new Heap(centreX, centreZ, halfWidth, halfDepth, height, centreX, 0f, 0);
    }

    /// <summary>Height of a dome at a cell: one over its centre cell, zero from its half-width out.</summary>
    private static float Dome(int cell, int centre, float halfWidth)
    {
        float across = (cell - centre) / halfWidth;
        return Mathf.Max(0f, 1f - across * across);
    }

    // Mounds of low rubble lie behind the heaps and sink into the mist. They stay under the
    // heaps: two blocks near the cut, three far back.
    private static int PlainHeight(int x, int z)
    {
        int cap = 1 + (int)(2f * Mathf.SmoothStep(0f, 1f, (z - LooseRows) / 22f));
        float cut = PlainMoundCut - 0.06f * Mathf.SmoothStep(0f, 1f, (z - 14f) / 16f);
        float field = Fbm2(x / (14f + z * 0.2f), z / 9f, 71);
        return field > cut
            ? 1 + Mathf.Min(cap, (int)((field - cut) / (0.72f - cut) * cap + 0.5f))
            : 0;
    }

    /// <summary>
    /// Foundation blocks that the crust of the wasteland hangs below the surface line at the
    /// cell <paramref name="x"/>: a ragged lip of single blocks with a gap here and a tooth
    /// there, clusters two to <see cref="DeepestHang"/> blocks deep where the crust broke
    /// off low, and open ground where nothing hangs.
    /// </summary>
    public static int Hang(int x)
    {
        float edge = 0f;
        foreach ((float scale, int seed, float weight) in s_edgeFields)
        {
            edge += weight * Fbm2(x / scale, 0.5f, seed);
        }

        int hang = 0;
        while (hang < DeepestHang && edge > s_edgeThresholds[hang])
        {
            hang++;
        }

        if (hang == 0)
        {
            return Hash01(x, 0, 61, 1) < SingleHangShare ? 1 : 0;
        }

        return hang == 1 && Hash01(x, 0, 67, 1) < BrokenLipShare ? 0 : hang;
    }

    /// <summary>
    /// Material of a block: 0 stone, 1 pale. About one top in sixteen is a pale block, as
    /// the pale blocks lie scattered over the heaps of the reference. The surface holds no
    /// glowing blocks: those belong to the dungeons below and must not show above ground.
    /// </summary>
    public static int BlockMaterial(int x, int y, int z, bool isTop) =>
        isTop && Hash01(x, y, z, 53) > 0.94f ? 1 : 0;

    public static bool HasLamp(int x, int z, in RuinsColumn column) =>
        z >= BackdropSceneLayout.CrustSetback && z < LooseRows && column.Height > 1 && !column.CollapsedTop
        && Hash01(x, z, 63, 0) < LampShare;

    /// <summary>Deterministic float hash in [0, 1).</summary>
    public static float Hash01(int a, int b, int c, int d)
    {
        uint hash = 0x811C9DC5;
        hash = MixByte(hash, a);
        hash = MixByte(hash, b);
        hash = MixByte(hash, c);
        hash = MixByte(hash, d);
        hash ^= hash >> 13;
        hash *= 0x5BD1E995;
        hash ^= hash >> 15;
        return (hash & 0xFFFFFF) / 16777216f;
    }

    private static uint MixByte(uint hash, int value)
    {
        uint raw = (uint)value;
        for (int shift = 0; shift < 32; shift += 8)
        {
            hash ^= (raw >> shift) & 0xFF;
            hash *= 0x01000193;
        }

        return hash;
    }

    public static float Noise2(float x, float y, int seed)
    {
        int cellX = Mathf.FloorToInt(x);
        int cellY = Mathf.FloorToInt(y);
        float fractionX = Smooth(x - cellX);
        float fractionY = Smooth(y - cellY);
        float near = Mathf.Lerp(Hash01(cellX, cellY, seed, 0), Hash01(cellX + 1, cellY, seed, 0), fractionX);
        float far = Mathf.Lerp(Hash01(cellX, cellY + 1, seed, 0), Hash01(cellX + 1, cellY + 1, seed, 0), fractionX);
        return Mathf.Lerp(near, far, fractionY);
    }

    public static float Fbm2(float x, float y, int seed)
    {
        float total = 0f;
        float weight = 1f;
        float norm = 0f;
        for (int octave = 0; octave < 3; octave++)
        {
            total += Noise2(x, y, seed + octave * 101) * weight;
            norm += weight;
            x = x * 2.13f + 7.7f;
            y = y * 2.13f + 3.1f;
            weight *= 0.5f;
        }

        return total / norm;
    }

    private static float Smooth(float fraction)
    {
        fraction = Mathf.Clamp01(fraction);
        return fraction * fraction * (3f - 2f * fraction);
    }
}
