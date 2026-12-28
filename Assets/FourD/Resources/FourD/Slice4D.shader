Shader "FourD/Slice4D"
{
    Properties { _BaseMap("Texture", 2D) = "white" {} }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        Cull Back

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
        CBUFFER_START(UnityPerMaterial)
        float4 _BaseMap_ST;
        CBUFFER_END

        struct Attributes
        {
            float4 position : POSITION;
            float3 normal : NORMAL;
            float4 color : COLOR;
            float4 coord : TEXCOORD0; // position in 4D, or texture coordinates for models
        };
        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float3 positionWS : TEXCOORD0;
            float3 normalWS : TEXCOORD1;
            float4 coord : TEXCOORD2;
            float4 color : COLOR;
        };

        Varyings Vert(Attributes v)
        {
            Varyings o;
            o.positionWS = TransformObjectToWorld(v.position.xyz);
            o.positionCS = TransformWorldToHClip(o.positionWS);
            o.normalWS = TransformObjectToWorldNormal(v.normal) * 1;
            o.coord = v.coord;
            o.color = v.color;
            return o;
        }
        ENDHLSL

        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT

            #define RIM 0.12
            float3 Surface(Varyings i)
            {
                // Hyperspheres (alpha 0) get a two-tone pattern fixed to the ball, so you can see it roll.
                float k = i.coord.x * i.coord.z + i.coord.y * i.coord.w;
                float stripe = saturate(k / max(fwidth(k), 1e-5) + 0.5);
                float3 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.coord.xy).rgb; // white unless textured
                return i.color.rgb * tex * lerp(lerp(0.45, 1, stripe), 1, i.color.a);
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float3 n = normalize(i.normalWS);
                float3 view = normalize(GetWorldSpaceViewDir(i.positionWS));
                float3 albedo = Surface(i);
                Light sun = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                float3 ambient = lerp(float3(0.22, 0.21, 0.24), float3(0.42, 0.46, 0.54), n.y * 0.5 + 0.5);
                float3 light = ambient + sun.color * (saturate(dot(n, sun.direction)) * sun.shadowAttenuation * 0.55);
                float rim = pow(1 - saturate(dot(n, view)), 4) * RIM;
                return half4(albedo * light + rim, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Tags { "LightMode"="ShadowCaster" }
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex VertShadow
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            float3 _LightDirection;
            float4 VertShadow(Attributes v) : SV_POSITION
            {
                float3 p = TransformObjectToWorld(v.position.xyz);
                float3 n = TransformObjectToWorldNormal(v.normal);
                return ApplyShadowClamping(TransformWorldToHClip(ApplyShadowBias(p, n, _LightDirection)));
            }
            half4 Frag() : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Tags { "LightMode"="DepthOnly" }
            ColorMask R
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            float Frag(Varyings i) : SV_Target { return i.positionCS.z; }
            ENDHLSL
        }

        Pass
        {
            Tags { "LightMode"="DepthNormals" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            half4 Frag(Varyings i) : SV_Target { return half4(normalize(i.normalWS), 0); }
            ENDHLSL
        }
    }
}
