Shader "PinchDrop/Street Surface"
{
    Properties
    {
        _MainTex("Street colour", 2D) = "white" {}
        [Enum(UnityEngine.Rendering.CompareFunction)] _DepthTest("Depth test", Float) = 4
        _Grain("Snow grain", 2D) = "gray" {}
        _FrontLeftFade("Left front transition", Vector) = (0,.055,0,0)
    }
    SubShader
    {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" }
        Pass
        {
            Cull Off ZWrite On ZTest [_DepthTest]
            Blend One OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma shader_feature_local __ STREET_FRONT STREET_TREE STREET_SNOW STREET_SKY
            #pragma shader_feature_local __ STREET_SECTOR_CUT
            #include "UnityCG.cginc"
            struct App { float4 pos:POSITION; float2 uv:TEXCOORD0; fixed4 colour:COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Vary { float4 pos:SV_POSITION; float2 uv:TEXCOORD0; fixed4 colour:COLOR;
                #if defined(STREET_SECTOR_CUT)
                float3 capture:TEXCOORD1;
                #endif
                UNITY_VERTEX_OUTPUT_STEREO };
            sampler2D _MainTex;
            sampler2D _Grain;
            sampler2D _StreetSectorMask;
            float4x4 _StreetWorldToGaussian;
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
                #if defined(STREET_SECTOR_CUT)
                o.capture = mul(_StreetWorldToGaussian, mul(unity_ObjectToWorld,v.pos)).xyz;
                #endif
                return o;
            }
            fixed4 frag(Vary i):SV_Target
            {
                #if defined(STREET_SECTOR_CUT)
                    float3 dir = normalize(i.capture);
                    float2 spherical = float2(atan2(dir.x,-dir.z) / (2*UNITY_PI) + .5,
                        asin(clamp(dir.y,-1,1)) / UNITY_PI + .5);
                    float coverage = tex2D(_StreetSectorMask,spherical).r;
                    float noise = frac(52.9829189 * frac(dot(floor(i.pos.xy), float2(.06711056,.00583715))));
                    clip(noise + .001 - coverage);
                #endif
                half4 sample = tex2D(_MainTex, i.uv);
                half3 rgb = sample.rgb * i.colour.rgb;
                half alpha = 1;
                #if defined(STREET_FRONT)
                    float2 border = min(i.uv, 1-i.uv);
                    float left = (i.uv.x-_FrontLeftFade.x)/(_FrontLeftFade.y-_FrontLeftFade.x);
                    float right = (1-i.uv.x)/.055;
                    alpha = smoothstep(0, 1, min(min(left,right), border.y/.085));
                    if (_FrontLeftFade.x > 0) clip(alpha-.006);
                #elif defined(STREET_TREE)
                    clip(sample.a-.35);
                    alpha = saturate((sample.a-.35)*4);
                #elif defined(STREET_SNOW)
                    float2 metres = i.uv * float2(80,100);
                    half grain = tex2D(_Grain, metres*.8).r - .5;
                    rgb *= 1 + .5*grain;
                #elif defined(STREET_SKY)
                    // Match the photographed upper sky at its 26 degree top edge.
                    half tint = smoothstep(.20,.42,i.uv.y) * (1-.48*smoothstep(.55,1,i.uv.y));
                    rgb = lerp(rgb, half3(.248,.451,.783), tint);
                #endif
                return half4(rgb*alpha, alpha);
            }
            ENDCG
        }
    }
}
