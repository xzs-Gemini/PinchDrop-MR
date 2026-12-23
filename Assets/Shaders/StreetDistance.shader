Shader "PinchDrop/Street Distance"
{
    Properties
    {
        _MainTex("Premultiplied street capture", 2D) = "black" {}
        _BakeForward("Capture direction", Vector) = (0,0,-1,0)
    }
    SubShader
    {
        Tags { "Queue"="Geometry+10" }
        Pass
        {
            Cull Off ZWrite Off ZTest LEqual
            Blend One OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float3 _BakeForward;
            struct App { float4 pos:POSITION; float2 uv:TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Vary { float4 pos:SV_POSITION; float3 uv:TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
            Vary vert(App v)
            {
                Vary o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(Vary, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.pos);
                float depth = dot(v.pos.xyz, _BakeForward);
                o.uv = float3(v.uv * depth, depth);
                return o;
            }
            half4 frag(Vary i):SV_Target { return tex2D(_MainTex, i.uv.xy / max(i.uv.z, .001)); }
            ENDCG
        }
    }
}
