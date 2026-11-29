#nullable enable

using System;
using UnityEngine;

namespace Kern.World;

/// <summary>
/// The rock field behind the ruins of the backdrop, in scene space: the floor of the
/// plains and the spires that rise from the haze.
/// </summary>
internal static class BackdropRockFieldFactory
{
    private const int CoreSides = 12;
    private const int CoreLevels = 13;
    private const int ProngSides = 5;
    private const int ProngLevels = 6;
    private const int FarSides = 4;
    private const int FarLevels = 3;

    private static readonly Color s_rockAlbedo = new(0.11f, 0.105f, 0.06f);
    private static readonly Color s_groundAlbedo = new(0.06f, 0.058f, 0.022f);

    // Spires behind the ruins, band by band: depth, cluster spacing, share of occupied
    // clusters, base radius, height and number of spires per cluster. Radii grow with the
    // depth so every band keeps its share of the field of view: near bands hold few broad
    // spires, far bands a dense jagged ridge.
    private readonly struct RockBand
    {
        public RockBand(float depth, float spacing, float presence, float minRadius, float maxRadius,
            float minHeight, float maxHeight, int minTowers, int maxTowers)
        {
            Depth = depth;
            Spacing = spacing;
            Presence = presence;
            MinRadius = minRadius;
            MaxRadius = maxRadius;
            MinHeight = minHeight;
            MaxHeight = maxHeight;
            MinTowers = minTowers;
            MaxTowers = maxTowers;
        }

        public float Depth { get; }

        public float Spacing { get; }

        public float Presence { get; }

        public float MinRadius { get; }

        public float MaxRadius { get; }

        public float MinHeight { get; }

        public float MaxHeight { get; }

        public int MinTowers { get; }

        public int MaxTowers { get; }
    }

    private static readonly RockBand[] s_rockBands =
    {
        new(84f, 52f, 0.60f, 5.0f, 8.0f, 20f, 32f, 1, 3),
        new(150f, 34f, 0.55f, 5.0f, 8.5f, 24f, 38f, 1, 3),
        new(240f, 28f, 0.65f, 4.0f, 6.5f, 11f, 19f, 1, 3),
        new(340f, 20f, 0.80f, 3.5f, 6.0f, 8f, 13f, 2, 4),
    };

    /// <summary>Rock field behind the ruins: the wasteland floor and its spires.</summary>
    public static Mesh BuildRockField(int firstCell, int cellCount)
    {
        var writer = new BackdropMeshWriter();
        WriteRockField(writer, firstCell, cellCount);
        return writer.ToMesh($"SurfaceBackdrop Rock Field {firstCell}");
    }

    /// <summary>Writes the rock field of one stretch of the world into <paramref name="writer"/>.</summary>
    internal static void WriteRockField(BackdropMeshWriter writer, int firstCell, int cellCount)
    {
        float end = BackdropSceneLayout.GroundEndDepth;
        writer.AddFace(
            new Vector3(firstCell, 0f, 0f),
            new Vector3(firstCell, 0f, end),
            new Vector3(firstCell + cellCount, 0f, end),
            new Vector3(firstCell + cellCount, 0f, 0f),
            Vector3.up,
            s_groundAlbedo,
            BackdropMeshFactory.MaterialGround,
            1f);

        int lastCell = firstCell + cellCount;
        for (int band = 0; band < s_rockBands.Length; band++)
        {
            RockBand rock = s_rockBands[band];
            float reach = rock.Spacing + rock.MaxRadius * 2f;
            int firstCluster = Mathf.FloorToInt((firstCell - reach) / rock.Spacing) - 1;
            int lastCluster = Mathf.CeilToInt((lastCell + reach) / rock.Spacing) + 1;
            for (int cluster = firstCluster; cluster <= lastCluster; cluster++)
            {
                if (BackdropContent.Hash01(cluster, band, 81, 0) < 1f - rock.Presence)
                {
                    continue;
                }

                float clusterX = cluster * rock.Spacing
                    + (BackdropContent.Hash01(cluster, band, 82, 0) - 0.5f) * rock.Spacing * 0.6f;
                float clusterZ = rock.Depth + (BackdropContent.Hash01(cluster, band, 83, 0) - 0.5f) * rock.Spacing * 0.5f;

                // The spires of a cluster are of one size and stand shoulder to shoulder:
                // the first is the tallest and the others step down from it.
                float fullHeight = rock.MinHeight + BackdropContent.Hash01(cluster, band, 87, 0) * (rock.MaxHeight - rock.MinHeight);
                float radius = rock.MinRadius + BackdropContent.Hash01(cluster, band, 88, 0) * (rock.MaxRadius - rock.MinRadius);
                int towers = rock.MinTowers
                    + (int)(BackdropContent.Hash01(cluster, band, 84, 0) * (rock.MaxTowers - rock.MinTowers + 1));
                for (int tower = 0; tower < Mathf.Min(towers, rock.MaxTowers); tower++)
                {
                    int salt = tower * 64 + band;
                    float height = tower == 0
                        ? fullHeight
                        : fullHeight * (0.55f + 0.3f * BackdropContent.Hash01(cluster, salt, 89, 0));
                    AddTower(
                        writer,
                        clusterX + (BackdropContent.Hash01(cluster, salt, 85, 0) - 0.5f) * rock.MaxRadius * 1.6f,
                        clusterZ + (BackdropContent.Hash01(cluster, salt, 86, 0) - 0.5f) * rock.MaxRadius * 0.8f,
                        height,
                        radius,
                        cluster,
                        salt,
                        band >= 2);
                }
            }
        }
    }

