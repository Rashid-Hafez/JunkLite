// JunkLite retro world pixelation. Used only by PixelateWorldFeature (Render Graph); not for materials.
// Pass 0 MaskedDownsample+Stylize -> low-res target
// Pass 1 Composite                -> lerp(low-res point upscale, full-res, character mask)
// Pass 2 VFXComposite             -> premultiplied low-res PixelVFX layer over camera colour
// Pass 3 CharacterMask            -> override shader for character layers: writes 1 where a character is visible
// Pass 4 CrispMaskAlpha           -> override shader for the PixelCrisp rendering layer (soft alpha coverage)
// Pass 5 CrispMaskAdditive        -> override shader for the PixelCrispAdditive rendering layer (brightness coverage)
// Pass 6 CrispMaskSolid           -> override shader for the PixelCrispSolid rendering layer (opaque meshes, coverage 1)
Shader "Hidden/JunkLite/PixelateWorld"
{
    Properties
    {
        // Defaults for the CharacterMask override pass when a character material lacks one of them.
        [HideInInspector] _MainTex ("Main", 2D) = "white" {}
        [HideInInspector] _BaseMap ("Base", 2D) = "white" {}
    }

    HLSLINCLUDE
    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
    ENDHLSL

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

        TEXTURE2D_X_FLOAT(_SceneDepthTex);   // _CameraDepthTexture (world + characters)
        TEXTURE2D_X(_CharacterMaskTex);      // pass 3 output, full res
        TEXTURE2D_X(_LowResTex);
        SamplerState s_point_clamp_sampler;

        float4 _SrcSize;     // xy = full-res size, zw = 1/size
        float4 _LowSize;     // xy = low-res size,  zw = 1/size
        float4 _Params0;     // x = sharpness, y = colorSteps, z = ditherStrength, w = highlightThreshold
        float4 _Params1;     // x = outlineStrength, y = unused, z = debugView, w = block size (whole source pixels)

        float SceneEye(float2 uv) { return LinearEyeDepth(SAMPLE_TEXTURE2D_X_LOD(_SceneDepthTex, s_point_clamp_sampler, uv, 0).r, _ZBufferParams); }
        float CharacterMask(float2 uv) { return SAMPLE_TEXTURE2D_X_LOD(_CharacterMaskTex, s_point_clamp_sampler, uv, 0).r; }

        static const float kBayer4[16] = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };

        float Bayer4(uint2 p)
        {
            return (kBayer4[(p.y & 3) * 4 + (p.x & 3)] + 0.5) / 16.0;
        }

        // World depth for the outline: character pixels report the centre depth so no ring forms around them.
        float OutlineEye(float2 uv, float centerEye)
        {
            return lerp(SceneEye(uv), centerEye, CharacterMask(uv));
        }

        half4 FragDownsample(Varyings input) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
            float2 lowPix  = floor(input.texcoord * _LowSize.xy);
            float2 block   = _Params1.ww;                          // source pixels per low-res pixel
            float2 origin  = lowPix * block;

            // Mask-weighted 4x4 box: character texels never bleed into world blocks.
            float3 sum = 0; float wSum = 0;
            [unroll] for (int y = 0; y < 4; y++)
            [unroll] for (int x = 0; x < 4; x++)
            {
                float2 uv = (origin + (float2(x, y) + 0.5) * 0.25 * block) * _SrcSize.zw;
                float w = 1.0 - CharacterMask(uv);
                sum  += SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, s_point_clamp_sampler, uv, 0).rgb * w;
                wSum += w;
            }

            float2 centerUV  = (origin + 0.5 * block) * _SrcSize.zw;
            float3 center    = SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, s_point_clamp_sampler, centerUV, 0).rgb;
            float  centerChr = CharacterMask(centerUV);
            float3 avg       = wSum > 0.01 ? sum / wSum : center;
            float3 col       = lerp(avg, center, _Params0.x * (1.0 - centerChr));

            // Retro posterize: luminance only (hue kept), perceptual bands, ordered dither.
            // HDR highlights above the threshold are left alone so Bloom stays smooth.
            float steps = _Params0.y;
            float threshold = max(_Params0.w, 1e-3);
            float lum = Luminance(col);
            if (steps > 0.5 && lum > 1e-4 && lum < threshold)
            {
                float p = sqrt(lum / threshold);
                float d = (Bayer4((uint2)lowPix) - 0.5) * _Params0.z;
                float q = max(floor(p * steps + 0.5 + d), 0.0) / steps;
                col *= (q * q * threshold) / lum;
            }

            // Pixel outline from world depth: darken behind silhouettes, lift front edges.
            float outline = _Params1.x;
            if (outline > 0.001 && centerChr < 0.5)
            {
                float2 t  = _LowSize.zw;
                float d0  = SceneEye(centerUV);
                float dL  = OutlineEye(centerUV - float2(t.x, 0), d0);
                float dR  = OutlineEye(centerUV + float2(t.x, 0), d0);
                float dD  = OutlineEye(centerUV - float2(0, t.y), d0);
                float dU  = OutlineEye(centerUV + float2(0, t.y), d0);
                float k   = 0.08 * d0;
                float nearest  = min(min(dL, dR), min(dD, dU));
                float farthest = max(max(dL, dR), max(dD, dU));
                float behind = step(k, d0 - nearest);
                float front  = step(k, farthest - d0) * (1.0 - behind);
                col *= 1.0 - outline * 0.6 * behind;
                col *= 1.0 + outline * 0.4 * front;
            }

            return half4(col, 1.0);
        }

        half4 FragComposite(Varyings input) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
            float2 uv  = input.texcoord;
            half4 full = SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, s_point_clamp_sampler, uv, 0);
            float2 lowUV = (floor(uv * _SrcSize.xy / _Params1.w) + 0.5) * _LowSize.zw;
            half3 low  = SAMPLE_TEXTURE2D_X_LOD(_LowResTex, s_point_clamp_sampler, lowUV, 0).rgb;
            float m    = CharacterMask(uv);

            if (_Params1.z > 1.5) return half4(low, 1.0);
            if (_Params1.z > 0.5) return half4(lerp(low * 0.25, half3(1, 0.2, 0.8), m), 1.0);
            return half4(lerp(low, full.rgb, m), full.a);
        }

        half4 FragVFX(Varyings input) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
            return SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, s_point_clamp_sampler, input.texcoord, 0);
        }
        ENDHLSL

        Pass
        {
            Name "MaskedDownsample"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragDownsample
            ENDHLSL
        }

        Pass
        {
            Name "Composite"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragComposite
            ENDHLSL
        }

        Pass
        {
            Name "VFXComposite"
            Blend One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragVFX
            ENDHLSL
        }

        // Passes 3-5 are DrawingSettings.overrideShader passes for mask renderer lists, so each renderer keeps its
        // own material properties. Spine/enemy shaders use _MainTex, particles _BaseMap; whichever is missing counts as
        // white (see MissingAsWhite). The mask is R8 with BlendOp Max: overlapping draws keep the strongest coverage.
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

        TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);

        struct MaskAttributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; half4 color : COLOR; };
        struct MaskVaryings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; half4 color : TEXCOORD1; };

        // Player smear: moves the tail vertices exactly like the character shader does, so the stretched tail
        // is masked (kept full res) with the body. A no-op for every renderer without smear values set.
        #include "Assets/Game/Shaders/Include/JunkLiteSmear.hlsl"

        MaskVaryings VertMask(MaskAttributes v)
        {
            MaskVaryings o;
            o.positionCS = TransformObjectToHClip(JunkLiteSmearOS(v.positionOS.xyz, v.uv));
            o.uv = v.uv;
            o.color = v.color;
            return o;
        }

        // A texture the renderer's material doesn't declare is bound to Unity's grey default (0.5 in all channels),
        // not this shader's "white" default, which halved coverage for Spine (_MainTex only) and particles
        // (_BaseMap only). Treat that exact grey as white.
        float4 MissingAsWhite(float4 t)
        {
            return all(abs(t - 0.5) < 0.004) ? float4(1, 1, 1, 1) : t;
        }

        half4 SampleMaskTex(MaskVaryings i)
        {
            float4 mainTex = MissingAsWhite(SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv));
            float4 baseMap = MissingAsWhite(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv));
            return half4(mainTex * baseMap * i.color);
        }

        // Occlusion: drop the pixel if world geometry in _CameraDepthTexture is in front of it.
        void ClipOccluded(float4 positionCS)
        {
            float2 screenUV = GetNormalizedScreenSpaceUV(positionCS);
            float sceneEye = LinearEyeDepth(SampleSceneDepth(screenUV), _ZBufferParams);
            float fragEye  = LinearEyeDepth(positionCS.z, _ZBufferParams);
            clip(sceneEye * 1.01 + 0.05 - fragEye);
        }

        // Renderers whose rendering layer mask is "Everything" (old particle defaults) match every filter;
        // they never opted in, so the crisp passes reject them. PixelateKeepCrisp never leaves that value.
        void ClipEverythingMask()
        {
            clip(asuint(unity_RenderingLayer.x) == 0xFFFFFFFFu ? -1.0 : 1.0);
        }

        // Characters: hard alpha-clipped silhouette.
        half4 FragMaskCharacter(MaskVaryings i) : SV_Target
        {
            clip(SampleMaskTex(i).a - 0.5);
            ClipOccluded(i.positionCS);
            return 1;
        }

        // PixelCrisp rendering layer: soft coverage from alpha (sprites, meshes, alpha-blended VFX, fog cards).
        half4 FragMaskAlpha(MaskVaryings i) : SV_Target
        {
            ClipEverythingMask();
            half cov = saturate(SampleMaskTex(i).a);
            clip(cov - 0.02);
            ClipOccluded(i.positionCS);
            return cov;
        }

        // PixelCrispAdditive rendering layer: coverage from brightness, since additive textures often have alpha 1.
        half4 FragMaskAdditive(MaskVaryings i) : SV_Target
        {
            ClipEverythingMask();
            half4 c = SampleMaskTex(i);
            half cov = saturate(max(c.r, max(c.g, c.b)) * c.a * 1.5);
            clip(cov - 0.02);
            ClipOccluded(i.positionCS);
            return cov;
        }

        // PixelCrispSolid rendering layer: opaque meshes, whose texture alpha is often smoothness, not coverage.
        half4 FragMaskSolid(MaskVaryings i) : SV_Target
        {
            ClipEverythingMask();
            ClipOccluded(i.positionCS);
            return 1;
        }
        ENDHLSL

        Pass
        {
            Name "CharacterMask"
            BlendOp Max
            Blend One One
            HLSLPROGRAM
            #pragma vertex VertMask
            #pragma fragment FragMaskCharacter
            ENDHLSL
        }

        Pass
        {
            Name "CrispMaskAlpha"
            BlendOp Max
            Blend One One
            HLSLPROGRAM
            #pragma vertex VertMask
            #pragma fragment FragMaskAlpha
            ENDHLSL
        }

        Pass
        {
            Name "CrispMaskAdditive"
            BlendOp Max
            Blend One One
            HLSLPROGRAM
            #pragma vertex VertMask
            #pragma fragment FragMaskAdditive
            ENDHLSL
        }

        Pass
        {
            Name "CrispMaskSolid"
            BlendOp Max
            Blend One One
            HLSLPROGRAM
            #pragma vertex VertMask
            #pragma fragment FragMaskSolid
            ENDHLSL
        }
    }
}
