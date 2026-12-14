// "Shader Forge/pcRecreatedWallShader" (Curved_Walls) and "...Shader2" (Reverse_Ghost_Walls), recreations of the old
// PC wall: a faint see-through tint on both faces, optional solid edges and animated electricity lines. The original's passes were built-in pipeline only (ForwardBase), so URP
// never drew it. Property names match the original so the material values carry over.
Shader "CustomWalls/Electric"
{
    Properties
    {
        _Color ("Color", Color) = (1,1,1,1)
        _Noise ("Noise", 2D) = "gray" {}
        _Uspeed ("U Speed", Float) = 0.2
        _Vspeed ("V Speed", Float) = 0.2
        _U2speed ("U2 Speed", Float) = -0.2
        _V2speed ("V2 Speed", Float) = 0.05
        _U3speed ("U3 Speed", Float) = 0.15
        _V3speed ("V3 Speed", Float) = 0.15
        _Strength ("Electricity Strength", Float) = 1
        _MinimumVisibility ("Opacity Per Face", Range(0,1)) = 0.1
        _ElecBrightness ("Brightness", Float) = 2
        _ElecEdge ("Edges", Float) = 1
        _ElecBoltWhite ("Bolt Whiteness", Range(0,1)) = 0.6
        _ElecBoltWidth ("Bolt Width (pixels)", Float) = 3
        _ElecEdgeWidth ("Edge Width (pixels)", Float) = 1.5
        _ElecNoiseScale ("Noise World Scale", Float) = 0.35
    }

    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" }

        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            fixed4 _Color;
            sampler2D _Noise;
            float _Uspeed, _Vspeed, _U2speed, _V2speed, _U3speed, _V3speed;
            float _Strength;
            float _MinimumVisibility;
            float _ElecBrightness;
            float _ElecEdge;
            float _ElecBoltWhite;
            float _ElecBoltWidth;
            float _ElecEdgeWidth;
            float _ElecNoiseScale;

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
                float3 worldPos : TEXCOORD1;
                float3 worldNormal : TEXCOORD2;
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
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                // Thin solid outline along the face edges, constant width on screen
                float2 edgeDist = min(i.uv, 1 - i.uv) / max(fwidth(i.uv), 1e-5);
                float edge = (1 - saturate(min(edgeDist.x, edgeDist.y) - _ElecEdgeWidth)) * _ElecEdge;

                // Two scrolling noise layers over the face, in world space so long walls don't stretch it.
                // Thin bolts run where they're equal, and a third, slower layer keeps them to a few patches
                float3 n = abs(normalize(i.worldNormal));
                float2 p = (n.x > n.y && n.x > n.z ? i.worldPos.zy : n.y > n.z ? i.worldPos.xz : i.worldPos.xy) * _ElecNoiseScale;
                float d = tex2D(_Noise, p + _Time.y * float2(_Uspeed, _Vspeed)).r
                        - tex2D(_Noise, p * 1.3 + _Time.y * float2(_U2speed, _V2speed)).r;
                float bolt = saturate(1 - abs(d) / max(fwidth(d) * _ElecBoltWidth, 1e-4));
                float patches = smoothstep(0.5, 0.65, tex2D(_Noise, p * 0.35 + _Time.y * float2(_U3speed, _V3speed)).r);
                float spark = bolt * patches * _Strength;

                float alpha = saturate(_MinimumVisibility + edge + spark);
                fixed3 color = lerp(_Color.rgb * _ElecBrightness, fixed3(1, 1, 1), spark * _ElecBoltWhite);
                return fixed4(color, alpha * _Color.a);
            }
            ENDCG
        }
    }
}
