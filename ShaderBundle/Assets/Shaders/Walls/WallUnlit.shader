// Plain textured, unlit wall. Used for PlainWalls (originally "Particles/Standard Unlit") and as the fallback for
// custom wall shaders that have no pass URP can draw (built-in pipeline ForwardBase/Always/GrabPass passes).
// The pass has no LightMode tag, so URP draws it as SRPDefaultUnlit.
Shader "CustomWalls/Unlit"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _Color ("Color", Color) = (1,1,1,1)
        _Opacity ("Opacity", Range(0,1)) = 1
        _Premultiply ("Premultiply Alpha", Float) = 0
        _Opaque ("Opaque (alpha output is Glow)", Float) = 1
        _Glow ("Glow", Range(0,1)) = 0
        _UnlitEmission ("Use Emission", Float) = 0
        _EmissionMap ("Emission", 2D) = "white" {}
        _EmissionColor ("Emission Color", Color) = (0,0,0,1)
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Src Blend", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Dst Blend", Float) = 0
        _ZWrite ("ZWrite", Float) = 1
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }

        Pass
        {
            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]
            Cull [_Cull]

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            sampler2D _MainTex; float4 _MainTex_ST;
            fixed4 _Color;
            float _Opacity;
            float _Premultiply;
            float _Opaque;
            float _Glow;
            float _UnlitEmission;
            sampler2D _EmissionMap;
            fixed4 _EmissionColor;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                fixed4 col = tex2D(_MainTex, i.uv) * _Color;
                col.a *= _Opacity;
                if (_UnlitEmission > 0.5) col.rgb += tex2D(_EmissionMap, i.uv).rgb * _EmissionColor.rgb;
                col.rgb *= lerp(1, col.a, _Premultiply);
                if (_Opaque > 0.5) col.a = _Glow;
                return col;
            }
            ENDCG
        }
    }
}
