Shader "LunarVan/VolumetricBeam"
{
    Properties
    {
        _Color ("Beam Color", Color) = (1, 0.93, 0.78, 1)
        _Intensity ("Intensity", Range(0, 2)) = 1
    }
    SubShader
    {
        Tags { "Queue" = "Transparent+100" "RenderType" = "Transparent" "IgnoreProjector" = "True" "DisableBatching" = "True" "ForceNoShadowCasting" = "True" }
        Pass
        {
            Name "VolumetricBeam"
            Blend One One
            ZWrite Off
            ZTest LEqual
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float _Intensity;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionOS : TEXCOORD0; float3 normalWS : TEXCOORD1; float3 viewDirWS : TEXCOORD2; };
            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionOS = v.positionOS.xyz;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                float3 wp = TransformObjectToWorld(v.positionOS.xyz);
                o.viewDirWS = _WorldSpaceCameraPos.xyz - wp;
                return o;
            }
            half4 frag(Varyings i) : SV_Target
            {
                float t = saturate(i.positionOS.y * 0.5 + 0.5); // 0 у фары → 1 вдали (цилиндр ориентирован +Y вдоль луча).
                float edge = pow(saturate(abs(dot(normalize(i.normalWS), normalize(i.viewDirWS)))), 1.35); // Мягкие края конуса.
                float fade = pow(saturate(1.0 - t), 1.65) * smoothstep(0.0, 0.06, t); // Плавное затухание к дальнему концу.
                float a = _Color.a * _Intensity * fade * edge * 0.55;
                return half4(_Color.rgb * a, 1.0); // Аддитивное свечение (Blend One One).
            }
            ENDHLSL
        }
    }
}
