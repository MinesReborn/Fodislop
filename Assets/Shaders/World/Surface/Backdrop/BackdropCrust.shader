// The cut face of the ground under the ruins of the backdrop. It hangs below the surface
// line behind the foundation blocks, ends a little under them at a depth of its own in every
// column and casts a fading shadow on the 2D world below, so the 3D wasteland passes into
// the 2D world instead of ending on a line.
Shader "Kern/Backdrop Crust"
{
    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
        }

        Pass
        {
            Name "Universal2D"
            Tags { "LightMode" = "Universal2D" }

            Cull Back
            ZWrite Off
            ZTest LEqual

            // The target holds straight colour with coverage in alpha. The crust is the
            // nearest thing to the eye below the surface line: it replaces whatever lies
            // behind it, and the horizon quad blends the 2D world through its coverage.
            Blend One Zero

            HLSLPROGRAM
            #pragma vertex BackdropCrustVert
            #pragma fragment BackdropCrustFrag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Shaders/World/Surface/Backdrop/BackdropStone.hlsl"

            // Share of the 2D world the crust covers right under the foundation blocks.
            static const float BackdropCrustCover = 0.96;
            // The ground lies in the shadow of the overhang, darker than the foundation
            // blocks in front of it: this is the share of the light that a free front face
            // of the ruins catches.
            static const float BackdropCrustShade = 0.22;
            // The face of the crust ends this far under the foundation blocks of its column,
            // each column at a depth of its own within this many cells.
            static const float BackdropCrustFoot = 0.35;
            static const float BackdropCrustTeeth = 1.1;
            // Under its foot the overhang throws a shadow on the 2D world: this strong where
            // the face ends, thinning out over this many cells, so the ground of the world
            // sinks into dusk towards the heaps as it does in the reference.
            static const float BackdropCrustShadow = 0.55;
            static const float BackdropCrustReach = 3.5;
            // Soil settles in layers: broad along the world, about a cell tall.
            static const float2 BackdropCrustLayerScale = float2(0.0008, 0.0156);

            struct Attributes
            {
                float4 positionOS : POSITION;
                float4 tint : COLOR;
                float2 data : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float4 tint : COLOR;
                float hang : TEXCOORD1;
            };

            Varyings BackdropCrustVert(Attributes input)
            {
                Varyings output;
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionWS = positionWS;
                output.tint = input.tint;
                output.hang = input.data.y;
                output.positionCS = TransformWorldToHClip(positionWS);
                return output;
            }

            half4 BackdropCrustFrag(Varyings input) : SV_Target
            {
                float3 positionWS = input.positionWS;
                float3 facing = float3(0.0, 0.0, -1.0);
                float depth = _BackdropGround.y - positionWS.y;

                // The stone of the ruins, packed: its grit and cracks run on from cell to
                // cell and the soil settles in layers.
                float layers = KernBackdropNoise(
                    float2(positionWS.x, depth) * BackdropCrustLayerScale);
                float3 albedo = KernBackdropStoneTexture(
                    input.tint.rgb, float2(positionWS.x, depth), 0.0, 1.0)
                    * (0.82 + 0.36 * layers);

                // The cells of the ruins carry on under the surface line and dissolve.
                float buried = 1.0 - smoothstep(1.0, 4.0, depth);
                albedo *= lerp(1.0, 0.55 + 0.90 * KernBackdropCellHash(floor(positionWS.xy)), buried);

                float3 display = KernBackdropLight(albedo, facing, positionWS, 0.0, BackdropRuinsHazeRange)
                    * BackdropCrustShade;

                // The face of the crust ends at its foot. Below it the 2D world lies in the
                // shadow of the overhang, as darkened ground and not as a tint of its own.
                // The foot is drawn from a row of the lattice apart from the cells that
                // dissolve, so the two do not follow each other.
                float tooth = KernBackdropCellHash(float2(floor(positionWS.x), 7.0));
                float foot = input.hang + BackdropCrustFoot + (tooth - 0.5) * BackdropCrustTeeth;
                float face = 1.0 - smoothstep(foot - 0.25, foot + 0.25, depth);
                float cast = 1.0 - smoothstep(foot - 0.5, foot + BackdropCrustReach, depth);
                float cover = max(face * BackdropCrustCover, cast * BackdropCrustShadow);
                return half4(KernBackdropSceneFromDisplay(display * face), cover);
            }
            ENDHLSL
        }
    }
}
