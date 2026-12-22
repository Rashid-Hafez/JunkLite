#ifndef JUNKLITE_SMEAR_INCLUDED
#define JUNKLITE_SMEAR_INCLUDED

// Vertex smear for the player's Spine mesh (JunkLite/Spine/Sprite Smear). Include AFTER the URP Core include
// (needs TransformObjectToWorld). Used by the character shader passes AND by PixelateWorld.shader's character
// mask, so the stretched tail stays full resolution with the body.
//
// Look: the core of the character never moves. Only vertices in a thin outer band of the body (Edge Width) on the
// trailing side can smear, and only a random share of those (Noise Amount) do. The ones that do are thrown hard:
// full stretch, stepped, with a sideways flare. Result: a few sharp shards off the back edge, not a rubbery body.
//
// Per-vertex randomness is seeded from the vertex UV, which is stable per Spine vertex, so every pass
// (colour, depth, shadow, mask) moves the same vertex the same way and the silhouettes match.
//
// Runtime values come from SpriteSmearDriver through a MaterialPropertyBlock. When _SmearAmount or the vector is
// 0 the vertex is returned unchanged, and renderers that never set these (every other object) are unaffected.
// Uniforms sit outside Spine's closed UnityPerMaterial CBUFFER: the smear material is not SRP-Batcher batched
// (one renderer, negligible).

// Material sliders
float  _SmearStrength;      // overall multiplier
float  _SmearMaxLength;     // world units, clamps the trail
float  _SmearFalloff;       // >1 keeps the smear on the trailing edge, <1 spreads it over the body
float  _SmearSteps;         // 0 = smooth, 2..8 = hard stretch bands
float  _SmearNoiseScale;    // UV cell scale: high = every vertex random, low = chunks of vertices share a value
float  _SmearNoiseAmount;   // share of edge shards that break off: 0 = none, 1 = all
float  _SmearJitter;        // sideways flare/distortion of edge shards, as a fraction of the stretch
float  _SmearEdgeWidth;     // outer band that may move, as a fraction of the body half-size (0.15 = outer 15%)
float4 _SmearTint;          // HDR tint for the stretched tail (multiplies vertex colour, so >1 feeds bloom)
float  _SmearTintAmount;    // 0..1 how much of the tint the fully smeared tail gets
float  _SmearMaskOnly;      // 0 = paint mask x Edge Width band, 1 = paint mask alone decides (core lock off)

// Paint mask on the atlas UVs: white = may smear, black = never moves. Read per vertex (Spine mesh vertices),
// so paint broad zones. Default "white" = no effect.
TEXTURE2D(_SmearMask);
SAMPLER(sampler_SmearMask);

// Runtime (SpriteSmearDriver, property block). Default 0 = no smear.
float  _SmearAmount;        // 0..1 driver envelope (dash, pulses)
float4 _SmearVector;        // xyz = world-space trail vector (recent motion), w = half height of the body (perpendicular extent)
float4 _SmearPivot;         // xyz = world pivot, w = body half-extent along the motion
float  _SmearSeed;          // integer-valued, steps a few times per second so the shards re-roll like hand-drawn frames
float4 _SmearShape;         // per trigger (dash/attack): x = length scale, y = edge width scale. 0 = 1 (unset)

float JunkLiteSmearHash(float2 p)
{
    return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453);
}

// Returns the smeared world position. weight = 0..1 (after stepping) for tinting.
float3 JunkLiteSmearWS(float3 positionWS, float2 uv, out half weight)
{
    weight = 0;
    float k = _SmearStrength * _SmearAmount;
    float len = length(_SmearVector.xyz);
    if (k <= 0.0 || len < 1e-4) return positionWS;

    float3 dir = _SmearVector.xyz / len;
    float3 rel = positionWS - _SmearPivot.xyz;
    float along = dot(rel, dir);                                  // < 0 = behind the pivot
    float3 perp = rel - dir * along;                              // offset from the motion axis

    float perpLen = length(perp);
    float behind = saturate(-along / max(_SmearPivot.w, 1e-3));          // 0 at pivot, 1 at the trailing outline
    float vert = saturate(perpLen / max(_SmearVector.w, 1e-3));          // 0 on the motion axis, 1 at top/bottom outline
    float edge = max(behind, vert);                                      // 0 = core, 1 = outline (box distance)

    // Core lock: nothing inside (1 - width) moves. Hard ramp across the band, no soft falloff into the body.
    float lengthScale = _SmearShape.x > 0.0 ? _SmearShape.x : 1.0;
    float widthScale = _SmearShape.y > 0.0 ? _SmearShape.y : 1.0;
    float width = clamp(_SmearEdgeWidth * widthScale, 0.01, 1.0);
    float band = saturate((edge - (1.0 - width)) / width);
    band = pow(band, max(_SmearFalloff, 0.01));
    float trailing = along < 0.0 ? 1.0 : 0.0;                            // only the side facing away from the motion

    // Shards: a random share of band vertices breaks off at full strength; the rest stay put.
    float2 cell = floor(uv * max(_SmearNoiseScale, 0.001)) + _SmearSeed * 1.37;
    float rnd = JunkLiteSmearHash(cell);
    float pick = rnd < _SmearNoiseAmount ? 1.0 : 0.0;
    float length01 = lerp(0.55, 1.0, JunkLiteSmearHash(cell + 5.1));    // picked shards vary only a little: sharp, not soft

    float paint = SAMPLE_TEXTURE2D_LOD(_SmearMask, sampler_SmearMask, uv, 0).r;
    float zone = lerp(band, 1.0, saturate(_SmearMaskOnly)) * paint;

    float w = saturate(zone * trailing * pick * length01 * k);
    if (_SmearSteps >= 2.0) w = floor(w * _SmearSteps + 0.5) / _SmearSteps;   // hard bands, no ease
    weight = (half)w;

    float stretch = min(len * lengthScale, _SmearMaxLength * lengthScale) * w;
    float3 offset = -dir * stretch;

    // Edge distortion: shards flare out/in from the motion axis by a random signed amount.
    float side = JunkLiteSmearHash(cell + 17.3) * 2.0 - 1.0;
    float3 outward = perpLen > 1e-4 ? perp / perpLen : float3(0, 1, 0);
    offset += outward * side * _SmearJitter * stretch;

    return positionWS + offset;
}

float3 JunkLiteSmearOS(float3 positionOS, float2 uv, out half weight)
{
    float3 positionWS = JunkLiteSmearWS(TransformObjectToWorld(positionOS), uv, weight);
    return TransformWorldToObject(positionWS);
}

float3 JunkLiteSmearOS(float3 positionOS, float2 uv)
{
    half unusedWeight;
    return JunkLiteSmearOS(positionOS, uv, unusedWeight);
}

// Tints the tail toward _SmearTint (HDR) through the vertex colour, so Spine's lighting/emission paths stay as-is.
half4 JunkLiteSmearTint(half4 vertexColor, half weight)
{
    half t = saturate(weight * _SmearTintAmount);
    vertexColor.rgb *= lerp(half3(1, 1, 1), (half3)_SmearTint.rgb, t);
    return vertexColor;
}

#endif
