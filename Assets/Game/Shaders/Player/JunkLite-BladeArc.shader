// Blade arc: a ribbon swept by the mantis blade (mesh built by BladeArc.cs). uv = (birth time, 0 base .. 1 tip).
// Hard-edged crescent: widest at the blade, thinning with age, with pixel scratches inside. Snapped to art pixels.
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
            Blend SrcAlpha OneMinusSrcAlpha, Zero One
            ZWrite Off ZTest LEqual Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
            half4 _EdgeColor, _BodyColor, _TailColor;
            float _Alpha, _Width, _EdgeWidth, _Taper, _Scratches, _ScratchRows, _DepthPull;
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

                float age = uv.x, y = uv.y;
                clip(min(age + 0.1, 1 - age));
                float width = _Width * pow(saturate(1 - age), _Taper);
                float depth = (1 - y) / max(width, 1e-3);                 // 0 = cutting edge, 1 = inner rim
                clip(min(1 - depth, depth + 0.02));

                float row = floor(y * _ScratchRows);
                float scratch = Hash(float2(row + 5, _ArcState.w + 3));
                if (depth > 0.25 && scratch < _Scratches * saturate(age * 1.5 + depth * 0.6 - 0.2)) discard;

                half3 col = (1 - y) < _EdgeWidth * (1 - age) ? _EdgeColor.rgb
                    : lerp(_BodyColor.rgb, _TailColor.rgb, floor(saturate(age * 0.7 + depth * 0.5) * 4) / 4);   // hard colour steps
                return half4(col, _Alpha);
            }
            ENDHLSL
        }
    }
}
