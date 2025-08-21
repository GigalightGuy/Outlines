Shader "Outlines/HullOutline"
{
    Properties
    {
        _BaseColor    ("Base Color", Color)    = (0, 0, 0, 1)
        _OutlineWidth ("Outline Width", float) = 5
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" }

        Pass
        {
            Cull   Front
            ZTest  LEqual
            ZWrite On

            HLSLPROGRAM
            #pragma vertex   vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS   : POSITION;
                float3 smoothNormal : TEXCOORD2;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            };

            float4 _BaseColor;
            float  _OutlineWidth;

            Varyings vert(Attributes v)
            {
                Varyings o;
                float4 positionCS = TransformObjectToHClip(v.positionOS.xyz);
                float3 normalCS   = TransformWorldToHClipDir(TransformObjectToWorldNormal(v.smoothNormal));
                float2 extrusion = normalize(normalCS.xy) * (2*_OutlineWidth / _ScreenParams.xy) * positionCS.w;
                positionCS.xy += extrusion;

                o.positionCS = positionCS;
                return o;
            }

            float4 frag(Varyings i) : SV_Target
            {
                return _BaseColor;
            }
            ENDHLSL
        }
    }
}
