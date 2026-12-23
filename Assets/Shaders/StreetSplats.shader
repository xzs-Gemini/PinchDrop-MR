Shader "PinchDrop/Street Splats"
{
    SubShader
    {
        Pass
        {
            Cull Off ZWrite Off ZTest LEqual
            Blend One OneMinusSrcAlpha

            CGPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            struct Splat { float4 centreAndRadius, color, covariance0, covariance1; };
            StructuredBuffer<Splat> _Splats;
            StructuredBuffer<uint> _VisibleOrder;
            float _StreetOpacity;

            struct App { uint vertex : SV_VertexID; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Vary
            {
                float4 pos : SV_POSITION;
                half2 gaussian : TEXCOORD0;
                nointerpolation half4 color : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Vary vert(App input)
            {
                Vary o;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_OUTPUT(Vary, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = float4(2, 2, 2, 1);
                Splat splat = _Splats[_VisibleOrder[input.vertex / 6]];
                float3 centre = UnityObjectToViewPos(splat.centreAndRadius.xyz);
                float distance = -centre.z;
                if (distance < _ProjectionParams.y) return o;
                float4 clip = mul(UNITY_MATRIX_P, float4(centre, 1));
                float4 a = splat.covariance0;
                float2 b = splat.covariance1.xy;
                float3x3 cov = float3x3(a.x, a.y, a.z, a.y, a.w, b.x, a.z, b.x, b.y);
                float3x3 modelView = (float3x3)UNITY_MATRIX_MV;
                float2 focal = float2(UNITY_MATRIX_P._m00, UNITY_MATRIX_P._m11) / distance;
                float2 slope = clamp(centre.xy / distance, -2.0, 2.0);
                float3 dx = focal.x * (modelView[0] + slope.x * modelView[2]);
                float3 dy = focal.y * (modelView[1] + slope.y * modelView[2]);
                float3 x = mul(cov, dx), y = mul(cov, dy);
                float2 pixel = 2.0 / _ScreenParams.xy;
                float xx = max(dot(dx, x), 0) + .25 * pixel.x * pixel.x;
                float xy = dot(dx, y);
                float yy = max(dot(dy, y), 0) + .25 * pixel.y * pixel.y;
                float sigmaX = sqrt(xx);
                float skewY = xy / sigmaX;
                float sigmaY = sqrt(max(yy - skewY * skewY, .05 * pixel.y * pixel.y));
                float extent = min(3.33, sqrt(max(0, 2 * log(255 * splat.color.a))));
                float2 radius = extent * float2(sigmaX, abs(skewY) + sigmaY);
                if (any(abs(clip.xy) > clip.w * (1 + radius))) return o;
                uint corner = input.vertex % 6;
                float2 signXY = float2(corner == 1 || corner == 3 || corner == 4 ? 1 : -1,
                                       corner >= 2 && corner != 3 ? 1 : -1);
                float2 g = signXY * extent;
                clip.xy += clip.w * float2(sigmaX * g.x, skewY * g.x + sigmaY * g.y);
                o.pos = clip;
                o.gaussian = g;
                o.color = splat.color;
                return o;
            }

            half4 frag(Vary i) : SV_Target
            {
                half alpha = i.color.a * exp(-.5h * dot(i.gaussian, i.gaussian));
                clip(alpha - (1.0h / 255));
                alpha *= _StreetOpacity;
                return half4(i.color.rgb * alpha, alpha);
            }
            ENDCG
        }
    }
}
