// Shared by the World shaders: a glTF material's textures and factors. Normal, metallic-roughness and occlusion maps are
// plain linear pictures, as they come out of a .glb, not Unity's packed ones.
sampler2D _MainTex, _EmissionMap, _BumpMap, _MetallicRoughnessMap, _OcclusionMap;
half4 _Color;
half3 _EmissionColor;
half _Metallic, _Glossiness, _Cutoff, _BumpScale;
struct Input
{
    float2 uv_MainTex; float4 color : COLOR; float facing : VFACE;
    #ifdef FROSTED
    float4 behind;
    #endif
    #ifdef GLOSSY
    float3 worldPos; float3 worldNormal; INTERNAL_DATA
    #endif
};

#include "Number.cginc"

// 1 while a floor's mirror picture is drawn (FloorMirror.cs).
float _MirrorDrawing;

#ifdef GLOSSY
float _MirrorOn;
float _MirrorRays;                // MapDetail.cs; 32 when nobody has set it. With 16 not softened, a lamp showed as many copies of itself, with edges.
// Chosen by eye in flight with the game's own screen effects (tools/test-world.sh, "flight" with EFFECTS=1), not in still pictures:
// how many sizes smaller the bump picture is read for bending the mirror, how much the rest softens it, how far it bends, from
// which brightness on lamps are held back and how fast, how many sizes smaller the mirror picture is read, and how many the heights in it.
static const float RippleSize = 5, RippleBlur = .2, RippleBend = .6, Knee = .5, Soft = .3, Blur = 1.5, HeightBlur = 3;
sampler2D _MirrorPicture;        // its alpha is the height above the floor
float4 _MirrorSize;

float2 MirrorPlace(float3 p)
{
    float4 s = ComputeScreenPos(mul(UNITY_MATRIX_VP, float4(p, 1)));
    return s.xy / max(s.w, 1e-4);
}

// How far the ray that leaves the floor goes before it meets something, from the heights in the mirror picture (MirrorClean.shader).
// They are smoothed over a patch: with the height of a single point, the edge of every beam under a ceiling would cut a line through
// the glow of the lamps, which moves as one flies.
float MirrorReach(float2 uv, float3 at, float away)
{
    float2 step = exp2(HeightBlur) / _MirrorSize.xy;
    float height = 0, total = 0;
    [unroll] for (int k = 0; k < 9; k++)
    {
        float2 o = float2(k % 3 - 1, k / 3 - 1);
        float w = (2 - abs(o.x)) * (2 - abs(o.y));
        height += tex2Dlod(_MirrorPicture, float4(saturate(uv + o * step), 0, HeightBlur)).a * w;
        total += w;
    }
    return clamp(height / total * away / max(_WorldSpaceCameraPos.y - at.y, .01), .02, 70);
}

// The room in the floor. Rays leave the surface in the directions its roughness allows, and each looks in the mirror picture for
// what stands where it ends. So things are sharp where they touch the floor, softer the higher they are, and drawn out
// towards the eye, and the bumps of the floor make a lamp ripple.
half3 Mirror(float3 at, float3 n, float a)
{
    int rays = _MirrorRays > 0 ? (int)_MirrorRays : 32;
    float3 v = normalize(_WorldSpaceCameraPos - at);
    float away = length(_WorldSpaceCameraPos - at);
    // Without the bumps: with them, neighbouring points would find a lamp here and the ceiling behind it there, and tear its picture.
    float reach = MirrorReach(MirrorPlace(at), at, away);
    float3 side = normalize(cross(n, abs(n.x) < .9 ? float3(1, 0, 0) : float3(0, 0, 1))), up = cross(side, n);
    // How many of the picture's points one ray stands for.
    float wide = 2 * a * sqrt(1.0 / rays) * 2.2 * reach / (away + reach) * unity_CameraProjection._m11 * .5 * _MirrorSize.y;
    float level = max(0, log2(max(wide, 1e-3)) + Blur);
    float3 sum = 0;
    [loop] for (int k = 0; k < rays; k++)
    {
        float u = (k + .5) / rays * .8, turn = k * 2.39996;
        float t = a * sqrt(u / (1 - u));
        float3 h = normalize(n + (side * cos(turn) + up * sin(turn)) * t);
        float3 q = reflect(-v, h);
        float2 uv = MirrorPlace(at + float3(q.x, -abs(q.y), q.z) * reach);
        sum += tex2Dlod(_MirrorPicture, float4(saturate(uv), 0, max(0, level - log2(1 - u)))).rgb;     // The outer ones stand further apart.
    }
    float fresnel = .04 + .96 * pow(1 - saturate(dot(n, v)), 5) * (1 - a);
    // Bright lamps end softly instead of as flat white patches.
    float3 seen = sum / rays * fresnel;
    float most = max(seen.r, max(seen.g, seen.b));
    return seen * (most > Knee ? (Knee + (1 - Knee) * (1 - exp((Knee - most) / (1 - Knee) * Soft))) / most : 1);
}
#endif

void surf(Input i, inout SurfaceOutputStandard o)
{
    half4 c = tex2D(_MainTex, i.uv_MainTex) * _Color * i.color;
    #ifdef CUTOUT
    clip(c.a - _Cutoff);
    #endif
    o.Albedo = c.rgb;
    o.Alpha = c.a;
    half3 n = tex2D(_BumpMap, i.uv_MainTex).xyz * 2 - 1;
    n.xy *= _BumpScale;
    n.z *= i.facing < 0 ? -1 : 1;
    o.Normal = normalize(n);
    o.Emission = tex2D(_EmissionMap, i.uv_MainTex).rgb * _EmissionColor;
    half4 mr = tex2D(_MetallicRoughnessMap, i.uv_MainTex);
    o.Metallic = _Metallic * mr.b;
    o.Smoothness = 1 - (1 - _Glossiness) * mr.g;
    o.Occlusion = tex2D(_OcclusionMap, i.uv_MainTex).r;
    #ifdef GLOSSY
    [branch] if (_MirrorOn > .5)
    {
        // Only the wide ripples bend the mirror picture. The fine ones would tear a lamp into flecks that jump with every frame, and the
        // game's bloom makes flashes of those; they make the picture softer instead.
        half3 wide = tex2Dbias(_BumpMap, float4(i.uv_MainTex, 0, RippleSize)).xyz * 2 - 1;
        half bent = saturate(length(wide));
        float a = sqrt(saturate(pow(1 - o.Smoothness, 4) + RippleBlur * 2 * (1 - bent) / max(bent, .1) * _BumpScale * _BumpScale));
        wide.xy *= _BumpScale * RippleBend;
        o.Emission += o.Albedo * unity_AmbientSky.rgb * o.Occlusion + Mirror(i.worldPos, normalize(WorldNormalVector(i, normalize(wide))), clamp(a, .004, .5));
        o.Occlusion = 0;        // Instead of the room's reflection picture.
    }
    #else
    // A lamp is far brighter than the white a screen can show, and only a mirror that takes little of its light tells.
    float bright = max(o.Emission.r, max(o.Emission.g, o.Emission.b));
    o.Emission *= 1 + _MirrorDrawing * 7 * (bright < 1 ? bright * bright : sqrt(bright));
    #endif
    o.Emission = Number(float4(o.Emission, 1)).rgb;
}
