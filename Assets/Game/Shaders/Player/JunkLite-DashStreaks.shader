// Dash pixel streaks. DashStreaks.cs captures the player's silhouette into a small texture (pass "Capture"), then this
// shader draws, on a quad BEHIND the body, hard pixel rows that trail back from the silhouette by a random length each.
// The body's own renderer and material are never touched. Everything is snapped to the character's art pixels.
Shader "JunkLite/Player/Dash Streaks"
{
    Properties
    {
        [Header(Shape)]
        _Density("Row Density", Range(0, 1)) = 0.7
        _RowHeight("Row Height (art pixels)", Range(1, 6)) = 2
        _LengthBias("Length Bias (high = few long rows)", Range(0.3, 5)) = 1.8
        _Breakup("Tail Breakup", Range(0, 1)) = 0.5
        [Header(Colour)]
        [HDR] _Tint("Tail Colour", Color) = (0.6, 3.2, 3.0, 1)
        _TintAmount("Tail Colour Amount", Range(0, 1)) = 0.8
        _Brightness("Body Colour Brightness", Range(0, 2)) = 0.8
        _Alpha("Alpha", Range(0, 1)) = 1
        [Header(Depth)]
        _DepthPush("Push Behind Body (world units)", Float) = 0.15
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
        float _Density, _RowHeight, _LengthBias, _Breakup, _TintAmount, _Brightness, _Alpha, _DepthPush;
        half4 _Tint;
        CBUFFER_END
        ENDHLSL

        Pass
        {
            Name "Streaks"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha, Zero One
            ZWrite Off ZTest LEqual Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag

            Texture2D<float4> _Silhouette;
            float4 _StreakSize;   // x = trail px, y = box px, z = direction (+1/-1 along the quad's U), w = current length px
            float _StreakSeed;

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                float3 ws = TransformObjectToWorld(v.positionOS.xyz);
                ws += normalize(ws - _WorldSpaceCameraPos) * _DepthPush;
                o.positionCS = TransformWorldToHClip(ws);
                o.uv = v.uv;
                return o;
            }

            float Hash(float2 p) { p = frac(p * float2(0.1031, 0.1030)); p += dot(p, p.yx + 33.33); return frac((p.x + p.y) * p.x); }

            float4 Load(int along, int row)
            {
                int box = (int)_StreakSize.y;
                if (along < 0 || along >= box) return 0;
                return _Silhouette.Load(int3(_StreakSize.z > 0 ? along : box - 1 - along, row, 0));
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float trail = _StreakSize.x, box = _StreakSize.y;
                float u = _StreakSize.z > 0 ? i.uv.x : 1 - i.uv.x;        // 0 = tail end, 1 = in front of the body
                int along = (int)floor(u * (trail + box) - trail);        // art pixels, 0 = back of the capture box
                int row = (int)floor(i.uv.y * box);

                float band = floor(row / max(_RowHeight, 1)) + 7;
                if (Hash(float2(band, _StreakSeed + 3)) > _Density) discard;
                float len = _StreakSize.w * lerp(0.12, 1, pow(Hash(float2(band * 1.7, _StreakSeed + 11)), _LengthBias));

                // Never over the body itself, whatever the draw order or depth setup.
                if (Load(along, row).a > 0.5) discard;

                // March toward the body: the first solid pixel within this row's length owns the streak.
                int first = max(0, -along), last = (int)len, hit = -1;
                float4 body = 0;
                [loop] for (int s = first; s <= last; s++)
                {
                    body = Load(along + s, row);
                    if (body.a > 0.5) { hit = s; break; }
                }
                if (hit < 0 || body.a < 0.8) discard;

                float t = hit / max(len, 1);
                // Square-ended gaps that get more frequent toward the tip.
                float gap = Hash(float2(floor((along + 512) / 5.0), band + _StreakSeed * 5));
                if (gap < _Breakup * saturate(t * 1.6 - 0.5)) discard;

                float4 inner = Load(along + hit + 3, row);                // skip the dark outline pixel if we can
                half3 col = (inner.a > 0.5 ? inner.rgb : body.rgb) * _Brightness;
                float tint = floor(saturate(t * 1.6 - 0.35) * 4 + 0.5) / 4;      // hard colour steps
                col = lerp(col, _Tint.rgb, tint * _TintAmount);
                return half4(col, _Alpha);
            }
            ENDHLSL
        }

        Pass
        {
            // Drawn only by DashStreaks.cs (CommandBuffer), never by the camera.
            Name "Capture"
            Tags { "LightMode" = "JunkLiteCapture" }
            Blend Off ZWrite Off ZTest Always Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag

            TEXTURE2D(_CaptureTex); SAMPLER(sampler_CaptureTex);
            TEXTURE2D(_CaptureMask); SAMPLER(sampler_CaptureMask);
            float4x4 _CaptureMatrix;   // skeleton local -> capture clip space

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; half4 color : COLOR; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; half4 color : TEXCOORD1; };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionCS = float4(mul(_CaptureMatrix, float4(v.positionOS.xyz, 1)).xy, 0.5, 1);
                o.uv = v.uv;
                o.color = v.color;
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                half4 c = SAMPLE_TEXTURE2D(_CaptureTex, sampler_CaptureTex, i.uv) * i.color;
                clip(c.a - 0.5);
                // Alpha 1 = body that streaks, 0.6 = body painted black in the mask: still solid, but gives off nothing.
                half emits = step(0.5, SAMPLE_TEXTURE2D(_CaptureMask, sampler_CaptureMask, i.uv).r);
                return half4(c.rgb, lerp(0.6, 1, emits));
            }
            ENDHLSL
        }
    }
}
