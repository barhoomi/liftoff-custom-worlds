// Finishes a floor's mirror picture: takes out points that aren't a number (Number.cginc; the game's own things are in it too), and
// puts into alpha how high above the floor each thing is, so that the picture's smaller copies have the heights smoothed.
Shader "CustomWorlds/MirrorClean"
{
    Properties { _MainTex ("Picture", 2D) = "black" {} }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.5
            #include "UnityCG.cginc"
            #include "Number.cginc"
            sampler2D _MainTex;
            sampler2D_float _MirrorDepth;
            float4x4 _MirrorBack;       // from the mirror picture to the map
            float _MirrorFloor;
            float4 frag(v2f_img i) : SV_Target
            {
                float z = tex2D(_MirrorDepth, i.uv).r;
                #if UNITY_UV_STARTS_AT_TOP
                float4 p = mul(_MirrorBack, float4(i.uv.x * 2 - 1, 1 - i.uv.y * 2, z, 1));
                #else
                float4 p = mul(_MirrorBack, float4(i.uv * 2 - 1, z * 2 - 1, 1));
                #endif
                float height = abs(p.w) < 1e-6 ? 70 : min(abs(p.y / p.w - _MirrorFloor), 70);
                return Number(float4(min(Number(float4(tex2D(_MainTex, i.uv).rgb, 1)).rgb, 1000), height));
            }
            ENDCG
        }
    }
}
