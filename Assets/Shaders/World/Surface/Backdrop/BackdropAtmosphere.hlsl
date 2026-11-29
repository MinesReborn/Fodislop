#ifndef KERN_BACKDROP_ATMOSPHERE_INCLUDED
#define KERN_BACKDROP_ATMOSPHERE_INCLUDED

#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"

TEXTURE2D(_BackdropNoise);
SAMPLER(sampler_BackdropNoise);
TEXTURE2D(_BackdropSky);
SAMPLER(sampler_BackdropSky);

// y = world height of the surface line (the ground of the backdrop), z = world depth of
// the front faces of the nearest block row; the scene is cut there for the 2D world.
float4 _BackdropGround;
// xyz = direction towards the key light, w = its strength.
float4 _BackdropKeyLight;
// xyz = direction towards the sun disc, w = cosine of its angular radius.
float4 _BackdropSunDisc;

// The broken edge of the wasteland lies within this many cells behind the cut: the foundation
// blocks of the front row that hang below the surface line and the cut face of the ground
// behind them. It is the passage into the 2D world and answers rays from below the surface
// line; everything farther back answers only to rays that pass the cut above it.
static const float BackdropEdgeDepth = 1.25;

/// <summary>
/// True when the ray from the eye towards a point of the scene crosses the cut, this far
/// behind the front faces of the nearest block row, below the surface line: the ray looks
/// into the 2D world, and nothing of the wasteland may answer it.
/// </summary>
bool KernBackdropPassesUnderTheSurface(float3 eye, float3 towards, float depthBehindTheCut)
{
    bool forward = towards.z > 0.0;
    float reach = forward ? (_BackdropGround.z + depthBehindTheCut - eye.z) / towards.z : 0.0;
    return forward && eye.y + towards.y * reach < _BackdropGround.y;
}

// The painted sky of the reference: the picture spans this many degrees of azimuth and
// its rows run from the horizon up to this elevation.
static const float BackdropSkySpanDegrees = 112.0;
static const float BackdropSkyTopDegrees = 20.0;
// Radiance of the sun disc in paper-white units: above the bloom threshold on purpose.
static const float3 BackdropSunSceneColor = float3(3.0, 1.7, 0.35);

// Ground mist. It begins this many cells behind the cut and thins with the height above the
// ground, so lowlands vanish into it while the crowns of the spires stay dark against the
// sky. Its colour is the haze line of the reference, a little brighter towards the sun; the
// lowest degrees of the sky pass into the same colour, so sky, mist and far ground meet.
static const float BackdropMistStart = 26.0;
static const float BackdropMistHeight = 8.0;
static const float BackdropMistDensity = 0.010;
// The thin haze lies over the whole depth of the wasteland: a spire of the nearest band
// loses a ninth of itself to it, one of the farthest band two fifths, so the bands lie one
// behind the other in the air instead of side by side on one plane.
static const float BackdropThinHazeDensity = 0.0016;
// Optical depth that the haze of a surface with a haze range of its own reaches at the end
// of that range. The haze sets in over this many cells behind the cut: the heaps keep
// their colour there, and the rows behind them sink away.
static const float BackdropSurfaceHazeDepth = 1.2;
static const float BackdropSurfaceHazeStart = 8.0;
static const float3 BackdropMistColor = float3(0.050, 0.041, 0.008);
static const float3 BackdropMistSunColor = float3(0.082, 0.062, 0.008);
static const float BackdropMistSunSpreadDegrees = 30.0;
static const float BackdropHorizonFadeDegrees = 2.5;

float KernBackdropNoise(float2 uv)
{
    return SAMPLE_TEXTURE2D(_BackdropNoise, sampler_BackdropNoise, uv).r;
}

