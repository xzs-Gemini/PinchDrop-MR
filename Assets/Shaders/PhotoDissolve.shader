Shader "PinchDrop/Photo Dissolve"
{
    Properties { _MainTex("Photo", 2D) = "white" {} _Dissolve("Dissolve", Range(0,1)) = 0 }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        Cull Off ZWrite Off ZTest Always
        Blend One OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            struct App { float4 pos:POSITION; float2 uv:TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Vary { float4 pos:SV_POSITION; float2 uv:TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
            sampler2D _MainTex;
            float _Dissolve;
            Vary vert(App v)
            {
                Vary o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(Vary,o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos=UnityObjectToClipPos(v.pos);
                o.uv=v.uv;
                return o;
            }
            fixed4 frag(Vary i):SV_Target
            {
                float2 cell=floor(i.uv*float2(150,112));
                float noise=frac(52.9829189*frac(dot(cell,float2(.06711056,.00583715))));
                float edge=saturate(length((i.uv-.5)*1.4));
                float order=.52*noise+.48*edge;
                float alpha=1-smoothstep(order-.035,order+.035,lerp(-.05,1.05,_Dissolve));
                clip(alpha-.003);
                return fixed4(tex2D(_MainTex,i.uv).rgb*alpha, alpha);
            }
            ENDCG
        }
    }
}
