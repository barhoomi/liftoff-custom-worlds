// Solid surfaces without pictures, of many colours in one mesh (mod/Runtime/MergedParts.cs): the vertex colour is the finished
// colour, and the place in the picture, which there is no use for, says how metallic and how smooth. Looks as WorldOpaque does.
Shader "CustomWorlds/WorldFlat"
{
    Properties
    {
        _MainTex ("Unused", 2D) = "white" {}
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
    }
    SubShader
    {
        Tags { "Queue" = "Geometry" "RenderType" = "Opaque" }
        Cull [_Cull]
        CGPROGRAM
        #pragma surface surf Finite fullforwardshadows addshadow nolightmap nodynlightmap nodirlightmap
        #pragma target 3.5
        sampler2D _MainTex;
        struct Input { float2 uv_MainTex; float4 color : COLOR; float facing : VFACE; };
        #include "Number.cginc"
        void surf(Input i, inout SurfaceOutputStandard o)
        {
            o.Albedo = i.color.rgb;
            o.Metallic = i.uv_MainTex.x;
            o.Smoothness = i.uv_MainTex.y;
            o.Normal = float3(0, 0, i.facing < 0 ? -1 : 1);
        }
        ENDCG
    }
    FallBack "Diffuse"
}
