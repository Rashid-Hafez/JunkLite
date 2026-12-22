// Blade arc: a ribbon swept by the mantis blade (mesh built by BladeArc.cs). uv = (birth time, 0 base .. 1 tip).
// Crescent: widest at the blade, thinning with age, with pixel scratches inside. Snapped to art pixels.
// Opacity steps down from the cutting edge to the inner rim and fades out with age; an additive glow surrounds it.
Shader "JunkLite/Player/Blade Arc"
{
    Properties
    {
        [Header(Colour)]
        [HDR] _EdgeColor("Cutting Edge", Color) = (3.2, 4.2, 4.2, 1)
        [HDR] _BodyColor("Arc", Color) = (0.35, 2.0, 1.9, 1)
        [HDR] _TailColor("Old End", Color) = (0.05, 0.45, 0.6, 1)
        _Alpha("Alpha", Range(0, 1)) = 1
        [Header(Shape)]
        _Width("Width At Blade", Range(0.05, 1)) = 0.6
        _EdgeWidth("Cutting Edge Width", Range(0, 0.5)) = 0.1
        _Taper("Taper With Age", Range(0.3, 4)) = 1.2
        _Scratches("Scratches", Range(0, 1)) = 0.55
        _ScratchRows("Scratch Rows", Range(3, 40)) = 16
        [Header(Fade)]
        _InnerAlpha("Opacity At Inner Rim", Range(0, 1)) = 0.3
        _FadePower("Trail Fade (higher = fades sooner)", Range(0.2, 4)) = 1.4
        _AlphaSteps("Pixel Opacity Steps (0 = smooth)", Range(0, 12)) = 5
        [Header(Glow)]
        [HDR] _GlowColor("Glow", Color) = (0.15, 1.4, 1.8, 1)
        _GlowWidth("Glow Width (needs Glow Margin on Blade Arc)", Range(0, 0.6)) = 0.14
        [Header(Depth)]
        _DepthPull("Depth Pull (world units, + = in front of body, - = behind the pixel art)", Float) = -0.2
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent+1" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            Name "BladeArc"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha, Zero One   // premultiplied: core is alpha-blended, glow is additive
            ZWrite Off ZTest LEqual Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
            half4 _EdgeColor, _BodyColor, _TailColor;
            half4 _GlowColor;
            float _Alpha, _Width, _EdgeWidth, _Taper, _Scratches, _ScratchRows, _DepthPull;
            float _InnerAlpha, _FadePower, _AlphaSteps, _GlowWidth;
            CBUFFER_END
            float4 _ArcState;   // x = now (same clock as uv.x), y = life, z = art pixels per local unit, w = seed

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float2 local : TEXCOORD1; };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                float3 ws = TransformObjectToWorld(v.positionOS.xyz);
                ws -= normalize(ws - _WorldSpaceCameraPos) * _DepthPull;
                o.positionCS = TransformWorldToHClip(ws);
                o.uv = float2((_ArcState.x - v.uv.x) / max(_ArcState.y, 1e-4), v.uv.y);   // x = age 0..1
                o.local = v.positionOS.xy;
                return o;
            }

            float Hash(float2 p) { p = frac(p * float2(0.1031, 0.1030)); p += dot(p, p.yx + 33.33); return frac((p.x + p.y) * p.x); }

            half4 Frag(Varyings i) : SV_Target
            {
                // Evaluate at the centre of the art pixel: move uv by the local-space snap, using screen derivatives.
                float2 snap = (floor(i.local * _ArcState.z) + 0.5) / _ArcState.z - i.local;
                float2 lx = ddx(i.local), ly = ddy(i.local);
                float det = lx.x * ly.y - lx.y * ly.x;
                float2 uv = i.uv;
                if (abs(det) > 1e-12)
                {
                    float2 st = float2(snap.x * ly.y - snap.y * ly.x, lx.x * snap.y - lx.y * snap.x) / det;
                    float2 d = ddx(i.uv) * st.x + ddy(i.uv) * st.y;
                    uv += clamp(d, -0.25, 0.25);
                }

                float age = uv.x, y = uv.y;          // y: 0 inner vertex, 1 blade tip, > 1 glow margin past the tip
                clip(min(age + 0.1, 1 - age));
                float life = saturate(1 - age);
                float fade = pow(life, _FadePower) * _Alpha;
                float width = max(_Width * pow(life, _Taper), 1e-3);
                float depth = (1 - y) / width;                          // < 0 past the edge, 0..1 crescent, > 1 inside

                half3 col = 0; half a = 0; half glow = 0;
                bool core = depth >= 0 && depth <= 1;
                if (core)
                {
                    float row = floor(y * _ScratchRows);
                    float scratch = Hash(float2(row + 5, _ArcState.w + 3));
                    core = !(depth > 0.25 && scratch < _Scratches * saturate(age * 1.5 + depth * 0.6 - 0.2));
                }
                if (core)
                {
                    col = (1 - y) < _EdgeWidth * (1 - age) ? _EdgeColor.rgb
                        : lerp(_BodyColor.rgb, _TailColor.rgb, floor(saturate(age * 0.7 + depth * 0.5) * 4) / 4);   // hard colour steps
                    a = lerp(1, _InnerAlpha, depth);
                }
                else
                {
                    float d = depth < 0 ? -depth * width : max(depth - 1, 0) * width;   // distance to the crescent in y units
                    glow = _GlowWidth > 0 ? saturate(1 - d / _GlowWidth) : 0;
                    glow *= glow;
                }
                if (_AlphaSteps >= 1)
                {
                    a = ceil(a * _AlphaSteps) / _AlphaSteps;
                    glow = floor(glow * _AlphaSteps + 0.5) / _AlphaSteps;
                }
                a *= fade; glow *= fade;
                if (a + glow <= 0.002) discard;
                return half4(col * a + _GlowColor.rgb * glow, a);
            }
            ENDHLSL
        }
    }
}
