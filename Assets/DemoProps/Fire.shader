Shader "DemoProps/Fire"
{
    Properties { _MainTex ("Fire pictures", 2D) = "black" {} _Bright ("Brightness", Float) = 1.3 _Frame ("Frame", Vector) = (0,0,0,0) }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" }
        Blend One One, Zero One
        ZWrite Off Cull Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            sampler2D _MainTex; float _Bright; float4 _Frame;
            struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
            v2f vert (appdata v)
            {
                v2f o; UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_OUTPUT(v2f, o); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex); o.uv = (v.uv + _Frame.xy) / 8; return o;
            }
            half4 frag (v2f i) : SV_Target { return half4(tex2D(_MainTex, i.uv).rgb * _Bright, 0); }
            ENDCG
        }
    }
}
