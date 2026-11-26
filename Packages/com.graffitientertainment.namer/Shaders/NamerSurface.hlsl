#ifndef GRAFFITI_ENTERTAINMENT_NAMER_SURFACE_INCLUDED
#define GRAFFITI_ENTERTAINMENT_NAMER_SURFACE_INCLUDED

// NAMER runtime decode + surface assembly.
//
// Hand-port of GraffitiEntertainment.Namer.Core.NamerFormat (plan 01-01) and the
// BlenderNamerPlugin reference (namer_core.py). The packed surface texture is
// LINEAR data (ENCD-04): R/G are octahedral normal coordinates, B is AO, A is the
// packed alpha byte (bit 7 = metallic, bit 6 = emissive, bits 0-5 = roughness).
//
// Reuses URP ShaderLibrary lighting (UniversalFragmentPBR) and TBN helpers; only
// owns the NAMER decode and the SurfaceData assembly.

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

// ------------------------------------------------------------------
// NAMER material properties (SRP-batcher compatible: one CBUFFER).
// Do not ifdef properties here — the SRP batcher needs a stable layout.
// ------------------------------------------------------------------
CBUFFER_START(UnityPerMaterial)
    float4 _SurfaceMap_ST;
    float4 _BaseResidualMap_ST;
    half4  _BaseColor;
    half4  _EmissionColor;
    half   _OcclusionStrength;
    half   _AoUnmultiplyStrength;
    half   _RoughnessBias;
    half   _Cutoff;
    half   _Surface;
    half   _DbgEnableResidual;
    half   _DbgEnableRoughness;
    half   _DbgEnableAO;
    half   _DbgEnableMetallic;
    half   _DbgEnableEmissive;
    half   _DbgEnableVertexColor;
    half   _DbgEnableNormal;
    half   _DbgRoughnessNeutral;
    // 05.1 D-04 in-shader post-preview uniforms (ForwardLit compose only). All
    // five are written as ONE full unconditional table by the processor window
    // (ApplyPostLook — the ApplyDebugGates Metal silent-skip discipline),
    // including the neutral/inactive case. _PostEnable defaults to 0 so
    // shipped runtime materials decode byte-identically; the rest default to
    // identity (LMS (1,1,1), z = 1, s = 1, EV = 0). Consumed by
    // NamerPostPreview.hlsl's ApplyNamerPostPreview.
    half    _PostEnable;
    float3  _PostLmsCoeffs;
    half    _PostExposureEv;
    half    _PostContrastZ;
    half    _PostSaturationS;
CBUFFER_END

// _SurfaceMap:  LINEAR (non-sRGB) R8G8B8A8_UNorm packed surface texture.
// _BaseResidualMap: sRGB base/residual color (residual == base in Phase 1).
// _RoughnessOffsetMap: D-06 optional roughness-offset input ("black" {} default => .r == 0
// => neutral/byte-identical decode when unbound). Additive, sampled in InitializeNamerSurfaceData.
TEXTURE2D(_SurfaceMap);        SAMPLER(sampler_SurfaceMap);
TEXTURE2D(_BaseResidualMap);   SAMPLER(sampler_BaseResidualMap);
TEXTURE2D(_RoughnessOffsetMap); SAMPLER(sampler_RoughnessOffsetMap);
// _PostCurveTex: 05.1 window-built 128x1 RGBA float curve strip — .r/.g/.b are
// the fitted R/G/B channel curves, .a the master curve (linear filter, clamp
// wrap; the LinearClamp sampling URP's LUT-builder EvaluateCurve uses).
// Sampled by ApplyNamerPostPreview in the ForwardLit pass only.
TEXTURE2D(_PostCurveTex);      SAMPLER(sampler_PostCurveTex);

// ------------------------------------------------------------------
// NAMER octahedral decode — mirrors NamerFormat.OctahedralDecode EXACTLY.
// Full quadratic inverse of the barycentric encode: recovers the unit tangent
// normal and un-flips the DirectX green channel (n.y = 1 - p.y * S).
// ------------------------------------------------------------------
float3 NamerOctahedralDecode(float2 oct)
{
    float2 pxy = oct * 2.0 - 1.0;
    float  pz  = 1.0 - pxy.x - pxy.y;
    float3 p   = float3(pxy.x, pxy.y, pz);
    float dotP = dot(p, p);
    float disc = max(1.0 - 2.0 * dotP, 0.0);
    float S    = (1.0 + sqrt(disc)) / max(dotP, 1e-6);
    float3 n;
    n.x = p.x * S - 1.0;
    n.y = 1.0 - p.y * S;
    n.z = p.z * S - 1.0;
    return normalize(n);
}

// Recover the packed alpha byte from a UNorm [0,1] alpha channel value.
uint NAMER_SAMPLE_ALPHA_BYTE(float4 surface)
{
    return (uint)(surface.a * 255.0 + 0.5);
}

// Decode all five packed values from one linear packed surface texel.
void NAMER_DECODE_SURFACE(float4 surface, out bool metallic, out bool emissive,
                          out float roughness, out float smoothness,
                          out float3 normalTS, out float ao)
{
    uint a = NAMER_SAMPLE_ALPHA_BYTE(surface);
    metallic   = (a & 0x80u) != 0;
    emissive   = (a & 0x40u) != 0;
    roughness  = (float)(a & 0x3Fu) / 63.0;
    smoothness = 1.0 - roughness;   // NAMER stores ROUGHNESS, not smoothness.
    normalTS   = NamerOctahedralDecode(surface.rg);
    ao         = surface.b * _OcclusionStrength;
}

