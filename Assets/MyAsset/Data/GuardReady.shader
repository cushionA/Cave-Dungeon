Shader "SisterGame/GuardReady"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            ZWrite Off
            Cull Off
            Blend SrcAlpha One
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Varyings
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };

            Varyings Vert(float3 position : POSITION, float2 uv : TEXCOORD0, half4 color : COLOR)
            {
                Varyings output;
                output.position = TransformObjectToHClip(position);
                output.uv = uv;
                output.color = color;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half radius = length(input.uv * 2 - 1);
                half edge = abs(radius - .80h);
                half rim = 1 - smoothstep(.006h, .031h, edge);
                half halo = 1 - smoothstep(0, .18h, edge);
                return half4(input.color.rgb, input.color.a * (.62h * rim + .35h * halo));
            }
            ENDHLSL
        }
    }
}
