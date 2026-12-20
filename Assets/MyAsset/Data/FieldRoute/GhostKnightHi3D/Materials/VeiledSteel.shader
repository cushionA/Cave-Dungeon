Shader "SisterGame/GhostKnightHi3D/VeiledSteel"
{
 Properties
 {
    [MainTexture] _BaseMap ("Armor",2D) = "white" {}
    _MetalRough ("Roughness G / Metallic B",2D) = "white" {}
    [MainColor] _Tint ("Color",Color) = (1,1,1,1)
    [HDR] _Edge ("Spirit light",Color) = (.47,.81,.90,1)
    _Relic ("Hardware",Range(0,1)) = 0
    _FadeHeight ("Mist height",Range(.15,1)) = .55
    _Phase ("Drift",Float) = 0
 }
 SubShader
 {
  Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-20" "RenderType"="Transparent" }
  Pass
  {
   Name "SpectralSteel"
   Tags { "LightMode"="SRPDefaultUnlit" }
   Cull Back ZWrite On Blend SrcAlpha OneMinusSrcAlpha
   HLSLPROGRAM
   #pragma vertex vert
   #pragma fragment frag
   #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
   #include "VeilNoise.hlsl"
   TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
   TEXTURE2D(_MetalRough); SAMPLER(sampler_MetalRough);
   CBUFFER_START(UnityPerMaterial)
    float4 _Tint, _Edge;
    float _Relic, _FadeHeight, _Phase;
   CBUFFER_END
   struct V {float4 pos : POSITION; float3 n : NORMAL; float2 uv : TEXCOORD0; float2 height : TEXCOORD1;};
   struct F {float4 pos : SV_POSITION; float3 world : TEXCOORD0; float3 n : TEXCOORD1; float3 uv : TEXCOORD2;};
   F vert(V v)
   {
    F o;
    o.world = TransformObjectToWorld(v.pos.xyz);
    o.pos = TransformWorldToHClip(o.world);
    o.n = TransformObjectToWorldNormal(v.n);
    o.uv = float3(v.uv, v.height.x*2);
    return o;
   }
   half4 frag(F i) : SV_Target
   {
    float3 n = normalize(i.n), v = GetWorldSpaceNormalizeViewDir(i.world);
    float3 c = SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,i.uv.xy).rgb * _Tint.rgb;
    float2 rm = lerp(SAMPLE_TEXTURE2D(_MetalRough,sampler_MetalRough,i.uv.xy).gb,float2(.37,.78),_Relic);
    float3 l = normalize(float3(-.56,.82,.49));
    float ndl = saturate(dot(n,l));
    float rim = pow(1-saturate(dot(v,n)),3.2);
    float3 halfVec = SafeNormalize(v+l);
    float spec = pow(saturate(dot(n,halfVec)),lerp(75,13,rm.x));
    float3 refl = reflect(-v,n);
    float strip = pow(saturate(1-abs(refl.y-.23)),13)*saturate(refl.x*.7+.5);
    float3 key = float3(1.07,.975,.856)*ndl;
    float3 fill = float3(.34,.414,.51) + float3(.22,.31,.40)*saturate(n.y+.13);
    float3 lit = c*(key+fill);
    lit += (.05+.19*rm.y)*(spec*float3(1,.84,.76)+strip*float3(.44,.55,.70));
    lit += .24*float3(.58,.82,1)*pow(saturate(dot(n,normalize(float3(.54,.55,-.67)))),6);
    float h = i.uv.z;
    float t = _Time.y + _Phase;
    float wisps = clouds(float2(dot(i.world.xz,float2(7.4,6.1))+.31*t,h*5-.48*t));
    float clear = smoothstep(-.04,_FadeHeight,h+(wisps-.5)*.195);
    float glow = .195+.22*wisps+.66*(1-clear);
    lit = lerp(lit,lit*float3(.38,.8,.98)+.105*_Edge.rgb,1-clear);
    lit += _Edge.rgb*rim*glow*.79;
    float a = lerp(.104+.33*wisps,.972,clear);
    return half4(lit,a+(1-a)*rim*.78);
   }
   ENDHLSL
  }
 }
}