// Assemble the URP SurfaceData from NAMER textures + per-vertex color.
// SHDR-02 / D-05: albedo = baseResidual.rgb * vertexColor.rgb (residual == base in Phase 1).
void InitializeNamerSurfaceData(float2 uv, float4 vertexColor, out SurfaceData surfaceData)
{
    float4 surface      = SAMPLE_TEXTURE2D(_SurfaceMap, sampler_SurfaceMap, uv);
    float4 baseResidual = SAMPLE_TEXTURE2D(_BaseResidualMap, sampler_BaseResidualMap, uv);
    // DIP-02 residual gate: 1.0 keeps the sampled color (byte-identical), 0 neutralizes
    // to white. Alpha is preserved for AlphaDiscard (.a) below.
    baseResidual.rgb = lerp(half3(1.0, 1.0, 1.0), baseResidual.rgb, _DbgEnableResidual);

    bool metallic;
    bool emissive;
    float roughness;
    float smoothness;
    float ao;
    float3 normalTS;
    NAMER_DECODE_SURFACE(surface, metallic, emissive, roughness, smoothness, normalTS, ao);
    // DIP-02 normal gate: 1.0 keeps the decoded tangent-space normal, 0 neutralizes to
    // the flat normal (0,0,1) — a shader-only flat-normal bisect.
    normalTS = lerp(half3(0.0h, 0.0h, 1.0h), normalTS, _DbgEnableNormal);
    // DIP-02 AO gate: 1.0 keeps the decoded AO, 0 neutralizes to 1.0 (white/no AO).
    // The gate is applied FIRST so both AO consumers below ride it: the ambient
    // occlusion term (surfaceData.occlusion) and the albedo re-multiply.
    ao = lerp(1.0, ao, _DbgEnableAO);

    // D-06: additive roughness offset, neutral-when-unset ("black" {} default => .r == 0 =>
    // roughness unchanged => byte-identical decode). Applied here (not inside
    // NAMER_DECODE_SURFACE) so the shared macro's signature is unchanged and the Meta-pass
    // call site (which only reads emissive) is untouched.
    // The scalar bias composes additively with the per-pixel offset inside the SAME
    // saturate (both are additive perturbations of the decoded roughness; one clamp
    // point avoids double-saturate ordering artifacts). Its default 0 is the additive
    // identity => byte-identical decode. It lands BEFORE the _DbgEnableRoughness gate
    // so the debug bisect compares neutral vs. effective (biased) roughness.
    roughness = saturate(roughness + SAMPLE_TEXTURE2D(_RoughnessOffsetMap, sampler_RoughnessOffsetMap, uv).r + _RoughnessBias);
    // DIP-02 roughness gate: 1.0 keeps the decoded roughness, 0 neutralizes to
    // _DbgRoughnessNeutral. The existing smoothness recompute on the next line follows.
    roughness = lerp(_DbgRoughnessNeutral, roughness, _DbgEnableRoughness);
    smoothness = 1.0 - roughness;

    half alpha = baseResidual.a * _BaseColor.a;
    alpha = AlphaDiscard(alpha, _Cutoff);

    // DIP-02 vertex-color gate: 1.0 keeps the fitted vertex colors, 0 neutralizes to
    // white so albedo shows the sampled base/residual term alone.
    vertexColor.rgb = lerp(half3(1.0, 1.0, 1.0), vertexColor.rgb, _DbgEnableVertexColor);

    // AO round-trip (ao-unmultiply-roundtrip, contract C): the pack stage divided the
    // saved albedo by lerp(1, max(ao, floor), _AoUnmultiplyStrength) (NAMERPack.compute
    // CSNormalize), so the decode re-multiplies the SAME GATED occlusion back into the
    // albedo — inverting the divide under any lighting. Gate off (ao == 1) neutralizes
    // this factor (lerp(1, 1, s) == 1), leaving the packed base unchanged. The property
    // defaults to 0, so legacy materials generated before the strength was persisted
    // decode byte-identically to the pre-fix shader.
    half aoUnmultiply = lerp(1.0, ao, _AoUnmultiplyStrength);

    surfaceData.albedo = baseResidual.rgb * _BaseColor.rgb * vertexColor.rgb * aoUnmultiply;
    surfaceData.albedo = AlphaModulate(surfaceData.albedo, alpha);

    surfaceData.metallic   = (metallic ? 1.0 : 0.0) * _DbgEnableMetallic;
    surfaceData.specular   = half3(0.0, 0.0, 0.0);
    surfaceData.smoothness = smoothness;
    surfaceData.normalTS   = normalTS;
    surfaceData.occlusion  = ao;
#ifdef _EMISSION
    surfaceData.emission   = _EmissionColor.rgb * (emissive ? 1.0 : 0.0) * _DbgEnableEmissive;
#else
    surfaceData.emission   = half3(0.0, 0.0, 0.0);
#endif
    surfaceData.alpha              = alpha;
    surfaceData.clearCoatMask      = half(0.0);
    surfaceData.clearCoatSmoothness = half(0.0);
}

#endif // GRAFFITI_ENTERTAINMENT_NAMER_SURFACE_INCLUDED
