Shader "Hidden/Seabreeze/WorldAnomalyGlitch"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _Tension ("Tension", Range(0, 1)) = 0
        _Burst ("Burst", Range(0, 1)) = 0
        _Flicker ("Flicker", Range(0, 1)) = 0
        _UnscaledTime ("Unscaled Time", Float) = 0
        _Seed ("Seed", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Overlay" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off
        ZWrite Off
        ZTest Always
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                float4 color : COLOR;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float4 color : COLOR;
            };

            float _Tension;
            float _Burst;
            float _Flicker;
            float _UnscaledTime;
            float _Seed;

            float hash11(float p)
            {
                p = frac(p * 0.1031);
                p *= p + 33.33;
                p *= p + p;
                return frac(p);
            }

            float hash21(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.color = v.color;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float2 uv = i.uv;
                float t = _UnscaledTime;
                float tension = saturate(_Tension);
                float burst = saturate(_Burst);
                float flicker = saturate(_Flicker);

                if (tension <= 0.001 && burst <= 0.001 && flicker <= 0.001)
                    return fixed4(0, 0, 0, 0);

                float3 rgb = float3(0, 0, 0);
                float alpha = 0;

                // 1. Subtle studio CRT scanlines + slow rolling sweep bar (active from Tier 1+)
                float scanBase = smoothstep(0.18, 0.95, tension);
                float fineScan = sin(uv.y * 540.0 + t * 14.0) * 0.5 + 0.5;
                float sweepY = frac(uv.y - t * 0.11);
                float sweepBand = smoothstep(0.08, 0.0, abs(sweepY - 0.5));
                float scanAlpha = (fineScan * 0.035 + sweepBand * 0.045) * scanBase;
                rgb += float3(0.06, 0.12, 0.20) * scanAlpha;
                alpha += scanAlpha;

                // 2. Horizontal broadcast tear bands with cyan/magenta RGB split fringes during bursts
                if (burst > 0.01)
                {
                    float qTime = floor(t * 24.0) + _Seed * 13.7;
                    float bandA = hash11(qTime * 1.13);
                    float bandB = hash11(qTime * 2.71 + 7.3);
                    float bandC = hash11(qTime * 4.19 + 19.1);
                    float hA = 0.012 + 0.032 * hash11(qTime + 3.1);
                    float hB = 0.008 + 0.024 * hash11(qTime + 9.7);
                    float hC = 0.006 + 0.018 * hash11(qTime + 15.2);

                    float mA = step(abs(uv.y - bandA), hA);
                    float mB = step(abs(uv.y - bandB), hB);
                    float mC = step(abs(uv.y - bandC), hC) * step(0.45, burst);
                    float tearMask = saturate(mA + mB + mC);

                    if (tearMask > 0.01)
                    {
                        float blockX = floor(uv.x * 48.0 + hash11(qTime + floor(uv.y * 90.0)) * 11.0);
                        float grain = hash21(float2(blockX, floor(uv.y * 220.0) + qTime));
                        float edgeDist = min(abs(uv.y - bandA) / max(0.001, hA), abs(uv.y - bandB) / max(0.001, hB));
                        float fringe = smoothstep(0.55, 1.0, edgeDist);

                        // Cyan/magenta studio signal separation + snow
                        float3 cyanCol = float3(0.20, 0.92, 0.98);
                        float3 magCol = float3(0.96, 0.24, 0.56);
                        float3 snowCol = float3(0.84, 0.92, 1.0) * grain;
                        float3 tearRgb = lerp(snowCol, lerp(cyanCol, magCol, step(0.5, frac(uv.x * 7.0 + qTime * 0.3))), 0.52 + 0.35 * fringe);

                        float tearAlpha = tearMask * burst * (0.14 + 0.24 * grain);
                        rgb = lerp(rgb, tearRgb, saturate(tearAlpha * 2.2));
                        alpha = saturate(alpha + tearAlpha);
                    }

                    // Brief vertical sync hairline jitter
                    float syncLine = step(0.996, hash11(floor(uv.y * 320.0) + qTime * 0.7));
                    float syncAlpha = syncLine * burst * 0.22;
                    rgb = lerp(rgb, float3(0.72, 0.94, 1.0), saturate(syncAlpha * 2.0));
                    alpha = saturate(alpha + syncAlpha);
                }

                // 3. Studio fluorescent tungsten flicker wash (brief cold shadow/strobe dip)
                if (flicker > 0.01)
                {
                    float strobe = sin(t * 95.0) * 0.5 + 0.5;
                    float3 studioTint = lerp(float3(0.02, 0.05, 0.11), float3(0.70, 0.86, 1.0), strobe * 0.35);
                    float flickerAlpha = flicker * (0.09 + 0.08 * strobe);
                    rgb = lerp(rgb, studioTint, saturate(flickerAlpha * 2.5));
                    alpha = saturate(alpha + flickerAlpha);
                }

                // 4. Subtle monitor edge darkness + faint micro-grain on borders
                float2 centered = uv - 0.5;
                float edge = smoothstep(0.32, 0.74, length(centered));
                float borderNoise = hash21(floor(uv * float2(320.0, 180.0)) + floor(t * 18.0));
                float edgeAlpha = edge * (tension * 0.13 + burst * 0.12) * (0.75 + 0.25 * borderNoise);
                rgb = lerp(rgb, float3(0.02, 0.05, 0.10), saturate(edgeAlpha * 1.4));
                alpha = saturate(alpha + edgeAlpha);

                return fixed4(rgb, saturate(alpha) * i.color.a);
            }
            ENDCG
        }
    }
}
