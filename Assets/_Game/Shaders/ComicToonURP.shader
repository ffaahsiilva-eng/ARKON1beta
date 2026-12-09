Shader "Survival2D/ComicToonURP"
{
    Properties
    {
        [MainTexture] _BaseMap ("Base Map", 2D) = "white" {}
        [MainColor] _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
        _ShadowColor ("Shadow Tint", Color) = (0.38, 0.43, 0.58, 1)
        _RampThreshold ("Cel Threshold", Range(0.0, 1.0)) = 0.40
        _RampSmooth ("Cel Smoothness", Range(0.001, 0.5)) = 0.06
        _SpecStrength ("Rim Light Strength", Range(0.0, 1.0)) = 0.20
        _ColorLift ("Cartoon Color Lift", Range(0.0, 0.8)) = 0.0
        _Saturation ("Color Saturation", Range(0.5, 2.5)) = 1.35
        [HDR] _EmissionColor ("Emission Color", Color) = (0, 0, 0, 1)
        _EmissionMap ("Emission Mask", 2D) = "black" {}
        _EmissionBoost ("Emission Boost", Range(0.0, 8.0)) = 1.0

        [Header(Comic Ink Outline)]
        _OutlineWidth ("Outline Width", Range(0.0, 0.15)) = 0.035
        _OutlineColor ("Outline Color", Color) = (0.04, 0.04, 0.06, 1)

        [Header(Wind Sway)]
        _WindStrength ("Wind Strength", Range(0.0, 0.5)) = 0.0
        _WindSpeed ("Wind Speed", Range(0.0, 8.0)) = 2.0

        [Header(Wing Cloth Flutter)]
        _WingFlutter ("Wing Tip Flutter", Range(0.0, 0.25)) = 0.0
        _WingFlutterSpeed ("Wing Flutter Speed", Range(0.0, 12.0)) = 5.0
        _WingFlutterFreq ("Wing Feather Lag", Range(0.0, 24.0)) = 7.0
        _WingFlutterPhase ("Wing Flutter Phase", Float) = 0.0
        _WingSpan ("Wing Half Span", Float) = 0.5
        _WingTipTop ("Wing Flutter Top", Float) = 0.0
        _WingTipHeight ("Wing Flutter Falloff", Float) = 1.0

        [Header(Garment Hem Flutter)]
        _HemFlutter ("Hem Cloth Flutter", Range(0.0, 0.2)) = 0.0
        _HemFlutterSpeed ("Hem Flutter Speed", Range(0.0, 12.0)) = 4.0
        _HemFlutterFreq ("Hem Cloth Lag", Range(0.0, 24.0)) = 9.0
        _HemFlutterPhase ("Hem Flutter Phase", Float) = 0.0
        _HemTrailDir ("Hem Trail Dir (OS)", Vector) = (0, 0, -1, 0)
        _HemCenter ("Hem Center (OS)", Vector) = (0, 0, 0, 0)
        _HemAxis ("Hem Up Axis (OS)", Vector) = (0, 1, 0, 0)
        _HemTopY ("Hem Top (OS)", Float) = 1.0
        _HemBottomY ("Hem Bottom (OS)", Float) = 0.3
        _HemRadiusMin ("Hem Inner Radius (OS)", Float) = 0.2

        [HideInInspector] _Cutoff ("Alpha Cutoff", Range(0.0, 1.0)) = 0.5
        [HideInInspector] _FadeAlpha ("Fade Alpha", Range(0.0, 1.0)) = 1.0
        [HideInInspector] _StencilRef ("Stencil Reference", Float) = 0
        [HideInInspector] _StencilWriteMask ("Stencil Write Mask", Float) = 0
        [HideInInspector] _StencilComp ("Stencil Comparison", Float) = 8
        [HideInInspector] _StencilPass ("Stencil Pass Op", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Geometry"
        }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        TEXTURE2D(_BaseMap);
        SAMPLER(sampler_BaseMap);

        TEXTURE2D(_EmissionMap);
        SAMPLER(sampler_EmissionMap);

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half4 _ShadowColor;
            half _RampThreshold;
            half _RampSmooth;
            half _SpecStrength;
            half _ColorLift;
            half _Saturation;
            half4 _EmissionColor;
            float4 _EmissionMap_ST;
            half _EmissionBoost;
            float _OutlineWidth;
            half4 _OutlineColor;
            float _WindStrength;
            float _WindSpeed;
            float _WingFlutter;
            float _WingFlutterSpeed;
            float _WingFlutterFreq;
            float _WingFlutterPhase;
            float _WingSpan;
            float _WingTipTop;
            float _WingTipHeight;
            float _HemFlutter;
            float _HemFlutterSpeed;
            float _HemFlutterFreq;
            float _HemFlutterPhase;
            float4 _HemTrailDir;
            float4 _HemCenter;
            float4 _HemAxis;
            float _HemTopY;
            float _HemBottomY;
            float _HemRadiusMin;
            half _Cutoff;
            half _FadeAlpha;
        CBUFFER_END

        inline void ApplyFadeDither(float2 posCS, half fadeAlpha)
        {
            if (fadeAlpha < 0.999)
            {
                half dither = frac(52.9829189 * frac(dot(floor(posCS), float2(0.06711056, 0.00583715))));
                clip(fadeAlpha - dither - 0.001);
            }
        }

        inline void ApplyComicWind(inout float3 positionWS, float localY)
        {
            if (_WindStrength > 0.0001)
            {
                float swayMask = saturate((localY + 0.005) * 10.0);
                float wave = sin(_Time.y * _WindSpeed + positionWS.x * 0.55 + positionWS.z * 0.42) * 0.65
                           + cos(_Time.y * (_WindSpeed * 0.73) + positionWS.z * 0.80) * 0.35;
                positionWS.x += wave * _WindStrength * swayMask;
                positionWS.z += wave * (_WindStrength * 0.55) * swayMask;
            }
        }

        // Loose-cloth flutter for the hero's wings. Object space is used on purpose: the spine sits on
        // x = 0 and the hanging feathers sit at the bottom of the mesh, so the sway can be pinned at the
        // hinge and at the upper wing while the lower tips trail. Each feather lags the one before it,
        // which is what reads as cloth instead of a rigid plate.
        inline float3 ApplyWingFlutter(float3 positionOS)
        {
            if (_WingFlutter > 0.0001)
            {
                // Vertical mask: zero at _WingTipTop, full at the bottom edge. Only the hanging tips
                // move, the upper wing stays rigid.
                float down = saturate((_WingTipTop - positionOS.y) / max(_WingTipHeight, 0.0001));
                down = down * down * (3.0 - 2.0 * down);

                float w = saturate(abs(positionOS.x) / max(_WingSpan, 0.0001));
                float weight = down * (0.40 + 0.60 * w);
                weight *= weight;

                float phase = _WingFlutterPhase - w * _WingFlutterFreq - down * 2.2;
                float wave = sin(phase) * 0.70 + sin(phase * 1.87 + 1.2) * 0.30;

                positionOS.y += wave * _WingFlutter * weight;
                positionOS.z += cos(phase * 0.85 + 0.6) * _WingFlutter * 0.45 * weight;
                positionOS.x -= wave * _WingFlutter * 0.20 * weight;
            }
            return positionOS;
        }

        // Loose cloth for the hanging garment tips around the hero's waist. The mask lives in object
        // space on the bind pose, measured along the skeleton's own up axis (the export does not keep
        // the mesh Y-up), narrowed to the outer hem by its distance from the body axis. The trailing
        // direction is pushed in from the controller, and the wave phase grows with the radius so each
        // tattered point lags the one beside it.
        inline float3 ApplyHemFlutter(float3 positionOS)
        {
            if (_HemFlutter > 0.00001)
            {
                float3 axis = _HemAxis.xyz;
                float axisLen = length(axis);
                axis = axisLen > 0.0001 ? axis / axisLen : float3(0.0, 1.0, 0.0);

                float3 rel = positionOS - _HemCenter.xyz;
                float along = dot(rel, axis);
                float band = saturate((_HemTopY - along) / max(_HemTopY - _HemBottomY, 0.0001));
                band = band * band * (3.0 - 2.0 * band);

                float radius = length(rel - axis * along);
                float outer = smoothstep(_HemRadiusMin, _HemRadiusMin * 1.35 + 0.0001, radius);

                float weight = band * outer;
                weight *= weight;

                float phase = _HemFlutterPhase + _Time.y * _HemFlutterSpeed
                            - radius * _HemFlutterFreq - band * 1.9;
                float wave = sin(phase) * 0.72 + sin(phase * 1.71 + 1.3) * 0.28;

                float3 trail = _HemTrailDir.xyz - axis * dot(_HemTrailDir.xyz, axis);
                float trailLen = length(trail);
                trail = trailLen > 0.0001 ? trail / trailLen : cross(axis, float3(0.0, 0.0, 1.0));
                float3 perp = cross(axis, trail);

                float3 offset = trail * wave + perp * (cos(phase * 0.82 + 0.7) * 0.55);
                positionOS += offset * (_HemFlutter * weight);
                positionOS += axis * (sin(phase * 1.1 + 0.5) * 0.30 * _HemFlutter * weight);
            }
            return positionOS;
        }

        inline float3 ApplyClothFlutter(float3 positionOS)
        {
            return ApplyHemFlutter(ApplyWingFlutter(positionOS));
        }
        ENDHLSL

        // ====================================================================
        // PASS 1: Cel-Shaded Toon Lighting (Main Light + Point Lights + Shadows)
        // ====================================================================
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            Cull Back
            ZWrite On

            Stencil
            {
                Ref [_StencilRef]
                WriteMask [_StencilWriteMask]
                Comp [_StencilComp]
                Pass [_StencilPass]
            }

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS  : SV_POSITION;
                float2 uv          : TEXCOORD0;
                float3 positionWS  : TEXCOORD1;
                float3 normalWS    : TEXCOORD2;
                float4 shadowCoord : TEXCOORD3;
                float  fogFactor   : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);

                float3 positionOS = ApplyClothFlutter(input.positionOS.xyz);
                float3 positionWS = TransformObjectToWorld(positionOS);
                ApplyComicWind(positionWS, input.positionOS.y);
                VertexNormalInputs normInputs = GetVertexNormalInputs(input.normalOS);

                output.positionCS = TransformWorldToHClip(positionWS);
                output.positionWS = positionWS;
                output.normalWS = normInputs.normalWS;
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.shadowCoord = TransformWorldToShadowCoord(positionWS);
                output.fogFactor = ComputeFogFactor(output.positionCS.z);

                return output;
            }

            half3 ComputeToonBand(half NdotL, half atten, half3 lightColor)
            {
                half raw = saturate(NdotL) * atten;
                half band = smoothstep(_RampThreshold - _RampSmooth, _RampThreshold + _RampSmooth, raw);
                return lightColor * band;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                ApplyFadeDither(input.positionCS.xy, _FadeAlpha);

                half4 texColor = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                half3 liftedTex = lerp(texColor.rgb, half3(1.0, 1.0, 1.0), _ColorLift);
                half3 albedo = liftedTex * _BaseColor.rgb;
                half luma = dot(albedo, half3(0.299, 0.587, 0.114));
                albedo = saturate(lerp(half3(luma, luma, luma), albedo, _Saturation));
                half3 normalWS = normalize(input.normalWS);
                half3 viewDirWS = GetWorldSpaceNormalizeViewDir(input.positionWS);

                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                inputData.normalWS = normalWS;
                inputData.viewDirectionWS = viewDirWS;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                inputData.shadowCoord = TransformWorldToShadowCoord(input.positionWS);

                half4 shadowMask = half4(1, 1, 1, 1);

                // Main Directional Light
                Light mainLight = GetMainLight(inputData.shadowCoord, inputData.positionWS, shadowMask);
                half mainNdotL = dot(normalWS, mainLight.direction);
                half mainRaw = saturate(mainNdotL) * mainLight.shadowAttenuation * mainLight.distanceAttenuation;
                half mainBand = smoothstep(_RampThreshold - _RampSmooth, _RampThreshold + _RampSmooth, mainRaw);

                half3 ambient = SampleSH(normalWS);
                half3 shadedAmbient = max(ambient, _ShadowColor.rgb * 0.45);
                half3 directLighting = lerp(_ShadowColor.rgb * mainLight.color, mainLight.color, mainBand);

                // Rim highlight for comic pop
                half rim = 1.0 - saturate(dot(normalWS, viewDirWS));
                half rimBand = smoothstep(0.65, 0.72, rim) * mainBand * _SpecStrength;
                directLighting += mainLight.color * rimBand;

                // Additional Lights (Warm Lanterns, Braziers, Glows)
                half3 extraLights = half3(0, 0, 0);
                #if defined(_ADDITIONAL_LIGHTS)
                uint pixelLightCount = GetAdditionalLightsCount();

                #if USE_CLUSTER_LIGHT_LOOP
                [loop] for (uint lightIndex = 0; lightIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); lightIndex++)
                {
                    CLUSTER_LIGHT_LOOP_SUBTRACTIVE_LIGHT_CHECK
                    Light light = GetAdditionalLight(lightIndex, inputData.positionWS, shadowMask);
                    half ndl = saturate(dot(normalWS, light.direction));
                    half atten = light.distanceAttenuation * light.shadowAttenuation;
                    half band = smoothstep(0.08, 0.25, ndl * atten) * smoothstep(0.02, 0.22, atten);
                    extraLights += light.color * (band * 0.9 + atten * ndl * 0.45);
                }
                #endif

                LIGHT_LOOP_BEGIN(pixelLightCount)
                    Light light = GetAdditionalLight(lightIndex, inputData.positionWS, shadowMask);
                    half ndl = saturate(dot(normalWS, light.direction));
                    half atten = light.distanceAttenuation * light.shadowAttenuation;
                    half band = smoothstep(0.08, 0.25, ndl * atten) * smoothstep(0.02, 0.22, atten);
                    extraLights += light.color * (band * 0.9 + atten * ndl * 0.45);
                LIGHT_LOOP_END
                #endif

                // The mask holds the glow amount in its alpha channel (the RGB stays white), so a pixel
                // only emits where the base texture matched the requested hue range.
                half4 emissionSample = SAMPLE_TEXTURE2D(_EmissionMap, sampler_EmissionMap, input.uv);
                half3 emission = emissionSample.rgb * emissionSample.a * _EmissionColor.rgb * _EmissionBoost;
                half3 color = albedo * (shadedAmbient + directLighting * 0.65 + extraLights) + emission;
                color = MixFog(color, input.fogFactor);
                return half4(color, 1.0);
            }
            ENDHLSL
        }

        // ====================================================================
        // OCCLUDED BODY PASS (Triggered only by CharacterOcclusionFeature)
        // ====================================================================
        Pass
        {
            Name "OccludedBody"
            Tags { "LightMode" = "OccludedBody" }

            Cull Back
            ZTest Greater
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha

            Stencil
            {
                Ref 0
                ReadMask 1
                Comp Equal
            }

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex OcclVert
            #pragma fragment OcclFrag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float3 positionWS : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings OcclVert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);

                VertexPositionInputs posInputs = GetVertexPositionInputs(ApplyClothFlutter(input.positionOS.xyz));
                VertexNormalInputs normInputs = GetVertexNormalInputs(input.normalOS);

                output.positionCS = posInputs.positionCS;
                output.normalWS = normInputs.normalWS;
                output.positionWS = posInputs.positionWS;
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                return output;
            }

            half4 OcclFrag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                ApplyFadeDither(input.positionCS.xy, _FadeAlpha);
                half4 texColor = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                half3 normalWS = normalize(input.normalWS);
                half3 viewDirWS = normalize(GetWorldSpaceViewDir(input.positionWS));

                // Translucent ghosted silhouette + crisp fresnel rim contrast so characters clearly read behind trees, houses, and walls
                half fresnel = pow(1.0 - saturate(dot(normalWS, viewDirWS)), 1.6);
                half3 baseGhost = lerp(texColor.rgb * _BaseColor.rgb * 0.35, half3(0.32, 0.78, 1.0), 0.78);
                half3 rimGlow = half3(0.65, 0.94, 1.0) * fresnel;
                half3 color = baseGhost + rimGlow * 0.95;
                half alpha = saturate(0.58 + fresnel * 0.36);
                return half4(color, alpha);
            }
            ENDHLSL
        }

        // ====================================================================
        // PASS 2: Inverted Hull Comic Ink Outline (World Space + Smooth Normal)
        // ====================================================================
        Pass
        {
            Name "Outline"
            Tags { "LightMode" = "SRPDefaultUnlit" }

            Cull Front
            ZWrite On

            Stencil
            {
                Ref [_StencilRef]
                WriteMask [_StencilWriteMask]
                Comp [_StencilComp]
                Pass [_StencilPass]
            }

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex OutlineVert
            #pragma fragment OutlineFrag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float3 smoothNorm : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float  fogFactor  : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings OutlineVert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);

                float3 positionWS = TransformObjectToWorld(ApplyClothFlutter(input.positionOS.xyz));
                ApplyComicWind(positionWS, input.positionOS.y);
                float3 nOS = dot(input.smoothNorm, input.smoothNorm) > 0.01 ? input.smoothNorm : input.normalOS;
                float3 normalWS = normalize(TransformObjectToWorldNormal(nOS));

                // Uniform outline thickness in world units
                positionWS += normalWS * _OutlineWidth;
                output.positionCS = TransformWorldToHClip(positionWS);
                output.fogFactor = ComputeFogFactor(output.positionCS.z);
                return output;
            }

            half4 OutlineFrag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                ApplyFadeDither(input.positionCS.xy, _FadeAlpha);
                clip(_OutlineWidth - 0.0001);
                half3 col = MixFog(_OutlineColor.rgb, input.fogFactor);
                return half4(col, 1.0);
            }
            ENDHLSL
        }

        // ====================================================================
        // PASS 3: Shadow Caster
        // ====================================================================
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings ShadowVert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);

                float3 positionWS = TransformObjectToWorld(ApplyClothFlutter(input.positionOS.xyz));
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);

                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 lightDirectionWS = normalize(_LightPosition - positionWS);
                #else
                    float3 lightDirectionWS = _LightDirection;
                #endif

                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));
                positionCS = ApplyShadowClamping(positionCS);
                output.positionCS = positionCS;
                return output;
            }

            half4 ShadowFrag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                ApplyFadeDither(input.positionCS.xy, _FadeAlpha);
                return 0;
            }
            ENDHLSL
        }

        // ====================================================================
        // PASS 4: DepthOnly
        // ====================================================================
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask R
            Cull Back

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex DepthVert
            #pragma fragment DepthFrag
            #pragma multi_compile_instancing

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings DepthVert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                output.positionCS = TransformObjectToHClip(ApplyClothFlutter(input.positionOS.xyz));
                return output;
            }

            half4 DepthFrag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                ApplyFadeDither(input.positionCS.xy, _FadeAlpha);
                return 0;
            }
            ENDHLSL
        }
    }
}