// One texture wrap holds 64 lattice cells, so the base feature spans 1 / (64 * scale) cells.
float KernBackdropFbm(float2 uv)
{
    return SAMPLE_TEXTURE2D(_BackdropNoise, sampler_BackdropNoise, uv).r * 0.5333
        + SAMPLE_TEXTURE2D(_BackdropNoise, sampler_BackdropNoise, uv * 2.03 + float2(0.37, 0.61)).g * 0.2667
        + SAMPLE_TEXTURE2D(_BackdropNoise, sampler_BackdropNoise, uv * 4.10 + float2(0.71, 0.19)).b * 0.1333
        + SAMPLE_TEXTURE2D(_BackdropNoise, sampler_BackdropNoise, uv * 8.21 + float2(0.13, 0.83)).a * 0.0667;
}

// Surface detail is looked up along the dominant axis of each face.
float2 KernBackdropDetailUv(float3 positionWS, float3 normalWS, float scale, float seed)
{
    float3 weight = abs(normalWS);
    return (positionWS.xy * weight.z + positionWS.zy * weight.x + positionWS.xz * weight.y)
        * scale + float2(seed * 7.31, seed * 3.17);
}

// Independent value for every cell of the world, for detail that changes from block to
// block. The sample sits on the centre of a lattice cell, so the value does not blend
// into the one of the cells next to it.
float KernBackdropCellHash(float2 cell)
{
    return SAMPLE_TEXTURE2D_LOD(_BackdropNoise, sampler_BackdropNoise, (cell + 0.5) / 64.0, 0).g;
}

// URP NeutralTonemap from Core's Color.hlsl under the project's +1 stop exposure:
// scene = inverse curve (display-linear) / 2.
float KernBackdropSceneFromDisplay(float display)
{
    const float a = 0.2;
    const float b = 0.29;
    const float c = 0.24;
    const float d = 0.272;
    const float e = 0.02;
    const float f = 0.3;
    const float whiteScale = 1.313386135451226;
    display = max(display, 0.0);
    float curve = display * (1.0 / whiteScale) + e / f;
    float squared = a * (1.0 - curve);
    float single = b * (c - curve);
    float constant = d * (e - curve * f);
    float scaled = abs(squared) > 1e-5
        ? (-single + sqrt(max(single * single - 4.0 * squared * constant, 0.0))) / (2.0 * squared)
        : -constant / single;
    return scaled * (0.5 / whiteScale);
}

float3 KernBackdropSceneFromDisplay(float3 display)
{
    return float3(
        KernBackdropSceneFromDisplay(display.r),
        KernBackdropSceneFromDisplay(display.g),
        KernBackdropSceneFromDisplay(display.b));
}

// Colour of the mist seen along a view direction.
float3 KernBackdropMistColor(float3 dir)
{
    float azimuth = atan2(dir.x, dir.z) * (180.0 / PI);
    float sunAzimuth = atan2(_BackdropSunDisc.x, _BackdropSunDisc.z) * (180.0 / PI);
    float away = (azimuth - sunAzimuth) / BackdropMistSunSpreadDegrees;
    return lerp(BackdropMistColor, BackdropMistSunColor, exp(-away * away));
}

// Painted sky in display-linear light for a view direction. `sunDisc` is the share of the
// HDR sun disc to add on top; below the horizon the sample clamps to the glow of the picture.
float3 KernBackdropSky(float3 dir, out float sunDisc)
{
    float azimuth = atan2(dir.x, dir.z) * (180.0 / PI);
    float elevation = asin(clamp(dir.y, -1.0, 1.0)) * (180.0 / PI);
    float2 skyUv = float2(azimuth / BackdropSkySpanDegrees + 0.5, elevation / BackdropSkyTopDegrees);
    sunDisc = step(_BackdropSunDisc.w, dot(dir, _BackdropSunDisc.xyz));
    float3 sky = SAMPLE_TEXTURE2D(_BackdropSky, sampler_BackdropSky, saturate(skyUv)).rgb;
    float towardsMist = exp(-max(elevation, 0.0) / BackdropHorizonFadeDegrees);
    return lerp(sky, KernBackdropMistColor(dir), towardsMist);
}

