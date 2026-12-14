// PixelWalls (originally "FX/BWResAll_noCull", which used GrabPass; URP doesn't support GrabPass).
// Samples the URP camera Opaque Texture at the center of each screen cell instead, so everything opaque behind the
// wall shows up pixelated. CustomWalls turns the Opaque Texture on when this material is used.
Shader "CustomWalls/Pixelate"
{
    Properties
    {
        _CellSize ("Cell Count (y = cells over the eye's height)", Vector) = (64,64,0,0)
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
            float4 _CellSize;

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
                // Square cells: the cell count over the width follows the aspect ratio
                float rows = max(_CellSize.y, 1);
                float2 cells = float2(rows * _ScreenParams.x / _ScreenParams.y, rows);
                float2 cellUV = (floor(uv * cells) + 0.5) / cells;
                fixed4 col = UNITY_SAMPLE_SCREENSPACE_TEXTURE(_CameraOpaqueTexture, cellUV);
                col.a = 0;
                return col;
            }
            ENDCG
        }
    }
}
