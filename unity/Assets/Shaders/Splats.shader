// Draws Gaussian splats as sorted, blended quads (mod/Runtime/SplatCloud.cs).
//
// Two kinds of quad. A flat splat (a disc on a surface) is drawn as that disc in the world: exact perspective, even with the
// camera a few centimetres away, which is where a landed drone's camera is. A rounder splat is projected to its outline on
// screen, the usual way (Kerbl et al. 2023; Zwicker et al. 2001).
//
// Two passes. The first writes only depth, for the solid middles of the splats, a little behind where they are. The second
// blends the colours. The drawing order lags behind the camera and fits one camera only; with the depth there, a wrong order
// can no longer bring up something that is hidden behind a surface. It also saves drawing what can't be seen.
Shader "CustomWorlds/Splats"
{
    SubShader
    {
        Tags { "Queue" = "Transparent-100" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        CGINCLUDE
            #pragma target 4.5
            #include "UnityCG.cginc"

            struct Splat { float3 position; uint color; uint2 rotation; uint2 scale; };
            StructuredBuffer<Splat> _Splats;
            StructuredBuffer<uint> _Order;
            uint _Count;
            float _Behind;

            struct v2f { float4 pos : SV_POSITION; half4 color : COLOR0; float2 uv : TEXCOORD0; };

            static const float EXTENT = 2.0;    // The quad reaches 2 * sqrt(2) standard deviations; exp(-4) is left there.
            static const float FLAT = 0.25;     // Thinner than this against its middle axis: a disc.

            float2 Signed16(uint v) { return float2((int)(v << 16) >> 16, (int)v >> 16) / 32767.0; }

            v2f Quad(uint vertex, uint instance, float behind)
            {
                v2f o;
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                o.pos = float4(0, 0, -2, 1);    // Outside the view: nothing is drawn.
                Splat s = _Splats[_Order[instance]];
                float2 corner = float2(vertex & 1, vertex >> 1) * 2 - 1;
                corner *= EXTENT;
                float4 q = normalize(float4(Signed16(s.rotation.x), Signed16(s.rotation.y)));
                float3 scale = float3(f16tof32(s.scale.x), f16tof32(s.scale.x >> 16), f16tof32(s.scale.y));

                float3 a[3];
                a[0] = float3(1 - 2 * (q.y * q.y + q.z * q.z), 2 * (q.x * q.y + q.w * q.z), 2 * (q.x * q.z - q.w * q.y)) * scale.x;
                a[1] = float3(2 * (q.x * q.y - q.w * q.z), 1 - 2 * (q.x * q.x + q.z * q.z), 2 * (q.y * q.z + q.w * q.x)) * scale.y;
                a[2] = float3(2 * (q.x * q.z + q.w * q.y), 2 * (q.y * q.z - q.w * q.x), 1 - 2 * (q.x * q.x + q.y * q.y)) * scale.z;

                uint thin = scale.x <= scale.y && scale.x <= scale.z ? 0 : (scale.y <= scale.z ? 1 : 2);
                uint u = thin == 0 ? 1 : 0, v = thin == 2 ? 1 : 2;
                float middle = min(scale[u], scale[v]);

                float4 clip;
                if (scale[thin] < FLAT * middle)
                {
                    float3 world = s.position + 1.41421356 * (a[u] * corner.x + a[v] * corner.y);
                    world += normalize(world - _WorldSpaceCameraPos) * behind;  // Along the view ray: the same pixel, farther away.
                    clip = mul(UNITY_MATRIX_VP, float4(world, 1));
                }
                else
                {
                    float3 view = mul(UNITY_MATRIX_V, float4(s.position, 1)).xyz;
                    clip = mul(UNITY_MATRIX_P, float4(view, 1));
                    bool visible = clip.w > 0.02;
                    view.z = min(view.z, -0.01);
                    // Pixels moved on screen per metre moved in view space, for each axis.
                    float2 focal = float2(UNITY_MATRIX_P._m00, UNITY_MATRIX_P._m11) * _ScreenParams.xy * 0.5;
                    float iz = -1 / view.z;
                    float2 m[3];
                    for (int i = 0; i < 3; i++)
                    {
                        float3 d = mul((float3x3)UNITY_MATRIX_V, a[i]);
                        m[i] = focal * iz * (d.xy + view.xy * iz * d.z);
                    }
                    float xx = m[0].x * m[0].x + m[1].x * m[1].x + m[2].x * m[2].x + 0.25;
                    float yy = m[0].y * m[0].y + m[1].y * m[1].y + m[2].y * m[2].y + 0.25;
                    float xy = m[0].x * m[0].y + m[1].x * m[1].y + m[2].x * m[2].y;
                    float mid = 0.5 * (xx + yy), radius = length(float2(0.5 * (xx - yy), xy));
                    float l1 = mid + radius, l2 = max(mid - radius, 0.1);
                    float2 e = abs(xy) < 1e-6 ? (xx >= yy ? float2(1, 0) : float2(0, 1)) : normalize(float2(xy, l1 - xx));
                    float2 pixels = min(sqrt(2 * l1), 2048) * e * corner.x + min(sqrt(2 * l2), 2048) * float2(e.y, -e.x) * corner.y;
                    clip = mul(UNITY_MATRIX_P, float4(view * (1 + behind / length(view)), 1));
                    clip.xy += pixels * 2 / _ScreenParams.xy * clip.w;
                    if (!visible) clip = o.pos;
                }
                o.pos = clip;
                o.uv = corner;
                half4 c = half4(s.color & 255, s.color >> 8 & 255, s.color >> 16 & 255, s.color >> 24) / 255.0;
                #ifndef UNITY_COLORSPACE_GAMMA
                c.rgb = GammaToLinearSpace(c.rgb);
                #endif
                o.color = c;
                return o;
            }

            v2f vertDepth(uint vertex : SV_VertexID, uint instance : SV_InstanceID) { return Quad(vertex, _Count - 1 - instance, _Behind); }  // Near ones first.
            v2f vert(uint vertex : SV_VertexID, uint instance : SV_InstanceID) { return Quad(vertex, instance, 0); }

            half Alpha(v2f i) { return exp(-dot(i.uv, i.uv)) * i.color.a; }
            half4 fragDepth(v2f i) : SV_Target { clip(Alpha(i) - 0.55); return 0; }
            half4 frag(v2f i) : SV_Target
            {
                half alpha = Alpha(i);
                clip(alpha - 1.0 / 255);
                return half4(i.color.rgb, alpha);
            }
        ENDCG

        Pass
        {
            ZWrite On
            ZTest LEqual
            Cull Off
            ColorMask 0
            CGPROGRAM
            #pragma vertex vertDepth
            #pragma fragment fragDepth
            ENDCG
        }
        Pass
        {
            ZWrite Off
            ZTest LEqual
            Cull Off
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            ENDCG
        }
    }
}
