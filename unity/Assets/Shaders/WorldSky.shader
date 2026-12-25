// The sky of a map (mod/Runtime/WorldSky.cs): a picture of all directions, infinitely far away, drawn behind everything like the
// skies of the game's own levels.
Shader "CustomWorlds/WorldSky"
{
    Properties
    {
        [NoScaleOffset] _MainTex ("All directions, left to right clockwise from +Z, HDR", 2D) = "black" {}
        _Lowest ("Lowest direction in the picture, degrees", Float) = -90
        _Turn ("Turned clockwise, degrees", Float) = 0
        _Strength ("Strength", Float) = 1
    }
    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" }
        Cull Off
        ZWrite Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float _Lowest, _Turn, _Strength;

            struct v2f { float4 position : SV_POSITION; float3 towards : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };

            v2f vert(appdata_base v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.position = UnityObjectToClipPos(v.vertex);
                o.towards = v.vertex.xyz;
                return o;
            }

            half4 frag(v2f i) : SV_Target
            {
                float3 d = normalize(i.towards);
                float up = degrees(asin(clamp(d.y, -1, 1)));
                // The picture has no smaller copies, so the jump of atan2 at the back leaves no seam.
                float2 at = float2(degrees(atan2(d.x, d.z)) - _Turn, (max(up, _Lowest) - _Lowest) / (90 - _Lowest));
                at.x = frac(at.x / 360);
                // A grain finer than a screen's steps of brightness, or a dark sky would show them as rings.
                float grain = frac(52.9829189 * frac(dot(i.position.xy, float2(0.06711056, 0.00583715)))) - 0.5;
                half3 light = LinearToGammaSpace(tex2Dlod(_MainTex, float4(at, 0, 0)).rgb * _Strength);
                return half4(GammaToLinearSpace(max(light + grain / 255, 0)), 1);
            }
            ENDCG
        }
    }
}
