Shader "LunarVan/StormFogDome"
{
    Properties
    {
        _Color ("Fog Color", Color) = (0.11, 0.16, 0.24, 1)
        _Alpha ("Alpha", Range(0, 1)) = 0
    }
    SubShader
    {
        Tags { "Queue" = "Geometry+500" "RenderType" = "Transparent" "IgnoreProjector" = "True" "DisableBatching" = "True" "ForceNoShadowCasting" = "True" }
        Pass
        {
            Name "StormFogDome"
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite On
            ZTest LEqual
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float _Alpha;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; };
            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                return o;
            }
            half4 frag(Varyings i) : SV_Target
            {
                return half4(_Color.rgb, _Alpha); // При Alpha=1 полностью заливает небо/дальний план цветом мглы; ZWrite On не даёт скайбоксу перерисовать купол.
            }
            ENDHLSL
        }
    }
}
