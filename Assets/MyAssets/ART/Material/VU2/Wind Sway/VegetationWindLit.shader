// Lit vegetation with vertex wind, for meshes that were on URP/Lit and need to
// keep reacting to the directional light. Tree_floor2 (the grass clump atlas) is
// the case this was written for.
//
// This is not a full URP/Lit replica. It reproduces what those materials actually
// had switched on: Lambert diffuse from the main light plus SH ambient, and that
// is all. Their Smoothness was 0 and Receive Shadows was off, so specular, the
// reflection probe lookup and shadow sampling contributed nothing worth the cost
// on the Quest GPU. Use SIMPLE/Vegetation Wind Unlit for meshes that were on
// URP/Unlit instead.
Shader "SIMPLE/Vegetation Wind Lit"
{
    Properties
    {
        [MainTexture] _BaseMap("Base Map", 2D) = "white" {}
        [MainColor] _BaseColor("Base Color", Color) = (1, 1, 1, 1)

        [Toggle(_ALPHATEST_ON)] _AlphaClip("Alpha Clip", Float) = 1
        _Cutoff("Alpha Cutoff", Range(0, 1)) = 0.5
        [Toggle] _AlphaToMask("Alpha To Coverage", Float) = 1
        [Enum(UnityEngine.Rendering.CullMode)] _Cull("Cull", Float) = 0

        [Header(Lighting)]
        [Space]
        _WrapDiffuse("Wrap Diffuse", Range(0, 1)) = 0.5

        [Header(Wind)]
        [Space]
        _WindStrength("Strength (metres of tip travel)", Range(0, 1)) = 0.06
        _WindStiffnessHeight("Stiffness Height (metres)", Range(0.01, 10)) = 1
        _WindFlutter("Leaf Flutter", Range(0, 1)) = 0.15

        [Header(Used only when no GlobalWind drives the scene)]
        [Space]
        _WindDirection("Direction (XZ)", Vector) = (1, 0, 0.35, 0)
        _WindSpeed("Speed", Range(0, 10)) = 1.1
        _WindGustSpeed("Gust Speed", Range(0, 5)) = 0.27
        _WindGustAmount("Gust Amount", Range(0, 2)) = 0.6
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "TransparentCutout"
            "Queue" = "AlphaTest"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "VegetationWind.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half _AlphaClip;
            half _Cutoff;
            half _AlphaToMask;
            half _Cull;
            half _WrapDiffuse;
            half _WindStrength;
            half _WindStiffnessHeight;
            half _WindFlutter;
            float4 _WindDirection;
            half _WindSpeed;
            half _WindGustSpeed;
            half _WindGustAmount;
        CBUFFER_END

        // Object space in, wind bent world space out. Shared by every pass so the
        // shadow and depth passes can never drift away from the lit one.
        float3 WindedPositionWS(float3 positionOS)
        {
            float3 positionWS = TransformObjectToWorld(positionOS);

            float3 direction;
            float speed, gustSpeed, gustAmount, master;

            if (VegetationWindHasGlobals())
            {
                direction = _GlobalWindDirection.xyz;
                speed = _GlobalWindParams.x;
                gustSpeed = _GlobalWindParams.y;
                gustAmount = _GlobalWindParams.z;
                master = _GlobalWindParams.w;
            }
            else
            {
                float3 flat = float3(_WindDirection.x, 0.0, _WindDirection.z);
                float len = length(flat);
                direction = len > 1e-5 ? flat / len : float3(1.0, 0.0, 0.0);
                speed = _WindSpeed;
                gustSpeed = _WindGustSpeed;
                gustAmount = _WindGustAmount;
                master = 1.0;
            }

            return positionWS + VegetationWindOffset(positionWS, direction, speed,
                                                     gustSpeed, gustAmount, master,
                                                     _WindStrength, _WindStiffnessHeight,
                                                     _WindFlutter);
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            Cull [_Cull]
            ZWrite On
            AlphaToMask [_AlphaToMask]

            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #pragma target 3.0

            #pragma shader_feature_local_fragment _ALPHATEST_ON
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma multi_compile _ LIGHTMAP_ON
            #pragma multi_compile _ DIRLIGHTMAP_COMBINED

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                float2 lightmapUV : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                float fogCoord : TEXCOORD2;
                // Declares lightmapUV when LIGHTMAP_ON is set and vertexSH when it is
                // not, so only one of the two ever exists. The semicolon belongs here:
                // the macro expands to a bare member with no terminator of its own.
                DECLARE_LIGHTMAP_OR_SH(lightmapUV, vertexSH, 3);
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vertex(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float3 positionWS = WindedPositionWS(input.positionOS.xyz);
                half3 normalWS = TransformObjectToWorldNormal(input.normalOS);

                output.positionCS = TransformWorldToHClip(positionWS);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.normalWS = normalWS;
                output.fogCoord = ComputeFogFactor(output.positionCS.z);

                OUTPUT_LIGHTMAP_UV(input.lightmapUV, unity_LightmapST, output.lightmapUV);
                OUTPUT_SH(normalWS, output.vertexSH);
                return output;
            }

            half4 Fragment(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                half4 color = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv) * _BaseColor;

                #ifdef _ALPHATEST_ON
                    clip(color.a - _Cutoff);
                #endif

                half3 normalWS = normalize(input.normalWS);

                // No shadow coord is fetched on purpose. Every material this shader
                // replaces had Receive Shadows off, and URP-Performant only reaches
                // two metres of shadow distance anyway.
                Light mainLight = GetMainLight();

                // Wrapped diffuse. A grass or leaf card seen from behind has a normal
                // pointing away from the light, and plain Lambert would render it
                // black. Wrapping bends the terminator round so both sides stay lit,
                // which is also roughly how light behaves through a thin leaf.
                half ndotl = dot(normalWS, mainLight.direction);
                half diffuse = saturate((ndotl + _WrapDiffuse) / (1.0h + _WrapDiffuse));

                half3 ambient = SAMPLE_GI(input.lightmapUV, input.vertexSH, normalWS);
                color.rgb *= ambient + mainLight.color * diffuse;

                color.rgb = MixFog(color.rgb, input.fogCoord);
                return color;
            }
            ENDHLSL
        }

        // Kept so the material still behaves if a renderer turns Cast Shadows on.
        // The grass prefabs have it off, so this pass costs nothing today.
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex ShadowVertex
            #pragma fragment ShadowFragment
            #pragma target 3.0

            #pragma shader_feature_local_fragment _ALPHATEST_ON
            #pragma multi_compile_instancing

            // Shadows.hlsl calls LerpWhiteTo but does not include the header that
            // declares it. URP's own shaders pull it in sideways through their
            // *Input.hlsl; this shader declares its own properties instead, so it
            // has to ask for it directly or this pass fails to compile.
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/CommonMaterial.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            float3 _LightDirection;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings ShadowVertex(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float3 positionWS = WindedPositionWS(input.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);

                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, _LightDirection));
                #if UNITY_REVERSED_Z
                    positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #endif

                output.positionCS = positionCS;
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                return output;
            }

            half4 ShadowFragment(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                #ifdef _ALPHATEST_ON
                    half alpha = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a * _BaseColor.a;
                    clip(alpha - _Cutoff);
                #endif
                return 0;
            }
            ENDHLSL
        }

        // URP-Performant has Depth Texture off, so this pass is only reached if a
        // renderer feature asks for depth. It replicates the same bend so the depth
        // never disagrees with what was drawn.
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask 0
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex DepthVertex
            #pragma fragment DepthFragment
            #pragma target 3.0

            #pragma shader_feature_local_fragment _ALPHATEST_ON
            #pragma multi_compile_instancing

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings DepthVertex(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                output.positionCS = TransformWorldToHClip(WindedPositionWS(input.positionOS.xyz));
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                return output;
            }

            half4 DepthFragment(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                #ifdef _ALPHATEST_ON
                    half alpha = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a * _BaseColor.a;
                    clip(alpha - _Cutoff);
                #endif
                return 0;
            }
            ENDHLSL
        }
    }

    FallBack "Universal Render Pipeline/Lit"

    // Same inspector as the unlit variant. It draws whatever of its known
    // properties the shader happens to declare, so _WrapDiffuse appears here and
    // not on the unlit one.
    CustomEditor "VegetationWindShaderGUI"
}
