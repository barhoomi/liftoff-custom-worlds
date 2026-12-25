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

// 1 while a floor's mirror picture is drawn (FloorMirror.cs).
float _MirrorDrawing;

#ifdef GLOSSY
float _MirrorOn;
sampler2D _MirrorPicture, _MirrorDepth;
float4x4 _MirrorBack;       // from the mirror picture to the map
float4 _MirrorSize;

float2 MirrorPlace(float3 p)
{
    float4 s = ComputeScreenPos(mul(UNITY_MATRIX_VP, float4(p, 1)));
    return s.xy / max(s.w, 1e-4);
}

// How far the ray that leaves the floor goes before it meets something.
float MirrorReach(float2 uv, float3 at)
{
    float z = tex2Dlod(_MirrorDepth, float4(uv, 0, 0)).r;
    #if UNITY_UV_STARTS_AT_TOP
    float4 p = mul(_MirrorBack, float4(uv.x * 2 - 1, 1 - uv.y * 2, z, 1));
    #else
    float4 p = mul(_MirrorBack, float4(uv * 2 - 1, z * 2 - 1, 1));
    #endif
    return clamp(length(p.xyz / p.w - at), .02, 70);
}

// The room in the floor. Rays leave the surface in the directions its roughness allows, and each looks in the mirror picture for
// what stands where it ends. So things are sharp where they touch the floor, softer the higher they are, and drawn out
// towards the eye, and the bumps of the floor make a lamp ripple.
half3 Mirror(float3 at, float3 n, float a)
{
    #define RAYS 16
    float3 v = normalize(_WorldSpaceCameraPos - at);
    float away = length(_WorldSpaceCameraPos - at);
    // Without the bumps: with them, neighbouring points would find a lamp here and the ceiling behind it there, and tear its picture.
    float reach = MirrorReach(MirrorPlace(at), at);
    float3 side = normalize(cross(n, abs(n.x) < .9 ? float3(1, 0, 0) : float3(0, 0, 1))), up = cross(side, n);
    // How many of the picture's points one ray stands for.
    float wide = 2 * a * sqrt(1.0 / RAYS) * 2.2 * reach / (away + reach) * unity_CameraProjection._m11 * .5 * _MirrorSize.y;
    float level = max(0, log2(max(wide, 1e-3)));
    float3 sum = 0;
    [unroll] for (int k = 0; k < RAYS; k++)
    {
        float u = (k + .5) / RAYS * .8, turn = k * 2.39996;
        float t = a * sqrt(u / (1 - u));
        float3 h = normalize(n + (side * cos(turn) + up * sin(turn)) * t);
        float3 q = reflect(-v, h);
        float2 uv = MirrorPlace(at + float3(q.x, -abs(q.y), q.z) * reach);
        sum += tex2Dlod(_MirrorPicture, float4(saturate(uv), 0, max(0, level - log2(1 - u)))).rgb;     // The outer ones stand further apart.
    }
    float fresnel = .04 + .96 * pow(1 - saturate(dot(n, v)), 5) * (1 - a);
    return sum / RAYS * fresnel;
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
        // From far away the bumps average out in the smaller sizes of the picture, and the average gets shorter: that much rougher it looks.
        float bent = saturate(length(tex2D(_BumpMap, i.uv_MainTex).xyz * 2 - 1));
        float a = sqrt(saturate(pow(1 - o.Smoothness, 4) + 2 * (1 - bent) / max(bent, .1) * _BumpScale * _BumpScale));
        o.Emission += o.Albedo * unity_AmbientSky.rgb * o.Occlusion + Mirror(i.worldPos, normalize(WorldNormalVector(i, o.Normal)), clamp(a, .004, .5));
        o.Occlusion = 0;        // Instead of the room's reflection picture.
    }
    #else
    // A lamp is far brighter than the white a screen can show, and only a mirror that takes little of its light tells.
    float bright = max(o.Emission.r, max(o.Emission.g, o.Emission.b));
    o.Emission *= 1 + _MirrorDrawing * 14 * (bright < 1 ? bright * bright : sqrt(bright));
    #endif
}
