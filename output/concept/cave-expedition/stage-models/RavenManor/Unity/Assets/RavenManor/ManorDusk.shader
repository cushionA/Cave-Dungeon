Shader "SisterGame/Manor Dusk"
{
    SubShader
    {
        Tags {"Queue"="Background" "RenderPipeline"="UniversalPipeline"}
        Pass
        {
            Tags {"LightMode"="SRPDefaultUnlit"}
            Cull Off ZWrite Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct Varyings { float4 clip:SV_POSITION; float3 world:TEXCOORD0; };
            Varyings Vert(float4 v:POSITION)
            {
                Varyings o;
                o.world=TransformObjectToWorld(v.xyz);
                o.clip=TransformWorldToHClip(o.world);
                return o;
            }
            float hash(float2 p)
            {
                float3 v=frac(p.xyx*float3(.1031,.103,.0973));
                v+=dot(v,v.yzx+33.33);
                return frac((v.x+v.y)*v.z);
            }
            float noise(float2 p)
            {
                float2 j=floor(p),f=frac(p);
                f=f*f*(3-2*f);
                return lerp(lerp(hash(j),hash(j+float2(1,0)),f.x),lerp(hash(j+float2(0,1)),hash(j+1),f.x),f.y);
            }
            float4 Frag(Varyings f):SV_Target
            {
                float3 ray=normalize(f.world-_WorldSpaceCameraPos);
                float2 uv=float2(ray.x*1.27+ray.z*.28-.28,asin(clamp(ray.y,-1,1)));
                float3 color=lerp(float3(.545,.242,.188),float3(.091,.169,.32),smoothstep(-.075,.27,ray.y));
                color=lerp(color,float3(.007,.014,.069),smoothstep(.21,.83,ray.y));
                float2 sky=uv*float2(2.74,10.7);
                float cloud=.65*noise(sky)+.23*noise(sky*2.6)+.12*noise(sky*6.4);
                color+=smoothstep(.52,.87,cloud)*float3(.13,.052,.055)*(1-saturate(ray.y));
                float2 stars=uv*86;
                float r=hash(floor(stars));
                color+=smoothstep(.11,.015,length(frac(stars)-.5))*smoothstep(.924,.985,r)*smoothstep(.15,.47,ray.y)*.62;
                float3 moon=normalize(float3(-.828,.735,1));
                float d=length(ray-moon);
                float3 glow=float3(.76,.881,1);
                color+=glow*(.18*exp(-10*d)+.22*exp(-54*d)+.71*smoothstep(.061,.059,d));
                for(int k=0;k<3;k++)
                {
                    float2 a=float2(uv.x*(6+2*k),1.52+3*k);
                    float ridge=(.172*noise(a)+.09*noise(a*3.2)+.03*noise(a*9)+.01*noise(a*25))*(1.35-.22*k)-.028*k;
                    color=lerp(color,float3(.15,.135,.225)*pow(.52,k),smoothstep(ridge+.001,ridge-.001,ray.y));
                }
                return float4(color,1);
            }
            ENDHLSL
        }
    }
}