// Petal Pond water surface (URP).
// The mesh is displaced on the CPU by WaterSurface.cs, so this shader only
// shades it: see-through body color, sky reflection that grows toward grazing
// angles (Fresnel), a sharp sun glint, faint petal shadows, and a pale tint on
// freshly disturbed water (passed in the vertex color's red channel).
Shader "PetalPond/Water"
{
    Properties
    {
        _ShallowColor ("Water Color (looking straight down)", Color) = (0.20, 0.45, 0.43, 1)
        _DeepColor ("Water Color (at an angle)", Color) = (0.05, 0.17, 0.21, 1)
        _Clarity ("Clarity", Range(0, 1)) = 0.62
        _SkyHorizonColor ("Sky Reflection (horizon)", Color) = (0.86, 0.88, 0.90, 1)
        _SkyZenithColor ("Sky Reflection (overhead)", Color) = (0.55, 0.68, 0.80, 1)
        _ReflectionStrength ("Reflection Strength", Range(0, 1.5)) = 0.9
        _FresnelPower ("Fresnel Power", Range(1, 8)) = 5
        _SpecularColor ("Sun Glint Color", Color) = (1, 0.96, 0.9, 1)
        _Shininess ("Sun Glint Sharpness", Range(16, 2048)) = 700
        _SpecularStrength ("Sun Glint Strength", Range(0, 4)) = 1.6
        _CrestColor ("Disturbed Water Tint", Color) = (0.85, 0.95, 0.96, 1)
        _CrestStrength ("Disturbed Water Strength", Range(0, 1)) = 0.3
        _ShadowStrength ("Petal Shadows on Surface", Range(0, 1)) = 0.3
        _DetailStrength ("Fine Ripple Strength", Range(0, 0.3)) = 0.06
        _DetailScale ("Fine Ripple Scale", Range(0.5, 12)) = 3.5
        _DetailSpeed ("Fine Ripple Speed", Range(0, 3)) = 0.7
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "ForwardWater"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fog

            // Transparent surfaces must sample the shadow map directly, not the screen-space shadow texture.
            #define _SURFACE_TYPE_TRANSPARENT 1

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _ShallowColor;
                half4 _DeepColor;
                half _Clarity;
                half4 _SkyHorizonColor;
                half4 _SkyZenithColor;
                half _ReflectionStrength;
                half _FresnelPower;
                half4 _SpecularColor;
                half _Shininess;
                half _SpecularStrength;
                half4 _CrestColor;
                half _CrestStrength;
                half _ShadowStrength;
                half _DetailStrength;
                half _DetailScale;
                half _DetailSpeed;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                half crest : TEXCOORD2;
                half fogFactor : TEXCOORD3;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs positionInputs = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = positionInputs.positionCS;
                output.positionWS = positionInputs.positionWS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.crest = input.color.r;
                output.fogFactor = ComputeFogFactor(positionInputs.positionCS.z);
                return output;
            }

            // Small moving ripples on top of the simulated waves, so the surface glints.
            float2 DetailSlope(float2 p, float t)
            {
                float2 s = 0;
                float2 d1 = float2(0.8, 0.6), d2 = float2(-0.5, 0.86), d3 = float2(0.2, -0.98);
                s += d1 * cos(dot(p, d1) * 1.00 + t * 1.3);
                s += d2 * cos(dot(p, d2) * 1.73 + t * 1.7) * 0.7;
                s += d3 * cos(dot(p, d3) * 2.61 + t * 2.3) * 0.45;
                return s;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float t = _Time.y * _DetailSpeed;
                float2 detail = DetailSlope(input.positionWS.xz * _DetailScale, t) * _DetailStrength;
                float3 normalWS = normalize(normalize(input.normalWS) + float3(-detail.x, 0, -detail.y));

                float3 viewWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
                float nDotV = saturate(dot(normalWS, viewWS));
                float fresnel = 0.02 + 0.98 * pow(1.0 - nDotV, _FresnelPower);

                // Sky reflection: a simple horizon-to-overhead gradient.
                float3 reflected = reflect(-viewWS, normalWS);
                half3 sky = lerp(_SkyHorizonColor.rgb, _SkyZenithColor.rgb, saturate(reflected.y));

                float4 shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                half shadow = lerp(1.0, mainLight.shadowAttenuation, _ShadowStrength);

                // Water body color, softly lit.
                half nDotL = saturate(dot(normalWS, mainLight.direction));
                half3 body = lerp(_DeepColor.rgb, _ShallowColor.rgb, nDotV);
                body *= (0.55 + 0.45 * nDotL) * mainLight.color * shadow;

                // Sun glint.
                float3 halfDir = normalize(mainLight.direction + viewWS);
                half glint = pow(saturate(dot(normalWS, halfDir)), _Shininess) * _SpecularStrength * mainLight.shadowAttenuation;
                half3 specular = glint * _SpecularColor.rgb * mainLight.color;

                half crest = saturate(input.crest) * _CrestStrength;

                half3 color = lerp(body, sky * _ReflectionStrength, fresnel);
                color += specular + crest * _CrestColor.rgb;

                half alpha = lerp(1.0 - _Clarity, 1.0, fresnel);
                alpha = saturate(alpha + crest * 0.5 + glint);

                color = MixFog(color, input.fogFactor);
                return half4(color, alpha);
            }
            ENDHLSL
        }
    }

    FallBack Off
}
