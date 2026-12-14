// Unity built-in shader source. Copyright (c) 2016 Unity Technologies. MIT license (see license.txt)

#ifndef UNITY_STANDARD_CORE_FORWARD_INCLUDED
#define UNITY_STANDARD_CORE_FORWARD_INCLUDED

#if defined(UNITY_NO_FULL_STANDARD_SHADER)
#   define UNITY_STANDARD_SIMPLE 1
#endif

#include "UnityStandardConfig.cginc"

#include "BSStandardCore.cginc"
VertexOutputForwardBase vertBase (VertexInput v) { return vertForwardBase(v); }
// Custom Avatars: per-avatar brightness option (colour only; alpha is bloom in Beat Saber)
float _CustomAvatarsBrightness;

half4 fragBase (VertexOutputForwardBase i) : SV_Target
{
    half4 color = fragForwardBaseInternal(i);
    color.rgb *= _CustomAvatarsBrightness;
    return color;
}

#endif // UNITY_STANDARD_CORE_FORWARD_INCLUDED
