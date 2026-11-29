Shader "Kern/Backdrop Sky"
{
    SubShader
    {
        Tags
        {
            "RenderType" = "Background"
            "Queue" = "Background"
            "RenderPipeline" = "UniversalPipeline"
        }

        Pass
        {
            Name "Universal2D"
            Tags { "LightMode" = "Universal2D" }

            Cull Off
            ZWrite Off
            ZTest Always

            HLSLPROGRAM
            #pragma vertex BackdropSkyVert
            #pragma fragment BackdropSkyFrag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Shaders/World/Surface/Backdrop/BackdropAtmosphere.hlsl"

            // The cut lies this far behind the front faces of the nearest block row: a ray
            // that comes down to the ground before it gets there meets the 2D world.
            static const float BackdropCutSlack = 0.5;

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
            };

            Varyings BackdropSkyVert(Attributes input)
            {
                Varyings output;
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionWS = positionWS;
                output.positionCS = TransformWorldToHClip(positionWS);
                return output;
            }

            half4 BackdropSkyFrag(Varyings input) : SV_Target
            {
                float3 eye = _WorldSpaceCameraPos;
                float3 dir = normalize(input.positionWS - eye);

                // A ray that crosses the cut below the surface line looks into the 2D world:
                // the sky leaves that pixel transparent. The test follows the line and not
                // the horizon: for an eye deep below the ground the line lies far above the
                // horizon, and between the two a strip of sky showed through the rock.
                if (KernBackdropPassesUnderTheSurface(eye, dir, BackdropCutSlack))
                {
                    discard;
                }

                float sunDisc;
                float3 display = KernBackdropSky(dir, sunDisc);
                return half4(
                    KernBackdropSceneFromDisplay(display) + BackdropSunSceneColor * sunDisc,
                    1.0);
            }
            ENDHLSL
        }
    }
}
