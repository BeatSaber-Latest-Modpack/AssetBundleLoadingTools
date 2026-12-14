// Refraction walls ("_L05am/Refraction+" used by BetterDefault, "BeatSaber/Uber" with its grab pass on), which used GrabPass; URP doesn't support GrabPass.
// Samples the URP camera Opaque Texture through a scrolling normal map instead and adds the wall color on top,
// which is how the original looked. Property names match the original so the material values carry over.
// CustomWalls turns the Opaque Texture on when this material is used.
Shader "CustomWalls/Refraction"
{
    Properties
    {
        _Color ("Color", Color) = (1,1,1,1)
        _GrabpassNormalMap ("Normal Map", 2D) = "bump" {}
        _GrabpassTextureMovement ("Normal Map Movement", Vector) = (0,0,0,0)
        _NormalMapScale ("Normal Map Scale", Float) = 1
        _RefractionStrength ("Refraction Strength", Float) = 0.03
        _ToggleScreenspace ("Screen Space Normal Map", Float) = 0
        _MainTexture ("Texture", 2D) = "black" {}
        _TextureMovement ("Texture Movement", Vector) = (0,0,0,0)
        _MainTextureStrength ("Texture Strength", Float) = 0
        _RefrOffsetMap ("Map Holds Offsets In RG (else a normal map)", Float) = 0
        _RefrTint ("Wall Color Strength", Float) = 1
    }

    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" }

        Pass
        {
            Cull Off
            ZWrite Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            UNITY_DECLARE_SCREENSPACE_TEXTURE(_CameraOpaqueTexture);
            fixed4 _Color;
            sampler2D _GrabpassNormalMap; float4 _GrabpassNormalMap_ST;
            float4 _GrabpassTextureMovement;
            float _NormalMapScale;
            float _RefractionStrength;
            float _ToggleScreenspace;
            sampler2D _MainTexture; float4 _MainTexture_ST;
            float4 _TextureMovement;
            float _MainTextureStrength;
            float _RefrOffsetMap;
            float _RefrTint;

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
                float4 screenPos : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.screenPos = ComputeScreenPos(o.pos);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 screenUV = i.screenPos.xy / i.screenPos.w;

                float2 normalUV = _ToggleScreenspace > 0.5 ? screenUV * float2(_ScreenParams.x / _ScreenParams.y, 1) : i.uv;
                normalUV = TRANSFORM_TEX(normalUV, _GrabpassNormalMap) + _GrabpassTextureMovement.xy * _Time.y;
                float4 map = tex2D(_GrabpassNormalMap, normalUV);
                float2 offset = (_RefrOffsetMap > 0.5 ? map.rg * 2 - 1 : UnpackNormal(map).xy) * _NormalMapScale * _RefractionStrength;

                fixed3 scene = UNITY_SAMPLE_SCREENSPACE_TEXTURE(_CameraOpaqueTexture, saturate(screenUV + offset)).rgb;
                fixed3 tex = tex2D(_MainTexture, TRANSFORM_TEX(i.uv, _MainTexture) + _TextureMovement.xy * _Time.y).rgb;
                return fixed4(scene + (_Color.rgb + tex * _MainTextureStrength * _Color.rgb) * _RefrTint, 0);
            }
            ENDCG
        }
    }
}
