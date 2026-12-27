// A point that isn't a number, or is endless, becomes a black square many times its size once the picture is made smaller: in the
// floor's mirror picture and in the game's bloom. So such a point is drawn black. The bits are looked at, because compilers may take
// for granted that x == x.
#ifndef CUSTOM_WORLDS_NUMBER
#define CUSTOM_WORLDS_NUMBER
float4 Number(float4 c)
{
    #ifdef SHADER_TARGET_SURFACE_ANALYSIS
    return c;
    #else
    return any((asuint(c) & 0x7f800000) == 0x7f800000) ? 0 : c;
    #endif
}
// Unity's Standard lighting, checked. Not as "finalcolor:", which switches Unity's fog off. Light a surface gives itself is added
// afterwards, so surf checks that.
#include "UnityPBSLighting.cginc"
half4 LightingFinite(SurfaceOutputStandard s, half3 viewDir, UnityGI gi) { return Number(LightingStandard(s, viewDir, gi)); }
void LightingFinite_GI(SurfaceOutputStandard s, UnityGIInput data, inout UnityGI gi) { LightingStandard_GI(s, data, gi); }
#endif
