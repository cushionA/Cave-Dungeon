Shader "SisterGame/Mine/Galleries"
{
    Properties
    {
        _Pigment ("Palette (sRGB)", Vector) = (1,1,1,1)
        _Finish ("Finish", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Name "Lantern light"
            Tags { "LightMode"="SRPDefaultUnlit" }
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _Pigment;
                float _Finish;
            CBUFFER_END
            struct Input
            {
                float4 position : POSITION;
                float3 normal : NORMAL;
                float4 tint : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Surface
            {
                float4 position : SV_POSITION;
                float3 world : TEXCOORD0;
                half3 normal : TEXCOORD1;
                half4 paint : COLOR;
            };
            Surface Vert(Input i)
            {
                UNITY_SETUP_INSTANCE_ID(i);
                Surface o;
                o.world = TransformObjectToWorld(i.position.xyz);
                o.position = TransformWorldToHClip(o.world);
                o.normal = TransformObjectToWorldNormal(i.normal);
                o.paint = _Pigment * i.tint;
                return o;
            }
            float Grain(float2 cell)
            {
                float3 v = frac(cell.xyx * float3(.1031,.1030,.0973));
                v += dot(v,v.yzx + 33.33);
                return frac((v.x + v.y) * v.z);
            }
            // 各列の最寄りの灯り。追加のリアルタイムライトを置かずに光だまりを作る。
            float Pool(float3 p, float width)
            {
                float t = saturate(1.0 - dot(p,p) / (width * width));
                return t * t;
            }
            half4 Frag(Surface i) : SV_Target
            {
                float3 p = i.world;
                half3 n = normalize(i.normal);
                float3 view = _WorldSpaceCameraPos.xyz - p;
                float distanceToEye = length(view);
                view /= max(distanceToEye,.001);
                if (_Finish == 1 && distanceToEye < 2.35)
                {
                    float keep = smoothstep(.88,2.35,distanceToEye);
                    clip(keep - frac(52.982 * frac(dot(floor(i.position.xy),float2(.06711,.005837)))) - .001);
                }
                half3 ink = i.paint.rgb;
                if (_Finish >= 2 && _Finish <= 4)
                {
                    bool floorFace = abs(n.y) > .65;
                    float2 uv = floorFace ? p.xz : float2(abs(n.x) > .62 ? p.z : p.x,p.y);
                    uv *= _Finish == 4 ? float2(.207,2.0) : (floorFace ? float2(.78,1.19) : float2(.97,2.04));
                    if (_Finish != 4) uv.x += .5 * fmod(abs(floor(uv.y)), 2);
                    float noise = Grain(floor(uv));
                    float2 edge = .5 - abs(frac(uv) - .5);
                    float gap = min(edge.x,edge.y);
                    float blur = clamp(fwidth(gap),.002,.075);
                    float bevel = smoothstep(0,.025 + blur, gap);
                    ink *= (.83 + .27 * noise) * lerp(.55,1,bevel);
                    ink += .044 * (bevel - smoothstep(.013,.06 + blur,gap));
                    ink += .032 * (Grain(floor(uv * float2(125,63))) - .5) * saturate(1 - distanceToEye / 15);
                    if (_Finish == 3)
                    {
                        // 柱の足元と通路の両端を暗くし、進める方向を残す。
                        float channel = step(1.51, p.z) * step(p.z, 12.40);
                        float side = lerp(6.93, 2.49, channel) - abs(p.x);
                        ink *= .58 + .245 * smoothstep(-.1, 1.42, side);
                    }
                    if (_Finish == 4) ink *= float3(.48,.43,.39);
                }
                float3 arch = float3(abs(p.x)-2.37,p.y-2.42,p.z - 1.88);
                arch.z -= clamp(round(arch.z / 3.37),0,3) * 3.37;
                float3 bridge = float3(abs(p.x-27)-2.51,p.y-3.14,abs(p.z-5)-2.73);
                float heat = Pool(arch,4.9) + Pool(bridge,5.8) + Pool(p-float3(-4.03,1,-11.45),4.4);
                float cool = Pool(p-float3(-2.6,1.2,-12.1),3.65) + Pool(p-float3(3.65,1.9,-4.5),5.1)
                    + Pool(float3(abs(p.x)-6.3,p.y-2,abs(p.z-19.6)-3.6),5.7);
                half3 direction = normalize(half3(-.44,.86,-.29));
                float shadow = MainLightRealtimeShadow(TransformWorldToShadowCoord(p));
                float diffuse = saturate(dot(n,direction)) * (.45 + shadow * .55);
                float rim = pow(1 - saturate(dot(view,n)),3) * saturate(n.y + .47);
                float spec = pow(saturate(dot(n, normalize(view + direction))),18);
                float3 light = float3(.57,.65,.81) + float3(.54,.50,.43) * diffuse;
                light += heat * float3(.82,.31,.035) + cool * float3(.03,.45,.46);
                half3 col = ink * light + rim * float3(.12,.22,.26) + spec * .11;
                if (_Finish == 1) col = col * (.64 + .42 * smoothstep(.02, .87, abs(p.y)));
                if (i.paint.a < .5 || _Finish == 5) col = ink * (.97 + .045 * sin(4 * _Time.y + p.x)) + .042;
                float fog = 1 - exp2(-.00195 * max(0, distanceToEye - 3) * max(0, distanceToEye - 3));
                col = lerp(col,half3(.092,.142,.212),fog);
                #if !defined(UNITY_COLORSPACE_GAMMA)
                    col = SRGBToLinear(saturate(col));
                #endif
                return half4(col,1);
            }
            ENDHLSL
        }
    }
}
