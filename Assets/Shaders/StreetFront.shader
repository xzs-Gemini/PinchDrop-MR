Shader "PinchDrop/Street Front"
{
    Properties
    {
        _MainTex("Street colour", 2D) = "white" {}
        [Enum(UnityEngine.Rendering.CompareFunction)] _DepthTest("Depth test", Float) = 4
        _Grain("Snow grain", 2D) = "gray" {}
        _FrontLeftFade("Left front transition", Vector) = (.105,.143,0,0)
    }
    SubShader
    {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" }
        CGINCLUDE
        #pragma multi_compile_instancing
        #include "UnityCG.cginc"
        struct App { float4 pos:POSITION; float2 uv:TEXCOORD0; fixed4 colour:COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
        struct Vary { float4 pos:SV_POSITION; float2 uv:TEXCOORD0; fixed4 colour:COLOR; UNITY_VERTEX_OUTPUT_STEREO };
        sampler2D _MainTex;
        float4 _FrontLeftFade;

        Vary vert(App v)
        {
            Vary o;
            UNITY_SETUP_INSTANCE_ID(v);
            UNITY_INITIALIZE_OUTPUT(Vary,o);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
            o.pos = UnityObjectToClipPos(v.pos);
            o.uv = v.uv;
            o.colour = v.colour;
            return o;
        }

        half FrontAlpha(float2 uv, out float sideFade)
        {
            float2 border = min(uv, 1-uv);
            float left = (uv.x-_FrontLeftFade.x)/(_FrontLeftFade.y-_FrontLeftFade.x);
            float right = (1-uv.x)/.055;
            sideFade = min(left, right);
            return smoothstep(0, 1, min(sideFade, border.y/.085));
        }
        ENDCG

        // Write depth only inside the opaque horizontal core so side 3DGS sectors
        // are not depth-culled behind Front's left/right fade bands.
        Pass
        {
            Cull Off ColorMask 0 ZWrite On ZTest [_DepthTest]
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragDepth
            fixed4 fragDepth(Vary i):SV_Target
            {
                float sideFade;
                half alpha = FrontAlpha(i.uv, sideFade);
                clip(sideFade - .96);
                clip(alpha - .006);
                return 0;
            }
            ENDCG
        }

        Pass
        {
            Cull Off ZWrite Off ZTest [_DepthTest]
            Blend One OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragColor
            fixed4 fragColor(Vary i):SV_Target
            {
                float sideFade;
                half alpha = FrontAlpha(i.uv, sideFade);
                if (_FrontLeftFade.x > 0) clip(alpha - .006);
                half3 rgb = tex2D(_MainTex, i.uv).rgb * i.colour.rgb;
                return half4(rgb * alpha, alpha);
            }
            ENDCG
        }
    }
}
