Shader "LunarVan/RadarNightVision"
{
    Properties
    {
        _MainTex ("Radar Texture", 2D) = "black" {}
        _Tint ("Phosphor Tint", Color) = (1.0, 0.64, 0.22, 1)
        _Brightness ("Brightness", Range(0, 2)) = 1.0
        _NoiseAmount ("Noise Amount", Range(0, 1)) = 0.30
        _ScanStrength ("Scanline Strength", Range(0, 1)) = 0.30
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
                c *= 1.0 + 0.035 * dot(c, c);
                float2 uv = c * 0.5 + 0.5;
                float inside = step(0.0, uv.x) * step(uv.x, 1.0) * step(0.0, uv.y) * step(uv.y, 1.0);

                // v0.73: 320×240, мягкое билинейное сглаживание (3×3 с весами) — без пиксельных квадратов.
                float2 px = float2(1.0 / 320.0, 1.0 / 240.0);
                float lum = (lumaAt(saturate(uv)) * 0.40
                    + (lumaAt(saturate(uv + float2(px.x * 0.85, 0.0))) + lumaAt(saturate(uv - float2(px.x * 0.85, 0.0)))
                     + lumaAt(saturate(uv + float2(0.0, px.y * 0.85))) + lumaAt(saturate(uv - float2(0.0, px.y * 0.85)))) * 0.10
                    + (lumaAt(saturate(uv + float2(px.x * 0.60, px.y * 0.60))) + lumaAt(saturate(uv - float2(px.x * 0.60, px.y * 0.60)))
                     + lumaAt(saturate(uv + float2(px.x * 0.60, -px.y * 0.60))) + lumaAt(saturate(uv - float2(px.x * 0.60, -px.y * 0.60)))) * 0.05) * inside;

                // Контуры рельефа (края дороги, обрывы, вешки, кристаллы): разностный фильтр по 4 направлениям.
                float l = lumaAt(saturate(uv + float2(px.x, 0.0))) * inside;
                float r = lumaAt(saturate(uv - float2(px.x, 0.0))) * inside;
                float u = lumaAt(saturate(uv + float2(0.0, px.y))) * inside;
                float d = lumaAt(saturate(uv - float2(0.0, px.y))) * inside;
                float edge = saturate((abs(l - r) + abs(u - d)) * 2.10 + (abs(l + r - 2.0 * lum) + abs(u + d - 2.0 * lum)) * 0.90);

                // Редкие тонкие строчные разрывы только в бурю (не забивают экран шумом и не мешают читать дорогу).
                float tearLine = step(0.996 - 0.004 * _Storm, hash21(float2(floor(uv.y * 90.0), _Frame * 3.7)));
                float tearShift = (hash21(float2(_Frame, floor(uv.y * 90.0))) - 0.5) * 0.012 * _Storm * tearLine;
                float tearLum = lumaAt(saturate(uv + float2(tearShift, 0.0))) * inside;

                // Лёгкие горизонтальные полосы сканирования и мягкая полоса синхронизации.
                float scanWave = 0.5 + 0.5 * sin(i.suv.y * 120.0 * 6.2831853);
                float scan = 0.5 + 0.5 * sin(i.suv.y * 160.0 + _Time.y * 2.0);
                float roll = 0.5 + 0.5 * sin((i.suv.y - _Time.y * 0.16) * 6.2831853);
                float grain = hash21(float2(floor(uv.x * 320.0), floor(uv.y * 240.0) + _Frame * 19.0)) - 0.5;

                // Тоновая компрессия: поднимаем тёмную сцену бури, но не выжигаем её в белый (спокойное ночное видение).
                float source = max(lum, tearLum);
                float base = pow(saturate(source), 0.62) * 1.55;
                float raw = saturate(base + edge * 1.25);
                float signal = raw / (1.0 + 0.28 * raw); // Мягкое сжатие ярких участков (максимум ~0.78).
                float val = signal * _Brightness * (0.90 + 0.10 * scan);

                // v0.73: едва заметная зернистость/помехи (NoiseAmount остаётся диагностическим 0..1, но не забивает экран).
                val += grain * _NoiseAmount * (0.028 + 0.042 * _Storm);
                val += tearLine * _Storm * 0.030 * (0.35 + 0.65 * signal);
                val += (roll - 0.5) * 0.020;
                val += _Storm * 0.006 * sin(_Time.y * 31.0);

                // Мягкая виньетка ЭЛТ и лёгкие тёмные полосы между строками развёртки.
                float vig = saturate(1.10 - dot(c, c) * 0.34);
                val *= vig;
                val *= 1.0 - _ScanStrength * 0.24 * scanWave;

                float p = saturate(_Power);
                float3 col = _Tint.rgb * saturate(val) * p; // Спокойный монохромный янтарный фосфор.
                col += float3(0.010, 0.005, 0.002) * (0.03 + grain * 0.025) * (1.0 - p); // Едва заметная статика выключенного экрана.
                col += float3(0.022, 0.010, 0.003) * 0.06 * p; // Тёплый фосфорный подтон.
                return fixed4(saturate(col), 1.0);
            }
            ENDCG
        }
    }
    Fallback "Sprites/Default"
}
