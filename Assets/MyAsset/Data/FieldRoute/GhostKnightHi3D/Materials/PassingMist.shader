Shader "SisterGame/GhostKnightHi3D/PassingMist"
{
 Properties
 {
    [HDR] _Tint ("Mist",Color) = (.56,.83,.94,.28)
    _Phase ("Drift",Float) = 0
 }
 SubShader
 {
  Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+5" "RenderType"="Transparent" }
  Pass
  {
   Tags { "LightMode"="SRPDefaultUnlit" }
   ZWrite Off Cull Off Blend SrcAlpha One
   HLSLPROGRAM
   #pragma vertex vert
   #pragma fragment frag
   #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
   #include "VeilNoise.hlsl"
   CBUFFER_START(UnityPerMaterial)
   float4 _Tint;
   float _Phase;
   CBUFFER_END
   struct V {float4 pos : POSITION; float2 uv : TEXCOORD0; float2 param : TEXCOORD1;};
   struct F {float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float2 param : TEXCOORD1;};
   F vert(V v)
   {
    F o;
    float t = (_Time.y+_Phase)*.8 + v.param.x*8.4;
    float3 p = v.pos.xyz;
    p.xz += float2(.035*sin(t+v.uv.y*5.7),.025*cos(t*.92+v.uv.y*3.7))*v.uv.y;
    o.pos = TransformObjectToHClip(p);
    o.uv = v.uv; o.param=v.param;
    return o;
   }
   half4 frag(F i) : SV_Target
   {
    float t = _Time.y+_Phase;
    float2 uv = i.uv;
    float2 q = uv*float2(2.0,2.9)+float2(i.param.x*37,-.21*t);
    float m = clouds(q+float2(.12*t,.46));
    float b = clouds(q*1.32 + m*2.7 + float2(0,-.08*t));
    float edge = saturate(1-abs(uv.x*2-1));
    float fade = saturate(4*uv.y*(1-uv.y));
    float filament = pow(saturate(1-abs(b-.49)*7),4);
    float strength = edge*edge*fade*fade*(.48*pow(m,2)+filament*.46);
    return half4(_Tint.rgb,_Tint.a*strength*i.param.y);
   }
   ENDHLSL
  }
 }
}