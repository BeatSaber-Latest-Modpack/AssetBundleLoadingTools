// BlurWalls (originally "Custom/Blur", which used GrabPass; URP doesn't support GrabPass).
// Blurs the URP camera Opaque Texture behind the wall instead. CustomWalls turns the Opaque Texture on when this
// material is used.
Shader "CustomWalls/Blur"
{
    Properties
    {
        _Factor ("Blur Radius", Float) = 5
    }

    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" }

        Pass
        {
            Cull Back
            ZWrite Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            UNITY_DECLARE_SCREENSPACE_TEXTURE(_CameraOpaqueTexture);
            float _Factor;

            struct appdata
            {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float4 screenPos : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.screenPos = ComputeScreenPos(o.pos);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 uv = i.screenPos.xy / i.screenPos.w;
                // Radius relative to the eye's height, so it looks the same at any resolution
                float2 step = _Factor * 0.0011 * float2(_ScreenParams.y / _ScreenParams.x, 1);
                fixed3 sum = 0;
                float weight = 0;
                [unroll] for (int x = -4; x <= 4; x++)
                {
                    [unroll] for (int y = -4; y <= 4; y++)
                    {
                        float w = exp(-(x * x + y * y) / 8.0);
                        sum += UNITY_SAMPLE_SCREENSPACE_TEXTURE(_CameraOpaqueTexture, saturate(uv + float2(x, y) * step)).rgb * w;
                        weight += w;
                    }
                }
                return fixed4(sum / weight, 0);
            }
            ENDCG
        }
    }
}
