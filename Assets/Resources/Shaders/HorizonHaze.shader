Shader "LunarVan/HorizonHaze"
{
    Properties
    {
        _Color ("Haze Color", Color) = (0.24, 0.27, 0.42, 1)
        _HorizonAlpha ("Horizon Alpha", Range(0, 1)) = 0.94
        _FadeStart ("Fade Start (sin elevation)", Float) = 0.0
        _FadeEnd ("Fade End (sin elevation)", Float) = 0.42
    }
    SubShader
    {
        Tags { "Queue" = "Transparent+20" "RenderType" = "Transparent" "IgnoreProjector" = "True" "DisableBatching" = "True" }
        Pass
        {
            Name "Haze"
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float _HorizonAlpha;
                float _FadeStart;
                float _FadeEnd;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 dirOS : TEXCOORD0; };
            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.dirOS = normalize(v.positionOS.xyz);
                return o;
            }
            half4 frag(Varyings i) : SV_Target
            {
                float t = saturate(i.dirOS.y); // 0 — горизонт, 1 — зенит (сфера не наклоняется: локальный Y = мировой верх).
                float k = 1.0 - smoothstep(_FadeStart, _FadeEnd, t); // Плавное растворение дымки вверх к звёздам.
                float a = _HorizonAlpha * k * k;
                return half4(_Color.rgb, a);
            }
            ENDHLSL
        }
    }
}
