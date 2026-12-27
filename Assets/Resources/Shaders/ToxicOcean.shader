Shader "LunarVan/ToxicOcean"
{
    Properties
    {
        _DeepColor ("Deep Water", Color) = (0.008, 0.045, 0.065, 1)
        _ShallowColor ("Shallow Water", Color) = (0.035, 0.24, 0.25, 1)
        _FoamColor ("Shore Foam", Color) = (0.70, 0.90, 0.86, 1)
        _HorizonColor ("Reflection Horizon", Color) = (0.22, 0.27, 0.42, 1)
        _ZenithColor ("Reflection Zenith", Color) = (0.03, 0.05, 0.12, 1)
        _PlanetColor ("Planet Glint Color", Color) = (0.75, 0.60, 1.0, 1)
        _PlanetDir ("Planet Direction", Vector) = (0.46, 0.17, 0.87, 0)
        _NormalMap ("Ripple Normal Map", 2D) = "bump" {}
        _ShoreMask ("Shore Mask (R foam, G shallow)", 2D) = "black" {}
        _MaskOrigin ("Mask Origin XY", Vector) = (-3000, -1500, 0, 0)
        _MaskSize ("Mask Size XY, InvSize ZW", Vector) = (6000, 10000, 0.0001667, 0.0001)
        _NormalTiling ("Normal Tiling (1/m)", Float) = 0.017
        _NormalStrength ("Normal Strength", Range(0, 2)) = 0.42
        _WaveSpeed ("Wave Speed", Float) = 0.032
        _FoamSharpen ("Foam Sharpen", Range(0.2, 4)) = 1.25
        _SunSpecBoost ("Sun Specular Boost", Range(0, 5)) = 1.0
    }
    SubShader
    {
        Tags { "Queue" = "Geometry+40" "RenderType" = "Opaque" "IgnoreProjector" = "True" "DisableBatching" = "True" "ForceNoShadowCasting" = "True" }
        Pass
        {
            Name "ToxicOcean"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off
            ZWrite On
            ZTest LEqual
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_NormalMap); SAMPLER(sampler_NormalMap);
            TEXTURE2D(_ShoreMask); SAMPLER(sampler_ShoreMask);

            CBUFFER_START(UnityPerMaterial)
                half4 _DeepColor;
                half4 _ShallowColor;
                half4 _FoamColor;
                half4 _HorizonColor;
                half4 _ZenithColor;
                half4 _PlanetColor;
                float4 _PlanetDir;
                float4 _MaskOrigin;
                float4 _MaskSize;
                float _NormalTiling;
                float _NormalStrength;
                float _WaveSpeed;
                float _FoamSharpen;
                float _SunSpecBoost;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 wp = TransformObjectToWorld(v.positionOS.xyz);
                o.positionWS = wp;
                o.positionCS = TransformWorldToHClip(wp);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float3 toCam = _WorldSpaceCameraPos.xyz - i.positionWS;
                float viewDist = length(toCam);
                float3 viewDir = toCam / max(viewDist, 1e-4);

                // Лёгкая рябь Normal Map: две разнесённые прокручивающиеся выборки мировой проекции.
                float2 wuv = i.positionWS.xz;
                float2 uv1 = wuv * _NormalTiling + float2(_Time.y * _WaveSpeed, _Time.y * _WaveSpeed * 0.63);
                float2 uv2 = wuv * (_NormalTiling * 1.73) + float2(-_Time.y * _WaveSpeed * 0.71, _Time.y * _WaveSpeed * 0.41);
                half3 n1 = SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, uv1).xyz * 2.0 - 1.0;
                half3 n2 = SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, uv2).xyz * 2.0 - 1.0;
                float farFade = saturate(1.0 - viewDist / 7000.0); // Вдали рябь мягче (без мерцания).
                float2 slope = (n1.xy + n2.xy * 0.8) * _NormalStrength * lerp(0.45, 1.0, farFade);
                float3 normalWS = normalize(float3(slope.x, 1.0, slope.y));

                // Маска берега (генерируется в рантайме по высотам Terrain): R — пена/мелководье у берега, G — отмель.
                float2 muv = (i.positionWS.xz - _MaskOrigin.xy) * _MaskSize.zw;
                float inside = step(0.0, muv.x) * step(muv.x, 1.0) * step(0.0, muv.y) * step(muv.y, 1.0);
                half4 mask = SAMPLE_TEXTURE2D(_ShoreMask, sampler_ShoreMask, saturate(muv)) * inside;
                float shallow = saturate(mask.g);
                float foamMask = saturate(mask.r);

                // Мягкая пена у берега: полосы прибоя, бегущие к суше, модулированные рябью.
                float waveLine = 0.5 + 0.5 * sin(foamMask * 17.0 + _Time.y * 1.15 + (n1.x + n2.y) * 3.5);
                float foamNoise = saturate(n1.x * 0.55 + n2.y * 0.55 + 0.55);
                float foamRaw = saturate(foamMask * (0.66 + 0.40 * waveLine) * (0.55 + 0.65 * foamNoise));
                float foam = pow(saturate((foamRaw - 0.30) / 0.62), _FoamSharpen) * 0.88;

                // Глубокий цвет воды с высветлением на отмели и бирюзовым «свечением» инопланетного мелководья.
                half3 deep = lerp(_DeepColor.rgb, _ShallowColor.rgb, shallow * 0.92);
                float vein = 0.5 + 0.5 * sin(wuv.x * 0.055 + _Time.y * 0.45 + n2.x * 2.0) * sin(wuv.y * 0.047 - _Time.y * 0.33 + n1.y * 2.0);
                deep += _ShallowColor.rgb * (0.28 * shallow * vein);

                // Отражение неба: умеренная френелевская смесь + градиент горизонта/зенита + полосы аврорального отражения и бликов ряби.
                float ndv = saturate(dot(normalWS, viewDir));
                float fres = saturate(0.03 + 0.62 * pow(1.0 - ndv, 3.8));
                float3 reflDir = reflect(-viewDir, normalWS);
                float up = saturate(reflDir.y);
                half3 skyRefl = lerp(_HorizonColor.rgb, _ZenithColor.rgb, pow(up, 0.55));
                float bands = 0.5 + 0.5 * sin(reflDir.x * 16.0 + reflDir.z * 9.0 + _Time.y * 0.04);
                float horizonGlow = pow(saturate(1.0 - up), 3.0);
                float skyStreaks = 0.5 + 0.5 * sin(reflDir.x * 13.0 - reflDir.z * 7.0 + n1.x * 5.0 + _Time.y * 0.08);
                skyRefl += _PlanetColor.rgb * (0.045 * bands * up) + _HorizonColor.rgb * (0.42 * skyStreaks * horizonGlow);
                half3 col = lerp(deep, skyRefl, fres);
                col += _ShallowColor.rgb * (0.16 * (n1.x + n2.y) * (0.35 + fres)); // Лёгкая светотень волновых гребней.

                // Блики солнца (острый + широкий) и планеты на горизонте.
                Light mainLight = GetMainLight();
                float3 sunDir = normalize(mainLight.direction);
                float3 hSun = normalize(sunDir + viewDir);
                float sunSpec = pow(saturate(dot(normalWS, hSun)), 240.0) * 3.0 + pow(saturate(dot(normalWS, hSun)), 26.0) * 0.20;
                float3 planetDir = normalize(_PlanetDir.xyz);
                float3 hPlanet = normalize(planetDir + viewDir);
                float planetSpec = pow(saturate(dot(normalWS, hPlanet)), 90.0) * 0.65 + pow(saturate(dot(normalWS, hPlanet)), 14.0) * 0.10;
                col += mainLight.color.rgb * (sunSpec * _SunSpecBoost) + _PlanetColor.rgb * planetSpec;

                // Горизонтальная дымка на скользящих углах и пена поверх.
                col = lerp(col, _HorizonColor.rgb, saturate(fres * 0.12));
                col = lerp(col, _FoamColor.rgb, saturate(foam * (0.55 + 0.45 * (1.0 - shallow * 0.4))));
                return half4(col, 1.0); // Дальний горизонт мягко растворяется куполом HorizonHaze (без шейдерного тумана, который на URP 17 полностью забивал воду цветом мглы).
            }
            ENDHLSL
        }
    }
    FallBack Off
}
