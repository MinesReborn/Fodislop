Shader "Kern/World Surface"
{
    Properties
    {
        // Runtime construction validates and injects every required property.
        // Neutral ShaderLab values are sentinels, not rendering fallbacks.
        [MainTexture] _BaseMap ("Surface Texture", 2D) = "black" {}
        [HDR] _GlowColor ("Glow Color", Color) = (0,0,0,0)
        _GlowStrength ("Glow Strength", Range(0, 8)) = 0
        _Occupancy ("Physical Occupancy", Range(0, 1)) = 0
        _BaseMapTileCount ("Surface Sheet Tile Count", Vector) = (0,0,0,0)
        _WorldSize ("World Size", Vector) = (0,0,0,0)
        _SurfaceProjection ("Surface Projection", Vector) = (0,0,0,0)
        _SkyColor ("Sky Color", Color) = (0,0,0,0)
        _BackdropMap ("Backdrop Target", 2D) = "black" {}
    }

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

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex VisibleVert
            #pragma fragment VisibleFrag
            #pragma multi_compile_local_fragment _ KERN_SURFACE_REDROCK KERN_SURFACE_TRANSIT KERN_SURFACE_PERSPECTIVE KERN_SURFACE_HORIZON

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Shaders/World/Surface/Geometry/WorldSurfaceCommon.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                float4 customData : TEXCOORD1;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 uv2 : TEXCOORD1;
                float2 worldPosition : TEXCOORD2;
                float glowMask : TEXCOORD3;
            };

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BackdropMap);
            SAMPLER(sampler_BackdropMap);
            #include "Assets/Shaders/World/Lighting/Sampling/WorldLightSampling.hlsl"

            float _WorldGlowScale;

            CBUFFER_START(UnityPerMaterial)
                float4 _GlowColor;
                float _GlowStrength;
                float _Occupancy;
                float4 _BaseMapTileCount;
                float4 _BaseMap_TexelSize;
                float4 _WorldSize;
                float4 _SurfaceProjection;
                float4 _SkyColor;
            CBUFFER_END

            // Порог поля поверхности одинаков для всех материалов, поэтому это
            // глобальная юниформа: код кладёт её Shader.SetGlobalFloat.
            float _SurfaceFieldThreshold;

            Varyings VisibleVert(Attributes input)
            {
                Varyings output;
                float3 worldPosition = KernWorldGridVertex(TransformObjectToWorld(input.positionOS.xyz));
                output.positionCS = KernWorldGridClipPosition(worldPosition);
                output.uv = input.uv;
                output.uv2 = input.customData.xy;
                output.worldPosition = worldPosition.xy;
                output.glowMask = saturate(input.customData.x);
                return output;
            }

            // Colour target of the 3D backdrop, rendered for exactly this view: scene-linear
            // HDR light with coverage in alpha, so the 2D world shows through below the cut.
            half4 RenderHorizon(float2 uv)
            {
                return SAMPLE_TEXTURE2D(_BackdropMap, sampler_BackdropMap, uv);
            }

            half4 VisibleFrag(Varyings input) : SV_Target
            {
#if defined(KERN_SURFACE_HORIZON)
                return RenderHorizon(input.uv);
#elif defined(KERN_SURFACE_REDROCK)
                float2 baseMapUV = KernResolveSurfaceUv(
                    input.uv,
                    input.worldPosition,
                    _BaseMapTileCount.xy,
                    _WorldSize.y);
                half4 surface = SAMPLE_TEXTURE2D_LOD(
                    _BaseMap,
                    sampler_BaseMap,
                    baseMapUV,
                    0);
                if (_WorldLightDebugView != 0)
                {
                    return half4(SampleWorldLightColorUnclamped(input.worldPosition).rgb, surface.a);
                }

                float3 glow = surface.rgb * _GlowColor.rgb *
                    _GlowStrength * input.glowMask * _WorldGlowScale;
                float3 worldLight = SampleWorldLightColorUnclamped(input.worldPosition).rgb;
                float3 litSurface = surface.rgb * worldLight;
                return half4(litSurface + glow, surface.a);
#else
                // Transit and perspective bands feed the lighting fields only: the
                // visible surface above the world is the horizon backdrop.
                clip(-1.0);
                return 0;
#endif
            }
            ENDHLSL
        }

        Pass
        {
            Name "LightingMaterialField"
            Tags { "LightMode" = "KernLightingMaterialField" }

            Blend One One
            BlendOp Max
            ZWrite Off
            ZTest Always
            Cull Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex LightingFieldVert
            #pragma fragment LightingFieldFrag
            #pragma multi_compile_local_fragment _ KERN_SURFACE_REDROCK KERN_SURFACE_TRANSIT KERN_SURFACE_PERSPECTIVE KERN_SURFACE_HORIZON

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Shaders/World/Lighting/Fields/LightingFieldRaster.hlsl"
            #include "Assets/Shaders/World/Surface/Geometry/WorldSurfaceCommon.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                float4 lightingData : TEXCOORD1;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float glowMask : TEXCOORD1;
                float2 worldPosition : TEXCOORD2;
            };

            struct LightingFieldOutput
            {
                half4 material : SV_Target0;
                half4 glow : SV_Target1;
            };

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            // sampler_LinearRepeat is owned by URP Core/GlobalSamplers.

            CBUFFER_START(UnityPerMaterial)
                float4 _GlowColor;
                float _GlowStrength;
                float _Occupancy;
                float4 _BaseMapTileCount;
                float4 _BaseMap_TexelSize;
                float4 _WorldSize;
                float4 _SurfaceProjection;
                float4 _SkyColor;
            CBUFFER_END

            float _SurfaceFieldThreshold;

            Varyings LightingFieldVert(Attributes input)
            {
                Varyings output;
                output.positionCS = KernLightingFieldClipPositionWorld(TransformObjectToWorld(input.positionOS.xyz));
                output.uv = input.uv;
                output.glowMask = saturate(input.lightingData.x);
                output.worldPosition = TransformObjectToWorld(input.positionOS.xyz).xy;
                return output;
            }

            LightingFieldOutput LightingFieldFrag(Varyings input)
            {
#if !defined(KERN_SURFACE_REDROCK) && !defined(KERN_SURFACE_TRANSIT) && !defined(KERN_SURFACE_PERSPECTIVE)
                clip(-1.0);
#endif
                float2 baseMapUV = KernResolveSurfaceUv(
                    input.uv,
                    input.worldPosition,
                    _BaseMapTileCount.xy,
                    _WorldSize.y);
                half4 surface = SAMPLE_TEXTURE2D_LOD(
                    _BaseMap,
                    sampler_BaseMap,
                    baseMapUV,
                    0);
                float coverage = step(_SurfaceFieldThreshold, surface.a);
                float occupancy = coverage * surface.a * _Occupancy;
                float glowStrength = coverage * surface.a *
                    _GlowStrength * input.glowMask;

                LightingFieldOutput output;
                half3 color = surface.rgb;
#if defined(KERN_SURFACE_TRANSIT) || defined(KERN_SURFACE_PERSPECTIVE)
                float2 colorUv = KernSurfaceColorRasterUv(input.worldPosition, _WorldSize.y, _BaseMap_TexelSize.zw);
                color = SAMPLE_TEXTURE2D_LOD(_BaseMap, sampler_LinearRepeat, colorUv, 0).rgb;
#endif
                output.material = half4(color * coverage, occupancy);
                output.glow = half4(
                    surface.rgb * _GlowColor.rgb * glowStrength,
                    glowStrength);
                return output;
            }
            ENDHLSL
        }

        Pass
        {
            Name "LightingAmbientOcclusionField"
            Tags { "LightMode" = "KernLightingAmbientOcclusionField" }

            Blend One One
            BlendOp Max
            ColorMask R
            ZWrite Off
            ZTest Always
            Cull Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex LightingAmbientOcclusionVert
            #pragma fragment LightingAmbientOcclusionFrag
            #pragma multi_compile_local_fragment _ KERN_SURFACE_REDROCK KERN_SURFACE_TRANSIT KERN_SURFACE_PERSPECTIVE KERN_SURFACE_HORIZON

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Shaders/World/Lighting/Fields/LightingFieldRaster.hlsl"
            #include "Assets/Shaders/World/Surface/Geometry/WorldSurfaceCommon.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 worldPosition : TEXCOORD1;
            };

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            // sampler_LinearRepeat is owned by URP Core/GlobalSamplers.

            CBUFFER_START(UnityPerMaterial)
                float4 _GlowColor;
                float _GlowStrength;
                float _Occupancy;
                float4 _BaseMapTileCount;
                float4 _BaseMap_TexelSize;
                float4 _WorldSize;
                float4 _SurfaceProjection;
                float4 _SkyColor;
            CBUFFER_END

            float _SurfaceFieldThreshold;

            Varyings LightingAmbientOcclusionVert(Attributes input)
            {
                Varyings output;
                output.positionCS = KernLightingFieldClipPositionWorld(TransformObjectToWorld(input.positionOS.xyz));
                output.uv = input.uv;
                output.worldPosition = TransformObjectToWorld(input.positionOS.xyz).xy;
                return output;
            }

            half4 LightingAmbientOcclusionFrag(Varyings input) : SV_Target
            {
#if !defined(KERN_SURFACE_REDROCK) && !defined(KERN_SURFACE_TRANSIT) && !defined(KERN_SURFACE_PERSPECTIVE)
                clip(-1.0);
#endif
                float2 baseMapUV = KernResolveSurfaceUv(
                    input.uv,
                    input.worldPosition,
                    _BaseMapTileCount.xy,
                    _WorldSize.y);
                half alpha = SAMPLE_TEXTURE2D_LOD(
                    _BaseMap,
                    sampler_BaseMap,
                    baseMapUV,
                    0).a;
                half occupancy = step(_SurfaceFieldThreshold, alpha) * alpha * _Occupancy;
                return half4(occupancy, 0.0, 0.0, 0.0);
            }
            ENDHLSL
        }
    }
}