// Share of a fragment's light that the ground mist replaces, with the colour of that mist.
// The mist is integrated along the view ray: a ray that grazes the ground crosses far more
// of it than one that climbs to the crown of a spire. A surface with a haze range of its
// own (`hazeRange`, in cells behind the cut) stands in clear air over the first rows behind
// the cut and loses itself in the haze up to that range; the thin haze of the wasteland
// joins in with it. Without a range, the thin haze lies over the surface from the cut on.
float KernBackdropMist(float3 positionWS, out float3 mistColor, float hazeRange)
{
    float3 ray = positionWS - _WorldSpaceCameraPos;
    float3 dir = ray * rcp(max(length(ray), 1e-4));
    mistColor = KernBackdropMistColor(dir);

    float start = saturate(
        (BackdropMistStart - (_WorldSpaceCameraPos.z - _BackdropGround.z)) / max(ray.z, 1e-4));
    float entryHeight = max(_WorldSpaceCameraPos.y + ray.y * start - _BackdropGround.y, 0.0);
    float exitHeight = max(positionWS.y - _BackdropGround.y, 0.0);
    float run = (1.0 - start) * length(ray);
    float slope = (exitHeight - entryHeight) / BackdropMistHeight;
    float column = abs(slope) > 1e-3
        ? (exp(-entryHeight / BackdropMistHeight) - exp(-exitHeight / BackdropMistHeight)) / slope
        : exp(-entryHeight / BackdropMistHeight);
    float behind = max(positionWS.z - _BackdropGround.z, 0.0);
    float into = hazeRange > 0.0 ? smoothstep(BackdropSurfaceHazeStart, hazeRange, behind) : 0.0;
    float own = hazeRange > 0.0 ? BackdropSurfaceHazeDepth * into : 0.0;
    float thinned = hazeRange > 0.0 ? into : 1.0;
    float opticalDepth = BackdropMistDensity * run * column
        + BackdropThinHazeDensity * length(ray) * thinned + own;
    return 1.0 - exp(-opticalDepth);
}

// Display-linear light of a surface of the backdrop under the fixed light rig of the scene:
// a warm key, the olive sky, a little bounce off the ground, `fill` — the light a material
// brings of its own — and the mist in front, over `hazeRange` cells behind the cut.
// `floorLight` is the least light from the side of the viewer that reaches the surface
// whatever way it faces.
float3 KernBackdropLight(
    float3 albedo, float3 normalWS, float3 positionWS, float3 fill, float hazeRange, float3 floorLight)
{
    float3 key = float3(1.0, 0.84, 0.35)
        * saturate(dot(normalWS, _BackdropKeyLight.xyz)) * _BackdropKeyLight.w;
    float3 skyLight = float3(0.24, 0.245, 0.09) * (0.52 + 0.48 * saturate(normalWS.y));
    float3 bounce = float3(0.11, 0.09, 0.05) * saturate(-normalWS.y);
    float3 mistColor = 0.0;
    float mist = KernBackdropMist(positionWS, mistColor, hazeRange);
    return lerp(albedo * (max(key + fill, floorLight) + skyLight + bounce), mistColor, mist);
}

float3 KernBackdropLight(float3 albedo, float3 normalWS, float3 positionWS, float3 fill, float hazeRange)
{
    return KernBackdropLight(albedo, normalWS, positionWS, fill, hazeRange, 0.0);
}

// The same for a surface that brings no light of its own and keeps the haze from the cut on.
float3 KernBackdropLight(float3 albedo, float3 normalWS, float3 positionWS)
{
    return KernBackdropLight(albedo, normalWS, positionWS, 0.0, 0.0);
}

// The broken edge lies in shadow, as the foot of the heaps does in the reference. A block
// keeps this share of its light at the surface line; the shadow lifts over this many cells
// above the line, and below it a block loses this share more with every cell it hangs.
static const float BackdropEdgeShadow = 0.68;
static const float BackdropEdgeShadowReach = 4.5;
static const float BackdropEdgeDusk = 0.07;

// Share of the light that reaches a block of the ruins `above` the surface line.
float KernBackdropEdgeLight(float above)
{
    return lerp(
        BackdropEdgeShadow * (1.0 - BackdropEdgeDusk * max(-above, 0.0)),
        1.0,
        smoothstep(0.0, BackdropEdgeShadowReach, above));
}

#endif
