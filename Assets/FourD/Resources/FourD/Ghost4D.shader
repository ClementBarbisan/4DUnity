Shader "FourD/Ghost4D"
{
    SubShader
    {
        Tags { "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Cull Off
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct Attributes { float4 position : POSITION; float4 color : COLOR; };
            struct Varyings { float4 position : SV_POSITION; float4 color : COLOR; };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                // Nudged towards the camera so lines lying on a surface are not hidden by it.
                float3 p = TransformObjectToWorld(v.position.xyz);
                o.position = TransformWorldToHClip(p + normalize(_WorldSpaceCameraPos - p) * 0.015);
                o.color = v.color;
                return o;
            }
            half4 Frag(Varyings i) : SV_Target { return i.color; }
            ENDHLSL
        }
    }
}
