// Frosted glass (mod/Runtime/Model.cs): shows what is behind it, blurred, under a milky, shiny surface.
// It is drawn as a solid surface after all the others and the sky (which Unity draws after queue 2500), on top of a picture of them. So panes behind each other can't be drawn in the
// wrong order; the far one just doesn't show through the near one.
Shader "CustomWorlds/WorldFrosted"
{
    Properties
    {
        _Color ("Color", Color) = (1, 1, 1, 1)
        _MainTex ("Texture", 2D) = "white" {}
        [HDR] _EmissionColor ("Emission", Color) = (0, 0, 0)
        _EmissionMap ("Emission texture", 2D) = "white" {}
        [Normal] _BumpMap ("Normal map", 2D) = "bump" {}
        _BumpScale ("Normal strength", Float) = 1
        _MetallicRoughnessMap ("Roughness (green) and metallic (blue)", 2D) = "white" {}
        _OcclusionMap ("Occlusion (red)", 2D) = "white" {}
        _Metallic ("Metallic", Range(0, 1)) = 0
        _Glossiness ("Smoothness", Range(0, 1)) = 0.1
        _Cutoff ("Cutoff", Range(0, 1)) = 0.5
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
    }
    SubShader
    {
        Tags { "Queue" = "Transparent-100" "RenderType" = "Opaque" "IgnoreProjector" = "True" }
        Cull [_Cull]
        // With a name, the picture is taken once per camera and frame, not once per pane.
        GrabPass { "_CustomWorldsBehindGlass" }
        CGPROGRAM
        #pragma surface surfFrosted Finite nolightmap nodynlightmap nodirlightmap noshadow vertex:vert
        #pragma target 3.5
        #define FROSTED
        #include "WorldSurface.cginc"
        sampler2D _CustomWorldsBehindGlass;
        float _FrostedPoints;        // MapDetail.cs; 32 when nobody has set it.

        void vert(inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            o.behind = ComputeGrabScreenPos(UnityObjectToClipPos(v.vertex));
        }

        void surfFrosted(Input i, inout SurfaceOutputStandard o)
        {
            surf(i, o);
            half milky = _Color.a;
            // The blur has a fixed size on the glass, so it takes up more of the picture from close by.
            float2 at = i.behind.xy / i.behind.w;
            float2 radius = min(0.16 / max(i.behind.w, 0.3), 0.12) * float2(_ScreenParams.y / _ScreenParams.x, 1);
            // Points on a spiral, turned a little differently in each pixel: that leaves a fine grain instead of rings.
            float turn = frac(52.9829189 * frac(dot(floor(at * _ScreenParams.xy), float2(0.06711056, 0.00583715)))) * 6.2831853;
            half3 behind = 0;
            float total = 0;
            int points = _FrostedPoints > 0 ? (int)_FrostedPoints : 32;
            [loop] for (int k = 0; k < points; k++)
            {
                float r = sqrt((k + 0.5) / points), a = k * 2.3999632 + turn, w = 1 - 0.75 * r * r;
                float2 p = clamp(at + radius * r * float2(cos(a), sin(a)), 0.002, 0.998);
                behind += min(tex2Dlod(_CustomWorldsBehindGlass, float4(p, 0, 0)).rgb, 4) * w;
                total += w;
            }
            o.Emission += behind / total * (1 - milky) * lerp(1, o.Albedo / max(max(o.Albedo.r, max(o.Albedo.g, o.Albedo.b)), 0.01), 0.6);
            o.Albedo *= milky;
            o.Alpha = 1;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
