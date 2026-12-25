// See-through surfaces of imported 3D models (mod/Runtime/Model.cs).
Shader "CustomWorlds/WorldTransparent"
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
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" }
        Cull [_Cull]
        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows alpha:fade nolightmap nodynlightmap nodirlightmap
        #pragma target 3.0
        #include "WorldSurface.cginc"
        ENDCG
    }
    FallBack "Transparent/Diffuse"
}
