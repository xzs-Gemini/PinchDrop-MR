Shader "PinchDrop/Room Visibility"
{
    Properties
    {
        _RevealCos("Inner edge", Float) = .97
        _RevealOuterCos("Outer edge", Float) = .94
        _RevealVisibility("Street visibility", Range(0,1)) = 1
        _Centre("Card centre", Vector) = (0,0,0,1)
        _FloorY("Tracked floor height", Float) = 0
        _FloorAligned("Tracked floor available", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Overlay" }
        Pass
        {
            Cull Off ZTest Always ZWrite Off
            // Scale the premultiplied projection layer in place. The system supplies the room behind it.
            Blend Zero SrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            struct App { float4 pos:POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Vary { float4 pos:SV_POSITION; float3 ray:TEXCOORD0; float3 centreRay:TEXCOORD1; float eyeHeight:TEXCOORD2; UNITY_VERTEX_OUTPUT_STEREO };
            float _RevealCos, _RevealOuterCos, _RevealVisibility;
            float3 _Centre;
            float _FloorY, _FloorAligned;
            Vary vert(App v)
            {
                Vary o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(Vary,o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 viewRay=float3(v.pos.xy,-v.pos.z);
                o.pos=mul(UNITY_MATRIX_P,float4(viewRay,1));
                o.ray=mul((float3x3)UNITY_MATRIX_I_V,viewRay);
                o.centreRay=_Centre-_WorldSpaceCameraPos;
                o.eyeHeight=max(0,_WorldSpaceCameraPos.y-_FloorY);
                return o;
            }
            half4 frag(Vary i):SV_Target
            {
                float3 dir=normalize(i.ray);
                float reveal=smoothstep(_RevealOuterCos, _RevealCos, dot(dir,normalize(i.centreRay)));
                // Keep clear passthrough at the feet and feather the transition by distance on the floor.
                float floorDistance=i.eyeHeight*length(dir.xz)/max(.0001,-dir.y);
                float footClearance=dir.y>=0 ? 1 : smoothstep(.45,1.25,floorDistance);
                float skyward=lerp(smoothstep(-.68,-.48,dir.y),footClearance,_FloorAligned);
                return half4(0,0,0,reveal*skyward*_RevealVisibility);
            }
            ENDCG
        }
    }
}
