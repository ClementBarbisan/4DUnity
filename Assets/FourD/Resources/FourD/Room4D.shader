Shader "FourD/Room4D"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        Cull Front

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

        struct Attributes
        {
            float4 position : POSITION;
            float3 normal : NORMAL;
            float4 color : COLOR;
            float4 coord : TEXCOORD0; // position in 4D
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
            o.normalWS = TransformObjectToWorldNormal(v.normal) * -1;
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

            #define RIM 0
            // One-unit grid along each of the four axes. An axis that does not vary here draws no lines.
            float4 Grid(float4 p)
            {
                float4 w = fwidth(p);
                float4 d = abs(frac(p - 0.5) - 0.5);
                float4 lines = saturate(1.5 - d / max(w, 1e-7));
                return lines * smoothstep(2e-6, 2e-5, w) * saturate(1.2 - w * 3);
            }

            float3 Surface(Varyings i)
            {
                // Orange towards +W, blue towards -W: the colour tells you where you are on the 4th axis.
                float w = i.coord.w / 5;
                float3 base = lerp(float3(0.40, 0.41, 0.44), w > 0 ? float3(0.62, 0.38, 0.22) : float3(0.20, 0.36, 0.62), saturate(abs(w)));
                float4 grid = Grid(i.coord);
                base = lerp(base, float3(0.75, 0.77, 0.8), max(grid.x, max(grid.y, grid.z)) * 0.45);
                return lerp(base, float3(1, 0.35, 0.85), grid.w * 0.9);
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
