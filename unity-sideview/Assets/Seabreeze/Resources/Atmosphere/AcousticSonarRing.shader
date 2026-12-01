Shader "Hidden/Seabreeze/AcousticSonarRing"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _Color ("Base Color", Color) = (0.42, 0.92, 0.98, 1)
        _ListenColor ("Listen Color", Color) = (0.98, 0.80, 0.36, 1)
        _SpeakerTint ("Speaker Tint", Color) = (0.98, 0.80, 0.36, 1)
        _Intensity ("Intensity", Range(0, 1)) = 0
        _Listening ("Listening", Range(0, 1)) = 0
        _VoiceEnergy ("Voice Energy", Range(0, 1)) = 0.25
        _UnscaledTime ("Unscaled Time", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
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

            fixed4 _Color;
            fixed4 _ListenColor;
            fixed4 _SpeakerTint;
            float _Intensity;
            float _Listening;
            float _VoiceEnergy;
            float _UnscaledTime;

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
                float intensity = saturate(_Intensity);
                if (intensity <= 0.002) return fixed4(0, 0, 0, 0);

                float2 p = (i.uv - 0.5) * 2.0;
                float r = length(p);
                if (r > 1.0) return fixed4(0, 0, 0, 0);

                float t = _UnscaledTime;
                float listen = saturate(_Listening);
                float voice = saturate(_VoiceEnergy);
                float angle = atan2(p.y, p.x);

                // Voice-modulated acoustic ripple distortion
                float rippleMod =
                    (sin(angle * 6.0 + t * 5.2) * 0.016 +
                     sin(angle * 11.0 - t * 8.4) * 0.011) *
                    (0.3 + voice * 0.9) * smoothstep(0.12, 0.5, r);
                float rMod = max(0.0, r + rippleMod);

                // Expanding concentric acoustic sonar rings
                float freq = lerp(3.0, 4.8, listen);
                float speed = lerp(0.95, 1.85, listen);
                float wavePhase = frac(rMod * freq - t * speed);
                float ringCore = smoothstep(0.92, 0.99, wavePhase) + smoothstep(0.14, 0.0, wavePhase) * 0.65;
                float ringTrail = smoothstep(0.42, 0.0, wavePhase) * 0.22;
                float radialMask = smoothstep(0.08, 0.24, r) * (1.0 - smoothstep(0.58, 0.98, r));
                float rings = (ringCore + ringTrail) * radialMask;

                // Crisp outer acoustic lens rim when listening
                float rimRadius = lerp(0.62, 0.78, listen);
                float outerRim = smoothstep(0.028, 0.0, abs(rMod - rimRadius)) * (0.35 + listen * 0.65);

                // Translucent through-wall dark lens interior
                float innerDisc = (1.0 - smoothstep(rimRadius - 0.04, rimRadius + 0.02, r)) * (0.14 + listen * 0.28);
                float scanY = sin(i.uv.y * 88.0 - t * 9.0) * 0.5 + 0.5;
                float lensTint = innerDisc * (0.75 + scanY * 0.25);

                // Center 5-bar mini voice equalizer inside the acoustic core
                float bars = 0.0;
                if (abs(p.x) < 0.26 && abs(p.y) < 0.26)
                {
                    float bx = (p.x + 0.22) / 0.11; // 0..4
                    float idx = floor(bx + 0.5);
                    if (idx >= 0.0 && idx <= 4.0)
                    {
                        float distX = abs(bx - idx);
                        float h = (0.045 + 0.14 * (0.25 + voice * 0.85) *
                            (0.5 + 0.5 * sin(t * (6.5 + idx * 1.9) + idx * 1.4)));
                        float barMask = smoothstep(0.26, 0.14, distX) * smoothstep(h, h - 0.02, abs(p.y));
                        bars = barMask * (0.65 + listen * 0.35);
                    }
                }

                // Soft central pulse dot
                float coreGlow = smoothstep(0.32, 0.0, r) * (0.18 + voice * 0.22);

                // Color blend: cool sonar cyan -> warm investigative gold + subtle active speaker tint
                float3 accent = lerp(_Color.rgb, lerp(_ListenColor.rgb, _SpeakerTint.rgb, 0.42), listen);
                float3 lensRgb = float3(0.04, 0.08, 0.14);

                float brightMask = saturate(rings * 0.92 + outerRim + bars * 1.1 + coreGlow);
                float3 finalRgb = lerp(lensRgb, accent, saturate(brightMask * 1.15));
                float finalAlpha = saturate(lensTint + brightMask * (0.72 + listen * 0.24)) * intensity;

                return fixed4(finalRgb, finalAlpha) * i.color;
            }
            ENDCG
        }
    }
}