    // A spire: a pillar of rock that narrows as it rises, in ledges, and breaks at its crown
    // into peaks that end at different heights around the tallest one, as a weathered pillar
    // of rock does.
    private static void AddTower(
        BackdropMeshWriter writer,
        float centerX,
        float centerZ,
        float height,
        float radius,
        int cluster,
        int salt,
        bool distant)
    {
        // The pillar stands this share of the height and gives up this share of its width on
        // the way; its peaks rise from inside its top.
        float bodyShare = 0.58f + 0.12f * BackdropContent.Hash01(cluster, salt, 93, 0);
        float taper = 0.5f + 0.15f * BackdropContent.Hash01(cluster, salt, 94, 0);
        float bodyTop = height * bodyShare;
        float topRadius = radius * (1f - taper * bodyShare);
        AddColumn(
            writer, centerX, centerZ, 0f, bodyTop, radius, radius * 0.25f, taper, 0f, !distant,
            cluster, salt, distant ? FarSides + 2 : CoreSides, distant ? FarLevels + 1 : CoreLevels);

        int peaks = (distant ? 1 : 2) + (int)(BackdropContent.Hash01(cluster, salt, 97, 0) * (distant ? 1.6f : 2.6f));
        float turn = BackdropContent.Hash01(cluster, salt, 98, 0) * Mathf.PI * 2f;
        for (int peak = 0; peak < peaks; peak++)
        {
            int seed = 1 + salt + peak * 256;
            bool tallest = peak == 0;
            float angle = turn + Mathf.PI * 2f * peak / peaks
                + (BackdropContent.Hash01(cluster, seed, 99, 0) - 0.5f) * 0.8f;
            float place = BackdropContent.Hash01(cluster, seed, 85, 0);
            float reach = BackdropContent.Hash01(cluster, seed, 88, 0);
            float peakRadius = topRadius * (tallest ? 0.62f + 0.18f * reach : 0.45f + 0.25f * reach);
            float offset = topRadius * (tallest ? 0.25f * place : 0.3f + 0.5f * place);
            AddColumn(
                writer,
                centerX + Mathf.Cos(angle) * offset,
                centerZ + Mathf.Sin(angle) * offset * 0.7f,
                bodyTop - peakRadius * 0.8f,
                tallest ? height : height * (0.78f + 0.15f * BackdropContent.Hash01(cluster, seed, 87, 0)),
                peakRadius,
                peakRadius * 0.35f,
                0.4f,
                0.3f,
                false,
                cluster,
                seed,
                distant ? FarSides : ProngSides,
                distant ? FarLevels : ProngLevels);
        }
    }

