#ifndef KERN_BACKDROP_STONE_INCLUDED
#define KERN_BACKDROP_STONE_INCLUDED

#include "Assets/Shaders/World/Surface/Backdrop/BackdropAtmosphere.hlsl"

// xyz = direction towards the fill of the ruins, w = its strength.
float4 _BackdropFillLight;

// The fill of the ruins: a soft light from above and from the side of the viewer, a little
// to the left. The sun stands behind the ruins and leaves every face the player looks at
// in shade. It comes mostly from above, so the tops of the blocks catch about four times
// as much of it as the fronts: every block reads as lit from above with its front in
// half-shade, like the blocks of the heaps in the reference. Only the blocks take it: the
// spires take a weaker light of their own and the floor keeps to the sun and the sky.
static const float3 BackdropFillColor = float3(1.0, 0.93, 0.72);

// A dark seam of this width in cells runs around every face of a block. Where that is
// thinner than this share of a pixel it holds that pixel instead, and this is the share
// of the light it leaves.
static const float BackdropSeamWidth = 0.035;
static const float BackdropSeamPixels = 1.25;
static const float BackdropSeamShade = 0.45;

// Bevels run this far in from the edges of a face. Along them the normal leans from the
// face towards the edge, at most this far, so an edge catches the fill or loses it: the top
// edge of every face lights up and its foot sinks into shade.
static const float BackdropBevelWidth = 0.14;
static const float BackdropBevelSlope = 1.15;

// The stone of a block is flat, as the blocks of the reference are: a faint mottle runs
// over the face, about one blob to a face, and leaves the tone of the block within these
// bounds. Nothing lies on top of it that could break into sand where the player comes
// close.
static const float BackdropMottleScale = 0.9;
static const float BackdropMottleAmount = 0.12;

// Half the width of the crack that runs through every other block. It thins out on its own
// where it gets finer than a pixel.
static const float BackdropCrackWidth = 0.02;

// The ruins stand in clear air over their first rows and lose themselves in
// the haze of the wasteland from BackdropSurfaceHazeStart cells behind the cut up to this
// many, two short of their last row, so that row after row sinks away from the viewer
// instead of lying in one flat wall.
static const float BackdropRuinsHazeRange = 30.0;

float3 KernBackdropFill(float3 normalWS)
{
    return BackdropFillColor * saturate(dot(normalWS, _BackdropFillLight.xyz)) * _BackdropFillLight.w;
}

// A weak light from above, from the side of the viewer and a little to the left for the
// spires. Their flutes turn every way, so it lifts the ones that face it and leaves the
// others to the sky: a pillar shows its facets against the sky instead of lying in one
// flat silhouette.
static const float3 BackdropRockFillDirection = float3(-0.452, 0.553, -0.704);
static const float3 BackdropRockFillColor = float3(0.14, 0.135, 0.11);

float3 KernBackdropRockFill(float3 normalWS)
{
    return BackdropRockFillColor * saturate(dot(normalWS, BackdropRockFillDirection));
}

// Least light that reaches a face of a block from the side of the viewer, whatever way it
// turns. Under the bright sky no face of the ruins falls to black: the sides a block turns
// away from both the key and the fill, and the foot of its faces, where the bevel leans
// away from the fill, stay dark stone rather than holes, and darker than the fronts. A
// face that turns downwards keeps less of it.
static const float3 BackdropShadeFloor = float3(0.03, 0.028, 0.018);

float3 KernBackdropShadeFloor(float3 normalWS)
{
    return BackdropShadeFloor * (0.3 + 0.7 * saturate(1.0 + normalWS.y));
}

// Texture of the stone of a block: its tone, mottled a little, split by a crack where
// `crack` says so. `offset` picks the stretch of the texture of the stone, so that no two
// blocks repeat it. The crack thins out on its own where it gets finer than a pixel.
float3 KernBackdropStoneTexture(float3 albedo, float2 uv, float2 offset, float crack)
{
    float mottle = KernBackdropNoise(uv * BackdropMottleScale + offset);
    float field = KernBackdropNoise(uv * 0.7 + offset * 1.7 + float2(7.1, 3.3));
    float pixel = fwidth(field);
    float split = (1.0 - smoothstep(BackdropCrackWidth, BackdropCrackWidth + pixel, abs(field - 0.5)))
        * saturate(BackdropCrackWidth / pixel - 0.25);
    return albedo
        * (1.0 + (mottle - 0.5) * 2.0 * BackdropMottleAmount)
        * (1.0 - 0.5 * split * crack);
}

// Normal of a face of a block near its edges: within a bevel of an edge it leans from the
// face towards that edge, most of all at the edge itself. `uv` runs from 0 to 1 over the
// face, its first coordinate along the world and its second one upwards.
float3 KernBackdropBevel(float3 normalWS, float2 uv)
{
    float2 fromCentre = uv - 0.5;
    float2 side = abs(fromCentre);
    float2 outward = fromCentre / max(max(side.x, side.y), 1e-4);
    float bevel = saturate(1.0 - (0.5 - max(side.x, side.y)) / BackdropBevelWidth);
    float3 weight = abs(normalWS);

    // World directions of the two coordinates of the face, whichever way the face leans.
    float3 alongU = normalize(float3(weight.z + weight.y, 0.0, weight.x));
    float3 alongV = normalize(float3(0.0, weight.z + weight.x, weight.y));
    return normalize(normalWS + (alongU * outward.x + alongV * outward.y) * (bevel * BackdropBevelSlope));
}

// Share of the light that stays in the seam around a face. Its inner edge softens over
// one pixel, so the seam neither breaks up nor flickers at any zoom.
float KernBackdropSeam(float2 uv)
{
    float edge = 0.5 - max(abs(uv.x - 0.5), abs(uv.y - 0.5));
    float pixel = fwidth(edge);
    float width = clamp(BackdropSeamPixels * pixel, BackdropSeamWidth, BackdropBevelWidth);
    return 1.0 - BackdropSeamShade * saturate((width - edge) / pixel + 0.5);
}

// Albedo of the face of a block at a point, as a stone of its own: its own stretch of the
// texture of the stone, a crack in every other block and a dark seam around the face.
// `fill` is the light the bevels of the face catch there.
float3 KernBackdropStoneFace(
    float3 albedo, float3 normalWS, float2 faceUv, float2 offset, float crack, out float3 fill)
{
    fill = KernBackdropFill(KernBackdropBevel(normalWS, faceUv));
    return KernBackdropStoneTexture(albedo, faceUv, offset, crack) * KernBackdropSeam(faceUv);
}

#endif
