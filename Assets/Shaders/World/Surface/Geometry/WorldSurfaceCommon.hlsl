#ifndef KERN_WORLD_SURFACE_COMMON_INCLUDED
#define KERN_WORLD_SURFACE_COMMON_INCLUDED

#include "Assets/Shaders/Terrain/Autotiling/TerrainTileAddressing.hlsl"

float2 KernResolveRedRockUv(
    float2 worldPosition,
    float2 tileCount,
    float worldHeight)
{
    float2 cell = floor(worldPosition);
    float2 localUv = frac(worldPosition);
    float serverCellY = (worldHeight - 1.0) - cell.y;
    return KernResolveTerrainSheetUv(
        float2(cell.x, serverCellY),
        localUv,
        tileCount,
        0.0,
        0.0);
}

float KernWrapSurfaceU(float u)
{
    return frac(u);
}

float2 KernResolveSurfaceUv(
    float2 uv,
    float2 worldPosition,
    float2 baseMapTileCount,
    float worldHeight)
{
#if defined(KERN_SURFACE_REDROCK)
    return KernResolveRedRockUv(
        worldPosition,
        baseMapTileCount,
        worldHeight);
#elif defined(KERN_SURFACE_TRANSIT)
    return float2(KernWrapSurfaceU(uv.x), saturate(uv.y));
#else
    return uv;
#endif
}

// World cells contain exactly 32 presentation samples on each axis. The color
// raster feeds the lighting material field only; the visible surface above the
// world is the horizon backdrop.
float2 KernSurfaceColorRasterUv(float2 worldPosition, float worldHeight, float2 textureSize)
{
    float2 samplePosition = (floor(worldPosition * 32.0) + 0.5) / 32.0;
#if defined(KERN_SURFACE_PERSPECTIVE)
    const float bandBottom = 2.0;
#else
    const float bandBottom = 0.0;
#endif
    return float2(-samplePosition.x * 32.0 / textureSize.x,
        saturate((samplePosition.y - worldHeight - bandBottom) / 2.0));
}

#endif