    // One column of rock: an irregular polygon swept upwards from `bottom` to `height`.
    // Every side keeps its own depth and tone and drifts only a little, so the column is
    // fluted like rock rather than stacked bulges. A column in ledges stands a little wider
    // or narrower at every level than the taper alone would make it. `taper` is the share of
    // its width a column gives up from bottom to top and `tip` the share it gives up again
    // near its crown, which turns a peak into a point and leaves a pillar broken off.
    private static void AddColumn(
        BackdropMeshWriter writer,
        float centerX,
        float centerZ,
        float bottom,
        float height,
        float radius,
        float lean,
        float taper,
        float tip,
        bool ledges,
        int cluster,
        int seed,
        int sides,
        int levels)
    {
        float leanX = (BackdropContent.Hash01(cluster, seed + 71, 93, 0) - 0.5f) * 2f * lean;
        float leanZ = (BackdropContent.Hash01(cluster, seed + 72, 93, 0) - 0.5f) * lean;
        float step = Mathf.PI * 2f / sides;
        var ring = new Vector3[levels + 1][];
        for (int level = 0; level <= levels; level++)
        {
            float rise = (float)level / levels;
            float ledge = ledges ? 1f + 0.08f * (BackdropContent.Hash01(cluster, seed + 61 + level, 93, 0) - 0.5f) : 1f;
            float reach = radius * (1f - taper * rise) * (1f - tip * Mathf.SmoothStep(0.75f, 1f, rise)) * ledge;
            var points = new Vector3[sides];
            for (int side = 0; side < sides; side++)
            {
                float depth = 0.70f + 0.60f * BackdropContent.Hash01(cluster, seed + 11 + side, 90, 0);
                float drift = 0.94f + 0.12f * BackdropContent.Hash01(cluster, seed + 51 + side * 7 + level, 96, 0);
                float angle = step * side
                    + (BackdropContent.Hash01(cluster, seed + 31 + side, 92, 0) - 0.5f) * step * 0.5f;
                float top = level == levels ? 1f - 0.06f * BackdropContent.Hash01(cluster, seed + 91 + side, 95, 0) : 1f;
                points[side] = new Vector3(
                    centerX + leanX * rise + Mathf.Cos(angle) * reach * depth * drift,
                    bottom + (height - bottom) * rise * top,
                    centerZ + leanZ * rise + Mathf.Sin(angle) * reach * depth * drift);
            }

            ring[level] = points;
        }

        for (int level = 0; level < levels; level++)
        {
            float ambient = 0.62f + 0.38f * ((float)level / levels);
            Vector3[] lower = ring[level];
            Vector3[] upper = ring[level + 1];
            float winding = Winding(lower);
            for (int side = 0; side < sides; side++)
            {
                // Every flute keeps its own tone from its foot to its crown, so a pillar
                // reads as fluted rock and not as a stack of bulges.
                Color albedo = s_rockAlbedo * (0.78f + 0.44f * BackdropContent.Hash01(cluster, seed + 11 + side, 94, 0));
                int next = (side + 1) % sides;
                Vector3 a = lower[side];
                Vector3 b = lower[next];
                Vector3 c = upper[next];
                Vector3 d = upper[side];
                // The outward side of the face follows the winding of the polygon it belongs
                // to, which also holds where the flute makes the polygon concave.
                Vector3 outward = new Vector3((b.z - a.z) * winding, 0f, -(b.x - a.x) * winding);
                Vector3 normal = Vector3.Cross(b - a, d - a);
                if (Vector3.Dot(normal, outward) < 0f)
                {
                    (b, d) = (d, b);
                    normal = -normal;
                }

                writer.AddFace(a, b, c, d, normal.normalized, albedo, BackdropMeshFactory.MaterialRock, ambient);
            }
        }

        Vector3[] topRing = ring[levels];
        Vector3 apex = topRing[0];
        for (int side = 1; side < sides; side++)
        {
            apex += topRing[side];
        }

        apex /= sides;
        for (int side = 0; side < sides; side++)
        {
            Vector3 a = topRing[side];
            Vector3 b = topRing[(side + 1) % sides];
            Vector3 normal = Vector3.Cross(a - apex, b - apex);
            if (normal.y < 0f)
            {
                (a, b) = (b, a);
                normal = -normal;
            }

            writer.AddFace(apex, a, b, apex, normal.normalized, s_rockAlbedo * 1.15f,
                BackdropMeshFactory.MaterialRock, 1f);
        }
    }

    /// <summary>Signed area of a ring seen from above: positive when it winds one way round.</summary>
    private static float Winding(Vector3[] ring)
    {
        float twiceArea = 0f;
        for (int side = 0; side < ring.Length; side++)
        {
            Vector3 a = ring[side];
            Vector3 b = ring[(side + 1) % ring.Length];
            twiceArea += a.x * b.z - b.x * a.z;
        }

        return twiceArea >= 0f ? 1f : -1f;
    }
}
