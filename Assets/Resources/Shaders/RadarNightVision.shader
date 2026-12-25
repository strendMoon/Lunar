Shader "LunarVan/RadarNightVision"
{
    Properties
    {
        _MainTex ("Radar Texture", 2D) = "black" {}
        _Tint ("Phosphor Tint", Color) = (0.42, 1.0, 0.52, 1)
        _Brightness ("Brightness", Range(0, 2)) = 1.15
        _NoiseAmount ("Noise Amount", Range(0, 1)) = 0.30
        _ScanStrength ("Scanline Strength", Range(0, 1)) = 0.40
        _Storm ("Storm Noise", Range(0, 1)) = 0
        _Power ("Power", Range(0, 1)) = 0
        _Frame ("Frame Seed", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Cull Off
        ZWrite On
        ZTest LEqual
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;
            fixed4 _Tint;
            float _Brightness;
            float _NoiseAmount;
            float _ScanStrength;
            float _Storm;
            float _Power;
            float _Frame;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 suv : TEXCOORD1;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.suv = v.uv;
                return o;
            }

            float hash21(float2 p)
            {
                return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453);
            }

            float lumaAt(float2 uv)
            {
                fixed3 c = tex2D(_MainTex, uv).rgb;
                return dot(c, float3(0.299, 0.587, 0.114));
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float2 c = i.suv * 2.0 - 1.0;
                // Лёгкая бочкообразная дисторсия ЭЛТ-экрана.
                c *= 1.0 + 0.055 * dot(c, c);
                float2 uv = c * 0.5 + 0.5;
                float inside = step(0.0, uv.x) * step(uv.x, 1.0) * step(0.0, uv.y) * step(uv.y, 1.0);
                float lum = lumaAt(saturate(uv)) * inside;

                // Подсветка контуров (края дороги, обрывов, вешек и кристаллов) — разностный фильтр по соседним пикселям низкого разрешения.
                float2 px = float2(1.0 / 200.0, 1.0 / 150.0);
                float l = lumaAt(saturate(uv + float2(px.x, 0.0))) * inside;
                float r = lumaAt(saturate(uv - float2(px.x, 0.0))) * inside;
                float u = lumaAt(saturate(uv + float2(0.0, px.y))) * inside;
                float d = lumaAt(saturate(uv - float2(0.0, px.y))) * inside;
                float edge = saturate((abs(l - r) + abs(u - d)) * 2.4);

                // Горизонтальные полосы сканирования и медленно ползущая яркая полоса.
                float scan = 0.5 + 0.5 * sin(i.suv.y * 150.0 + _Time.y * 3.5);
                float roll = 0.5 + 0.5 * sin((i.suv.y - _Time.y * 0.22) * 6.2831853);
                float grain = hash21(float2(floor(uv.x * 200.0), floor(uv.y * 150.0) + _Frame * 19.0)) - 0.5;
                // Помехи/разрывы строк усиливаются во время радиационной бури.
                float tearLine = step(0.975 - 0.07 * _Storm, hash21(float2(floor(uv.y * 24.0), _Frame * 3.7)));
                float tearShift = (hash21(float2(_Frame, floor(uv.y * 24.0))) - 0.5) * 0.08 * _Storm * tearLine;
                float tearLum = lumaAt(saturate(uv + float2(tearShift, 0.0))) * inside;

                float signal = max(lum, tearLum) * 0.95 + edge * 0.85;
                float val = signal * _Brightness * (0.78 + 0.22 * scan);
                val += grain * _NoiseAmount * (0.24 + 0.65 * _Storm);
                val += tearLine * _Storm * 0.35;
                val += (roll - 0.5) * 0.055;
                val += _Storm * 0.035 * sin(_Time.y * 37.0);

                // Виньетка ЭЛТ и тёмные промежутки между строками развёртки.
                float vig = saturate(1.22 - dot(c, c) * 0.52);
                val *= vig;
                val *= 1.0 - _ScanStrength * 0.42 * (0.5 + 0.5 * step(0.5, frac(i.suv.y * 75.0)));

                float p = saturate(_Power);
                float3 col = _Tint.rgb * val * p;
                col += float3(0.010, 0.022, 0.012) * (0.05 + grain * 0.10) * (1.0 - p); // Едва заметная статика выключенного экрана.
                col += float3(0.0, 0.03, 0.01) * 0.18 * p; // Фосфорный подтон.
                return fixed4(saturate(col), 1.0);
            }
            ENDCG
        }
    }
    Fallback "Sprites/Default"
}
