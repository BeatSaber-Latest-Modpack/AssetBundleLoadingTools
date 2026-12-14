// MysticalSnowWalls (originally ".HToga/Spawn Holo (Optimized)", a built-in pipeline ForwardBase surface shader that
// URP never draws). Recreates its look: a lit surface in the wall color with a dense pattern of see-through specks.
// Culling is off like the original, so the unlit back faces show through the holes as dark specks.
// The tuning properties have their own names: the wall materials carry stale values for common names like _LightDir.
Shader "CustomWalls/MysticalSnow"
{
    Properties
    {
        _Color ("Color", Color) = (1,1,1,1)
        _Tilling ("Tiling", Vector) = (55,55,0,0)
        _Speed ("Speed", Vector) = (0.25,0.3,0.35,0)
        _SnowHoleFraction ("Hole Fraction", Range(0,1)) = 0.36
        _SnowLightDir ("Light Direction", Vector) = (0,0.7071,-0.7071,0)
        _SnowLightStrength ("Light Strength", Float) = 0.58
        _SnowGlow ("Glow", Range(0,1)) = 0
    }

    SubShader
    {
        Tags { "RenderType"="TransparentCutout" "Queue"="AlphaTest" }

        Pass
        {
            Cull Off
            ZWrite On

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            fixed4 _Color;
            float4 _Tilling;
            float4 _Speed;
            float _SnowHoleFraction;
            float4 _SnowLightDir;
            float _SnowLightStrength;
            float _SnowGlow;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 worldNormal : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float hash12(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv * _Tilling.xy;
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                // Slowly drifting speck pattern
                float2 cell = floor(i.uv * 3.0 + _Time.y * _Speed.xy * 12.0);
                clip(hash12(cell) - _SnowHoleFraction);

                float ndl = saturate(dot(normalize(i.worldNormal), normalize(_SnowLightDir.xyz)));
                return fixed4(_Color.rgb * ndl * _SnowLightStrength, _SnowGlow);
            }
            ENDCG
        }
    }
}
