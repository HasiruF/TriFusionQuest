Shader "DemoProps/Dungeon Surface"
{
    Properties { _MainTex ("Surface", 2D) = "white" {} _LightTex ("Torch light", 2D) = "white" {} _Bright ("Brightness", Float) = 2 }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Cull Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            sampler2D _MainTex, _LightTex; float _Bright;
            struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; float2 uv2 : TEXCOORD1; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float2 uv2 : TEXCOORD1; UNITY_VERTEX_OUTPUT_STEREO };
            v2f vert (appdata v)
            {
                v2f o; UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_OUTPUT(v2f, o); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex); o.uv = v.uv; o.uv2 = v.uv2; return o;
            }
            half4 frag (v2f i) : SV_Target { return half4(tex2D(_MainTex, i.uv).rgb * tex2D(_LightTex, i.uv2).rgb * _Bright, 1); }
            ENDCG
        }
    }
}
