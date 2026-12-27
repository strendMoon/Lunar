Shader "LunarVan/VolumetricSunGlow"
{
    Properties
    {
        _Color ("Glow Color", Color) = (1, 0.82, 0.62, 1)
        _Intensity ("Intensity", Range(0, 2)) = 0.5
    }
    SubShader
    {
        Tags { "Queue" = "Transparent-50" "RenderType" = "Transparent" "IgnoreProjector" = "True" "DisableBatching" = "True" "ForceNoShadowCasting" = "True" }
        Pass
        {
            Name "VolumetricSunGlow"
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
            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uv = v.uv;
                return o;
            }
            half4 frag(Varyings i) : SV_Target
            {
                float2 p = i.uv * 2.0 - 1.0; float r = saturate(length(p));
                float glow = pow(saturate(1.0 - r), 2.6); // Мягкое рассеивание вокруг солнца в атмосфере.
                float a = _Color.a * _Intensity * glow * 0.55;
                return half4(_Color.rgb * a, 1.0);
            }
            ENDHLSL
        }
    }
}
