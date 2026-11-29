Shader "Kern/Backdrop Surface"
{
    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "Queue" = "Geometry"
            "RenderPipeline" = "UniversalPipeline"
        }

        Pass
        {
            Name "Universal2D"
            Tags { "LightMode" = "Universal2D" }

            Cull Back
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex BackdropSurfaceVert
            #pragma fragment BackdropSurfaceFrag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Shaders/World/Surface/Backdrop/BackdropStone.hlsl"

            // data.x is the material: 0 stone block, 1 pale block, 2 lamp, 3 rock, 4 ground.
            // faceUv runs from 0 to 1 over the face of a block, block is the stretch of the
            // texture of the stone that the block shows and whether a crack runs through it.
            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 tint : COLOR;
                float2 data : TEXCOORD0;
                float2 faceUv : TEXCOORD1;
                float3 block : TEXCOORD2;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float4 tint : COLOR;
                float2 data : TEXCOORD2;
                float2 faceUv : TEXCOORD3;
                float3 block : TEXCOORD4;
            };

            Varyings BackdropSurfaceVert(Attributes input)
            {
                Varyings output;
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionWS = positionWS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS, false);
                output.tint = input.tint;
                output.data = input.data;
                output.faceUv = input.faceUv;
                output.block = input.block;
                output.positionCS = TransformWorldToHClip(positionWS);
                return output;
            }

            half4 BackdropSurfaceFrag(Varyings input) : SV_Target
            {
                // Only the broken edge itself answers a ray that passes the cut below the
                // surface line. From an eye underground such a ray runs on under the heaps
                // and the distant spires, and their undersides showed through the rock of the
                // 2D world as a strip of the wasteland hanging in mid-air.
                float3 eye = _WorldSpaceCameraPos;
                if (input.positionWS.z - _BackdropGround.z > BackdropEdgeDepth
                    && KernBackdropPassesUnderTheSurface(eye, input.positionWS - eye, 0.0))
                {
                    discard;
                }

                float3 normalWS = normalize(input.normalWS);
                float seed = input.data.y;
                float material = input.data.x;
                float3 albedo = input.tint.rgb;
                float3 emission = 0.0;
                float keyResponse = 1.0;
                float3 fill = 0.0;

                if (material < 1.5)
                {
                    albedo = KernBackdropStoneFace(
                        albedo, normalWS, input.faceUv, input.block.xy, input.block.z, fill);
                }
                else if (material < 2.5)
                {
                    albedo = 0.0;
                    emission = float3(3.5, 1.4, 0.28);
                    keyResponse = 0.0;
                }
                else if (material < 3.5)
                {
                    float breaks = KernBackdropFbm(KernBackdropDetailUv(input.positionWS, normalWS, 0.09, seed));
                    albedo *= 0.72 + 0.56 * breaks;
                    fill = KernBackdropRockFill(normalWS);
                }
                else
                {
                    float2 groundUv = input.positionWS.xz;
                    float wash = KernBackdropFbm(groundUv * 0.0035);
                    float grit = KernBackdropNoise(groundUv * 0.035);
                    // The wasteland is dark at the cut, where the 2D world takes over, and
                    // brightens into the misty distance.
                    float distance = smoothstep(0.0, 24.0, input.positionWS.z - _BackdropGround.z);
                    albedo *= (0.55 + 0.90 * wash) * (0.85 + 0.30 * grit) * lerp(0.3, 1.0, distance);
                }

                // The ruins lose themselves in the haze; the floor and the spires keep theirs.
                bool block = material < 1.5;
                float3 display = KernBackdropLight(
                    albedo * input.tint.a * keyResponse, normalWS, input.positionWS,
                    fill, block ? BackdropRuinsHazeRange : 0.0,
                    block ? KernBackdropShadeFloor(normalWS) : 0.0);

                // The heaps darken over their last cells above the surface line and the
                // foundation blocks that hang below it sink into dusk cell by cell, so the
                // wasteland sits on the 2D world instead of lying on it.
                if (block)
                {
                    display *= KernBackdropEdgeLight(input.positionWS.y - _BackdropGround.y);
                }

                return half4(KernBackdropSceneFromDisplay(display) + emission, 1.0);
            }
            ENDHLSL
        }
    }
}
