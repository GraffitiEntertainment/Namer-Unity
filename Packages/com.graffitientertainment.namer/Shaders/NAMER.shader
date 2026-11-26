Shader "GraffitiEntertainment.Namer/NAMER"
{
    Properties
    {
        // Tiling/offset comes from _BaseResidualMap's ST (all passes transform UVs
        // with it); _SurfaceMap is sampled with the same UVs and shows no ST UI.
        [NoScaleOffset] [MainTexture] _SurfaceMap("Surface (Packed)", 2D) = "white" {}
        [NoScaleOffset] _BaseResidualMap("Base/Residual", 2D) = "white" {}
        // D-06 optional roughness-offset input: additive to decoded roughness, neutral when
        // unset. The "black" {} default samples .r == 0, so an unbound slot decodes
        // byte-identically (a "white" {} default would sample .r == 1 and saturate every
        // unset material's roughness to 1.0 — non-neutral). Artist-assigned post-generation.
        [NoScaleOffset] _RoughnessOffsetMap("Roughness Offset", 2D) = "black" {}

        [MainColor] _BaseColor("Color", Color) = (1,1,1,1)
        [HDR] _EmissionColor("Emission", Color) = (0,0,0)
        _OcclusionStrength("Occlusion Strength", Range(0.0, 1.0)) = 1.0

        // Pack-time AO un-multiply strength persisted by the processor
        // (ao-unmultiply-roundtrip, contract C): the decode re-multiplies the GATED
        // occlusion into the albedo by exactly this strength, inverting
        // NAMERPack.compute's pack-time divide under any lighting. Default 0.0 — the
        // neutral of lerp(1, ao, s) — keeps legacy materials (generated before the
        // value was persisted) decoding byte-identically to the pre-fix shader.
        _AoUnmultiplyStrength("AO Un-multiply Strength", Range(0.0, 1.0)) = 0.0

        // Decode-time roughness bias: a scalar offset added to the decoded roughness
        // when the packed surface is sampled — positive = rougher = less specular,
        // negative = smoother = sharper specular. Default 0 keeps legacy materials
        // byte-identical, and the packed surface texture is never modified (the bias
        // is decode-time only). Written live by the processor window and persisted
        // onto the generated material by the asset generator.
        _RoughnessBias("Roughness Bias", Range(-0.5, 0.5)) = 0.0

        _Cutoff("Alpha Cutoff", Range(0.0, 1.0)) = 0.5

        // DIP-02 debug dip-switch gates (hidden — written by the processor window via
        // Shader.PropertyToID; the "__"-prefixed display string keeps the default
        // inspector clean). All neutral-default (1.0) so an untouched material decodes
        // byte-identically to today; _DbgRoughnessNeutral is the mid-roughness value
        // used when the roughness input is gated off.
        [HideInInspector] _DbgEnableResidual("__dbgEnableResidual", Float) = 1.0
        [HideInInspector] _DbgEnableRoughness("__dbgEnableRoughness", Float) = 1.0
        [HideInInspector] _DbgEnableAO("__dbgEnableAO", Float) = 1.0
        [HideInInspector] _DbgEnableMetallic("__dbgEnableMetallic", Float) = 1.0
        [HideInInspector] _DbgEnableEmissive("__dbgEnableEmissive", Float) = 1.0
        [HideInInspector] _DbgEnableVertexColor("__dbgEnableVertexColor", Float) = 1.0
        [HideInInspector] _DbgEnableNormal("__dbgEnableNormal", Float) = 1.0
        [HideInInspector] _DbgRoughnessNeutral("__dbgRoughnessNeutral", Float) = 0.5

        // 05.1 D-04 in-shader post-preview uniforms (hidden — written by the
        // processor window via Shader.PropertyToID as ONE full table when the
        // After View lens reads "Stylized + Post"). _PostEnable defaults to 0 —
        // the identity gate — so shipped runtime materials are byte-identical;
        // the rest default to identity values (LMS (1,1,1), z = 1, s = 1,
        // EV = 0, curve strip gray).
        [HideInInspector] _PostEnable("__postEnable", Float) = 0.0
        [HideInInspector] _PostLmsCoeffs("__postLmsCoeffs", Vector) = (1,1,1,1)
        [HideInInspector] _PostExposureEv("__postExposureEv", Float) = 0.0
        [HideInInspector] _PostContrastZ("__postContrastZ", Float) = 1.0
        [HideInInspector] _PostSaturationS("__postSaturationS", Float) = 1.0
        [HideInInspector] _PostCurveTex("__postCurveTex", 2D) = "gray" {}

        // Keyword-setting toggles: each checkbox writes its float AND sets the
        // matching shader keyword, so the keyword-gated code paths (AlphaDiscard,
        // emission, transparency) are reachable from the default inspector
        // without a ShaderGUI. The Transparent Surface toggle drives _Surface
        // (read by OutputAlpha via IsSurfaceTypeTransparent) and the keyword.
        [Toggle(_ALPHATEST_ON)] _ALPHATEST_ON("Alpha Clipping", Float) = 0.0
        [Toggle(_EMISSION)] _EMISSION("Emission", Float) = 0.0
        [Toggle(_SURFACE_TYPE_TRANSPARENT)] _Surface("Transparent Surface", Float) = 0.0

        // Blending state, property-driven like URP Lit (Blend[_SrcBlend][_DstBlend]).
        // Defaults render opaque (One/Zero, ZWrite On). For a transparent material
        // enable Transparent Surface above, then set Src Blend = SrcAlpha,
        // Dst Blend = OneMinusSrcAlpha and ZWrite = Off.
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend("Src Blend", Float) = 1.0
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend("Dst Blend", Float) = 0.0
        [HideInInspector] _SrcBlendAlpha("__srcA", Float) = 1.0
        [HideInInspector] _DstBlendAlpha("__dstA", Float) = 0.0
        [Enum(Off,0,On,1)] _ZWrite("ZWrite", Float) = 1.0
        [HideInInspector] _Cull("__cull", Float) = 2.0
        [HideInInspector] _AlphaToMask("__alphaToMask", Float) = 0.0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
            "UniversalMaterialType" = "Lit"
            "IgnoreProjector" = "True"
        }
        LOD 300

        // ------------------------------------------------------------------
        // Forward lit pass — shades all lights in a single pass. GI + emission + fog.
        Pass
        {
            Name "ForwardLit"
            Tags
            {
                "LightMode" = "UniversalForward"
            }

            Blend[_SrcBlend][_DstBlend], [_SrcBlendAlpha][_DstBlendAlpha]
            ZWrite[_ZWrite]
            Cull[_Cull]
            AlphaToMask[_AlphaToMask]

            HLSLPROGRAM
            #pragma target 2.0

            #pragma vertex NamerLitPassVertex
            #pragma fragment NamerLitPassFragment

            // -------------------------------------
            // Material keywords (NAMER-specific; no normal/metallic/occlusion maps)
            #pragma shader_feature_local_fragment _SURFACE_TYPE_TRANSPARENT
            #pragma shader_feature_local_fragment _ALPHATEST_ON
            #pragma shader_feature_local_fragment _ _ALPHAPREMULTIPLY_ON _ALPHAMODULATE_ON
            #pragma shader_feature_local_fragment _EMISSION
            #pragma shader_feature_local_fragment _RECEIVE_SHADOWS_OFF
            #pragma shader_feature_local_fragment _SPECULARHIGHLIGHTS_OFF
            #pragma shader_feature_local_fragment _ENVIRONMENTREFLECTIONS_OFF

            // -------------------------------------
            // Universal Pipeline keywords
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile _ EVALUATE_SH_MIXED EVALUATE_SH_VERTEX
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _DBUFFER_MRT1 _DBUFFER_MRT2 _DBUFFER_MRT3
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile _ _LIGHT_LAYERS
            #pragma multi_compile _ _FORWARD_PLUS

            // -------------------------------------
            // Unity defined keywords
            #pragma multi_compile _ LIGHTMAP_SHADOW_MIXING
            #pragma multi_compile _ SHADOWS_SHADOWMASK
            #pragma multi_compile _ DIRLIGHTMAP_COMBINED
            #pragma multi_compile _ LIGHTMAP_ON
            #pragma multi_compile _ DYNAMICLIGHTMAP_ON
            #pragma multi_compile _ USE_LEGACY_LIGHTMAPS
            #pragma multi_compile_fog

            // -------------------------------------
            // GPU instancing
            #pragma multi_compile_instancing

            #include "NamerSurface.hlsl"
            // 05.1: post-preview include — ForwardLit ONLY (beside NamerSurface);
            // ShadowCaster/Depth/Meta passes stay post-free.
            #include "NamerPostPreview.hlsl"

            // The NAMER shader always decodes a tangent-space normal from the packed
            // surface texture, so the tangent interpolator is always required.
            struct Attributes
            {
                float4 positionOS   : POSITION;
                float3 normalOS     : NORMAL;
                float4 tangentOS    : TANGENT;
                float2 texcoord     : TEXCOORD0;
                float4 color        : COLOR;
                float2 staticLightmapUV   : TEXCOORD1;
                float2 dynamicLightmapUV  : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float2 uv                       : TEXCOORD0;
                float4 vertexColor              : TEXCOORD4;
                float3 positionWS               : TEXCOORD1;
                float3 normalWS                 : TEXCOORD2;
                float4 tangentWS                : TEXCOORD3;    // xyz: tangent, w: sign
#ifdef _ADDITIONAL_LIGHTS_VERTEX
                half4 fogFactorAndVertexLight   : TEXCOORD5;    // x: fogFactor, yzw: vertex light
#else
                half  fogFactor                 : TEXCOORD5;
#endif
#if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
                float4 shadowCoord              : TEXCOORD6;
#endif
                DECLARE_LIGHTMAP_OR_SH(staticLightmapUV, vertexSH, 8);
#ifdef DYNAMICLIGHTMAP_ON
                float2  dynamicLightmapUV       : TEXCOORD9;
#endif
                float4 positionCS               : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            void InitializeNamerInputData(Varyings input, half3 normalTS, out InputData inputData)
            {
                inputData = (InputData)0;

                inputData.positionWS = input.positionWS;

                half3 viewDirWS = GetWorldSpaceNormalizeViewDir(input.positionWS);

                float sgn = input.tangentWS.w;      // should be either +1 or -1
                float3 bitangent = sgn * cross(input.normalWS.xyz, input.tangentWS.xyz);
                half3x3 tangentToWorld = half3x3(input.tangentWS.xyz, bitangent, input.normalWS.xyz);
                inputData.tangentToWorld = tangentToWorld;
                inputData.normalWS = TransformTangentToWorld(normalTS, tangentToWorld);

                inputData.normalWS = NormalizeNormalPerPixel(inputData.normalWS);
                inputData.viewDirectionWS = viewDirWS;

#if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
                inputData.shadowCoord = input.shadowCoord;
#elif defined(MAIN_LIGHT_CALCULATE_SHADOWS)
                inputData.shadowCoord = TransformWorldToShadowCoord(inputData.positionWS);
#else
                inputData.shadowCoord = float4(0, 0, 0, 0);
#endif

#ifdef _ADDITIONAL_LIGHTS_VERTEX
                inputData.fogCoord = InitializeInputDataFog(float4(input.positionWS, 1.0), input.fogFactorAndVertexLight.x);
                inputData.vertexLighting = input.fogFactorAndVertexLight.yzw;
#else
                inputData.fogCoord = InitializeInputDataFog(float4(input.positionWS, 1.0), input.fogFactor);
#endif

                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
            }

            void InitializeNamerBakedGIData(Varyings input, inout InputData inputData)
            {
#if defined(DYNAMICLIGHTMAP_ON)
                inputData.bakedGI = SAMPLE_GI(input.staticLightmapUV, input.dynamicLightmapUV, input.vertexSH, inputData.normalWS);
                inputData.shadowMask = SAMPLE_SHADOWMASK(input.staticLightmapUV);
#else
                inputData.bakedGI = SAMPLE_GI(input.staticLightmapUV, input.vertexSH, inputData.normalWS);
                inputData.shadowMask = SAMPLE_SHADOWMASK(input.staticLightmapUV);
#endif
            }

            Varyings NamerLitPassVertex(Attributes input)
            {
                Varyings output = (Varyings)0;

                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                VertexPositionInputs vertexInput = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs normalInput = GetVertexNormalInputs(input.normalOS, input.tangentOS);

                half3 vertexLight = VertexLighting(vertexInput.positionWS, normalInput.normalWS);

                half fogFactor = 0;
                #if !defined(_FOG_FRAGMENT)
                    fogFactor = ComputeFogFactor(vertexInput.positionCS.z);
                #endif

                output.uv = TRANSFORM_TEX(input.texcoord, _BaseResidualMap);
                output.vertexColor = input.color;

                output.normalWS = normalInput.normalWS;

                real sign = input.tangentOS.w * GetOddNegativeScale();
                output.tangentWS = half4(normalInput.tangentWS.xyz, sign);

                OUTPUT_LIGHTMAP_UV(input.staticLightmapUV, unity_LightmapST, output.staticLightmapUV);
#ifdef DYNAMICLIGHTMAP_ON
                output.dynamicLightmapUV = input.dynamicLightmapUV.xy * unity_DynamicLightmapST.xy + unity_DynamicLightmapST.zw;
#endif
                OUTPUT_SH(output.normalWS.xyz, output.vertexSH);

#ifdef _ADDITIONAL_LIGHTS_VERTEX
                output.fogFactorAndVertexLight = half4(fogFactor, vertexLight);
#else
                output.fogFactor = fogFactor;
#endif

                output.positionWS = vertexInput.positionWS;

#if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
                output.shadowCoord = GetShadowCoord(vertexInput);
#endif

                output.positionCS = vertexInput.positionCS;
                return output;
            }

            half4 NamerLitPassFragment(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                SurfaceData surfaceData;
                InitializeNamerSurfaceData(input.uv, input.vertexColor, surfaceData);

                InputData inputData;
                InitializeNamerInputData(input, surfaceData.normalTS, inputData);

                InitializeNamerBakedGIData(input, inputData);

                half4 color = UniversalFragmentPBR(inputData, surfaceData);
                // 05.1 D-04: in-shader post-preview grade (Stylized + Post lens
                // ONLY, between the PBR compose and fog so the grade hits lit
                // color, not fog/alpha). _PostEnable defaults to 0 — shipped
                // runtime materials are byte-identical; the scene Volume stays
                // the runtime truth.
                ApplyNamerPostPreview(color.rgb);
                color.rgb = MixFog(color.rgb, inputData.fogCoord);
                color.a = OutputAlpha(color.a, IsSurfaceTypeTransparent(_Surface));

                return color;
            }
            ENDHLSL
        }

        // ------------------------------------------------------------------
        // Shadow caster pass
        Pass
        {
            Name "ShadowCaster"
            Tags
            {
                "LightMode" = "ShadowCaster"
            }

            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull[_Cull]

            HLSLPROGRAM
            #pragma target 2.0

            #pragma vertex NamerShadowPassVertex
            #pragma fragment NamerShadowPassFragment

            #pragma shader_feature_local _ALPHATEST_ON
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            #include "NamerSurface.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct ShadowAttributes
            {
                float4 positionOS   : POSITION;
                float3 normalOS     : NORMAL;
                float2 texcoord     : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct ShadowVaryings
            {
                #if defined(_ALPHATEST_ON)
                    float2 uv       : TEXCOORD0;
                #endif
                float4 positionCS   : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            float4 GetNamerShadowPositionHClip(ShadowAttributes input)
            {
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);

#if _CASTING_PUNCTUAL_LIGHT_SHADOW
                float3 lightDirectionWS = normalize(_LightPosition - positionWS);
#else
                float3 lightDirectionWS = _LightDirection;
#endif

                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));
                positionCS = ApplyShadowClamping(positionCS);
                return positionCS;
            }

            ShadowVaryings NamerShadowPassVertex(ShadowAttributes input)
            {
                ShadowVaryings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);

                #if defined(_ALPHATEST_ON)
                    output.uv = TRANSFORM_TEX(input.texcoord, _BaseResidualMap);
                #endif

                output.positionCS = GetNamerShadowPositionHClip(input);
                return output;
            }

            half4 NamerShadowPassFragment(ShadowVaryings input) : SV_TARGET
            {
                UNITY_SETUP_INSTANCE_ID(input);

                #if defined(_ALPHATEST_ON)
                    AlphaDiscard(SAMPLE_TEXTURE2D(_BaseResidualMap, sampler_BaseResidualMap, input.uv).a * _BaseColor.a, _Cutoff);
                #endif

                return 0;
            }
            ENDHLSL
        }

        // ------------------------------------------------------------------
        // Depth-only pass (depth prepass)
        Pass
        {
            Name "DepthOnly"
            Tags
            {
                "LightMode" = "DepthOnly"
            }

            ZWrite On
            ColorMask R
            Cull[_Cull]

            HLSLPROGRAM
            #pragma target 2.0

            #pragma vertex NamerDepthOnlyVertex
            #pragma fragment NamerDepthOnlyFragment

            #pragma shader_feature_local _ALPHATEST_ON
            #pragma multi_compile_instancing

            #include "NamerSurface.hlsl"

            struct DepthAttributes
            {
                float4 position     : POSITION;
                float2 texcoord     : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct DepthVaryings
            {
                #if defined(_ALPHATEST_ON)
                    float2 uv       : TEXCOORD0;
                #endif
                float4 positionCS   : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            DepthVaryings NamerDepthOnlyVertex(DepthAttributes input)
            {
                DepthVaryings output = (DepthVaryings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                #if defined(_ALPHATEST_ON)
                    output.uv = TRANSFORM_TEX(input.texcoord, _BaseResidualMap);
                #endif
                output.positionCS = TransformObjectToHClip(input.position.xyz);
                return output;
            }

            half NamerDepthOnlyFragment(DepthVaryings input) : SV_TARGET
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                #if defined(_ALPHATEST_ON)
                    AlphaDiscard(SAMPLE_TEXTURE2D(_BaseResidualMap, sampler_BaseResidualMap, input.uv).a * _BaseColor.a, _Cutoff);
                #endif

                return input.positionCS.z;
            }
            ENDHLSL
        }

        // ------------------------------------------------------------------
        // Depth-normals pass (SSAO / depth-normals texture)
        Pass
        {
            Name "DepthNormals"
            Tags
            {
                "LightMode" = "DepthNormals"
            }

            ZWrite On
            Cull[_Cull]

            HLSLPROGRAM
            #pragma target 2.0

            #pragma vertex NamerDepthNormalsVertex
            #pragma fragment NamerDepthNormalsFragment

            #pragma shader_feature_local _ALPHATEST_ON
            #pragma multi_compile_instancing

            #include "NamerSurface.hlsl"

            struct DepthNormalsAttributes
            {
                float4 positionOS   : POSITION;
                float4 tangentOS    : TANGENT;
                float2 texcoord     : TEXCOORD0;
                float3 normal       : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct DepthNormalsVaryings
            {
                float4 positionCS  : SV_POSITION;
                float2 uv          : TEXCOORD1;
                half3 normalWS     : TEXCOORD2;
                half4 tangentWS    : TEXCOORD4;    // xyz: tangent, w: sign
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            DepthNormalsVaryings NamerDepthNormalsVertex(DepthNormalsAttributes input)
            {
                DepthNormalsVaryings output = (DepthNormalsVaryings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                output.uv = TRANSFORM_TEX(input.texcoord, _BaseResidualMap);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);

                VertexPositionInputs vertexInput = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs normalInput = GetVertexNormalInputs(input.normal, input.tangentOS);

                output.normalWS = half3(normalInput.normalWS);
                float sign = input.tangentOS.w * float(GetOddNegativeScale());
                output.tangentWS = half4(normalInput.tangentWS.xyz, sign);

                return output;
            }

            void NamerDepthNormalsFragment(DepthNormalsVaryings input, out half4 outNormalWS : SV_Target0)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                #if defined(_ALPHATEST_ON)
                    AlphaDiscard(SAMPLE_TEXTURE2D(_BaseResidualMap, sampler_BaseResidualMap, input.uv).a * _BaseColor.a, _Cutoff);
                #endif

                float4 surface = SAMPLE_TEXTURE2D(_SurfaceMap, sampler_SurfaceMap, input.uv);
                float3 normalTS = NamerOctahedralDecode(surface.rg);

                float sgn = input.tangentWS.w;
                float3 bitangent = sgn * cross(input.normalWS.xyz, input.tangentWS.xyz);
                float3 normalWS = TransformTangentToWorld(normalTS, half3x3(input.tangentWS.xyz, bitangent, input.normalWS.xyz));

                outNormalWS = half4(NormalizeNormalPerPixel(normalWS), 0.0);
            }
            ENDHLSL
        }

        // ------------------------------------------------------------------
        // Meta pass (lightmap / reflection probe baking)
        Pass
        {
            Name "Meta"
            Tags
            {
                "LightMode" = "Meta"
            }

            Cull Off

            HLSLPROGRAM
            #pragma target 2.0

            #pragma vertex NamerMetaVertex
            #pragma fragment NamerMetaFragment

            #pragma shader_feature_local_fragment _EMISSION

            // NamerSurface (Core.hlsl -> UnityInput.hlsl, which declares
            // unity_LightmapST) must be included BEFORE MetaInput/MetaPass:
            // the reverse order leaves unity_LightmapST undeclared in the
            // Meta vertex program on metal.
            #include "NamerSurface.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/MetaInput.hlsl"

            struct MetaAttributes
            {
                float4 positionOS   : POSITION;
                float3 normalOS     : NORMAL;
                float4 color        : COLOR;
                float2 uv0          : TEXCOORD0;
                float2 uv1          : TEXCOORD1;
                float2 uv2          : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct MetaVaryings
            {
                float4 positionCS   : SV_POSITION;
                float2 uv           : TEXCOORD0;
                float4 vertexColor  : TEXCOORD1;
            };

            MetaVaryings NamerMetaVertex(MetaAttributes input)
            {
                MetaVaryings output = (MetaVaryings)0;
                output.positionCS = UnityMetaVertexPosition(input.positionOS.xyz, input.uv1, input.uv2);
                output.uv = TRANSFORM_TEX(input.uv0, _BaseResidualMap);
                output.vertexColor = input.color;
                return output;
            }

            half4 NamerMetaFragment(MetaVaryings input) : SV_Target
            {
                float4 surface      = SAMPLE_TEXTURE2D(_SurfaceMap, sampler_SurfaceMap, input.uv);
                float4 baseResidual = SAMPLE_TEXTURE2D(_BaseResidualMap, sampler_BaseResidualMap, input.uv);

                bool metallic;
                bool emissive;
                float roughness;
                float smoothness;
                float ao;
                float3 normalTS;
                NAMER_DECODE_SURFACE(surface, metallic, emissive, roughness, smoothness, normalTS, ao);

                UnityMetaInput metaInput;
                metaInput.Albedo = baseResidual.rgb * _BaseColor.rgb * input.vertexColor.rgb;
#ifdef _EMISSION
                metaInput.Emission = _EmissionColor.rgb * (emissive ? 1.0 : 0.0);
#else
                metaInput.Emission = half3(0.0, 0.0, 0.0);   // keyword off: never bake the stale HDR color
#endif

                return UnityMetaFragment(metaInput);
            }
            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
