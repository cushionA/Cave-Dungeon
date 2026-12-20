Shader "SisterGame/Manor Lanterns"
{
    Properties
    {
        [MainTexture] _BaseMap("Surface",2D)="white"{}
        _Tint("Tint",Color)=(1,1,1,1)
        _Paint("Use inlay colours",Float)=0
        _Glow("Emission",Float)=0
        _Cutoff("Cutoff",Range(0,1))=0
    }
    SubShader
    {
        Tags {"Queue"="Geometry" "RenderPipeline"="UniversalPipeline"}
        Pass
        {
            Tags {"LightMode"="SRPDefaultUnlit"}
            Cull Off
            ZWrite On
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
                float4 _Tint, _BaseMap_ST;
                float _Paint, _Glow, _Cutoff;
            CBUFFER_END
            struct Vertex {float4 pos:POSITION;float3 n:NORMAL;float2 uv:TEXCOORD0;float2 fx:TEXCOORD1;float4 col:COLOR;};
            struct V {float4 pos:SV_POSITION;float3 p:TEXCOORD0;float3 n:TEXCOORD1;float2 uv:TEXCOORD2;float4 c:COLOR;float2 fx:TEXCOORD3;};
            V Vert(Vertex a)
            {
                V o;
                o.p=TransformObjectToWorld(a.pos.xyz);
                o.pos=TransformWorldToHClip(o.p);
                o.n=TransformObjectToWorldNormal(a.n);
                o.uv=TRANSFORM_TEX(a.uv,_BaseMap);
                o.c=lerp(float4(1,1,1,.02),a.col,_Paint);
                o.fx=a.fx*_Paint;
                return o;
            }
            float Lamp(float3 p,float3 n,float3 v,float3 q,float radius,float metal)
            {
                float3 d=q-p;
                float dis=dot(d,d);
                float3 l=d*rsqrt(dis+.003);
                float spec=saturate(dot(n,normalize(l+v)));
                return (.14+.86*saturate(dot(n,l))+(.16+metal*1.7)*pow(spec,34)) / (1+dis*radius);
            }
            float Shadow(float2 p,float2 a,float2 b,float r)
            {
                float2 d=max(abs(p-a)-b,0);
                return exp2(-dot(d,d)*r);
            }
            float grain(float2 p)
            {
                float3 p3=frac(p.xyx*float3(.1031,.103,.0973));
                p3+=dot(p3,p3.yzx+33.33);
                return frac((p3.x+p3.y)*p3.z);
            }
            float varnish(float2 u)
            {
                float2 j=floor(u), f=frac(u);
                f=f*f*(3-2*f);
                return lerp(lerp(grain(j),grain(j+float2(1,0)),f.x),lerp(grain(j+float2(0,1)),grain(j+1),f.x),f.y);
            }
            float Wick(float3 eye,float3 light,float3 view,float distanceToEye)
            {
                float3 ray=eye-light;
                float t=dot(ray,view);
                float3 x=ray-t*view;
                return smoothstep(.3,.05,length(x))*smoothstep(t-.08,t+.17,distanceToEye)*saturate(t);
            }
            float4 Frag(V f, FRONT_FACE_TYPE side : FRONT_FACE_SEMANTIC):SV_Target
            {
                float4 tex=SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,f.uv);
                clip(tex.a-_Cutoff);
                float3 p=f.p, n=normalize(f.n)*IS_FRONT_VFACE(side,1,-1);
                float3 v=normalize(_WorldSpaceCameraPos-p);
                float3 albedo=tex.rgb*_Tint.rgb*f.c.rgb;
                float m=f.c.a;
                float3 q=p; q.x=abs(q.x);
                float3 ns=n; ns.x*=sign(p.x);
                float3 vs=v; vs.x*=sign(p.x);
                float fl=1+.024*sin(3*_Time.y)+.013*sin(8.5*_Time.y);
                float hall=smoothstep(-10,-8,p.z);
                float3 warm=float3(1,.496,.194);
                float3 cool=float3(.32,.61,1);
                float3 lum=lerp(float3(.079,.106,.195),float3(.154,.157,.193),hall)*(.82+.35*n.y);
                float key=Lamp(p,n,v,float3(-3.6,2.23,-.9),1.4,m)*4.35;
                key+=Lamp(p,n,v,float3(4.5,1.97,-.53),1.1,m)*4.36;
                key+=Lamp(p,n,v,float3(-3.181,1.94,.05),2.65,m)*1.71;
                key+=Lamp(q,ns,vs,float3(5.77,2.64,-.36),1.16,m)*1.43;
                key+=Lamp(q,ns,vs,float3(5.87,2.62,-4.37),1.08,m)*1.57;
                key+=Lamp(q,ns,vs,float3(2.33,2.6,-8.07),1.27,m)*2;
                key+=Lamp(p,n,v,float3(5.73,2.75,.6),2,m)*2;
                key+=Lamp(p,n,v,float3(0,5.23,.66),.35,m)*2.9;
                key+=Lamp(q,ns,vs,float3(1.62,1.82,-.49),2.3,m)*3;
                key+=Lamp(q,ns,vs,float3(4.8,2.71,-2.85),2.1,m)*2.35;
                key+=Lamp(q,ns,vs,float3(1.98,4,5.13),1.65,m)*3;
                key+=Lamp(q,ns,vs,float3(4.91,5.1,3.96),.83,m)*2.61;
                key+=Lamp(q,ns,vs,float3(7.16,5.5,clamp(round((q.z+2.33)/3.6),-1,1)*3.6-2.33),1.52,m)*2.25;
                key+=Lamp(q,ns,vs,float3(2.65,4.88,-6.4),.7,m)*2.15;
                key+=Lamp(q,ns,vs,float3(2.04,2.21,-9.99),.69,m)*3.34;
                key+=Lamp(q,ns,vs,float3(4.57,1.83,-15.7),.81,m)*4.44;
                key+=Lamp(q,ns,vs,float3(4.57,1.83,-21.54),.8,m)*4.44;
                lum+=warm*key*fl*.56;
                lum+=cool*(Lamp(p,n,v,float3(0,5.6,5.17),.162,m)*3.6+Lamp(q,ns,vs,float3(6,6.42,1.52),.208,m)*1.48)*hall*.69;
                lum+=float3(.21,.32,.62)*(.35+.85*saturate(dot(n,normalize(float3(-.7,1,-.55)))))*(1-hall);
                float floor=1-smoothstep(.03,.36,abs(p.y));
                float shade=.83*Shadow(p.xz,float2(-3.53,.56),float2(.92,.53),7);
                shade+=.84*Shadow(p.xz,float2(4.16,-.335),float2(.29,.29),2.8);
                shade+=.8*Shadow(p.xz,float2(5.94,1.16),float2(.12,.12),4.5);
                shade+=.82*Shadow(q.xz,float2(4.91,2.83),float2(2.99,.34),7);
                shade+=.6*Shadow(q.xz,float2(5.46,-2.61),float2(.23,.23),8);
                shade+=.6*Shadow(q.xz,float2(5.46,-5.92),float2(.23,.23),8);
                shade+=.56*Shadow(p.xz,float2(0,.07),float2(1.72,.07),10);
                lum*=1-saturate(shade)*floor*.89;
                lum*=1-.38*saturate((q.x-6.7)*.62)*hall;
                float room=smoothstep(7.76,8.79,p.x)*smoothstep(3.43,3.6,p.y);
                if(room>0)
                {
                    float3 ambient=float3(.195,.196,.267)*(.98+.24*n.y);
                    float3 candle=float3(1,.51,.218)*fl*Lamp(p,n,v,float3(12.491,4.89,.336),3.7,m)*3.91;
                    float3 moon=float3(.39,.69,1)*Lamp(p,n,v,float3(12.535,5.686,-1.871),1.31,m)*2.6;
                    float3 fill=float3(.98,.764,.647)*Lamp(p,n,v,float3(10,6.236,.26),.53,m)*1.89;
                    float floorShade=Shadow(p.xz,float2(11.8,-.57),float2(1.056,.564),14)
                         +Shadow(p.xz,float2(12.51,.61),float2(.238,.45),18);
                    float3 lighting=ambient+candle+moon+fill;
                    lighting*=1-.84*saturate(floorShade)*smoothstep(3.73,3.634,p.y);
                    lum=lerp(lum,lighting,room);
                }
                float contact=f.fx.y;
                float ao=1-saturate(.97*contact)*.71;
                float ledge=smoothstep(3.1,3.62,p.y)*smoothstep(4.4,3.62,p.y);
                float rim=saturate((q.x-4.6)*1.6)*smoothstep(3.41,2.4,p.y);
                lum*=1-rim*.26*hall;
                albedo*=1-.31*m;
                float2 woodCoord=float2(p.x*2.3+p.z*2.1,p.y*46.52+p.x*2.8);
                float grain1=varnish(woodCoord+varnish(p.xz*4)*1.42);
                float plaster=varnish(float2(p.x+p.z,p.y)*21);
                albedo*=lerp(1,(.83+.32*grain1)*(.86+.23*plaster),_Paint);
                float3 c=albedo*lum*ao;
                float blueReflection=exp2(-.69*abs(p.z+3.1))*smoothstep(.2,1.15,q.x)*smoothstep(4.3,2.1,q.x);
                c+=floor*blueReflection*float3(.015,.033,.067);
                c*=.87;
                c+=cool*albedo*.118*ao*hall;
                c+=float3(.098,.074,.058)*floor*exp2(-.55*pow(abs(p.z+1.55),2)-.77*pow(abs(q.x-4.18),2))*.3;
                c+=.046*cool*floor*pow(saturate(dot(reflect(-v,n),normalize(float3(.13,.56,1)))),18);
                c+=.052*warm*floor*exp2(-3.2*(q.x-1.65)*(q.x-1.65))*smoothstep(-6,-.5,p.z);
                float3 reflectDir=reflect(-v,n);
                float gloss=pow(saturate(dot(reflectDir,normalize(float3(.06,.65,1)))),10);
                c+=ao*m*(.08*gloss*cool+float3(.62,.42,.2)*(.033+.55*pow(1-saturate(dot(n,v)),4)));
                c+=albedo*(f.fx.x+_Glow)*fl;
                float2 sill=float2(min(abs(q.x-4.877),abs(q.x-7.138)),min(abs(p.y-1.201),abs(p.y-5.722)));
                float windowLight=exp2(-dot(sill,sill)*1.95-abs(p.z+10)*3.4);
                c+=warm*float3(.19,.108,.062)*windowLight;
                float court=(1-smoothstep(.02,.07,abs(p.y+.64)))*saturate(-p.z-10.1);
                float2 fromLantern=float2(q.x-4.58,min(abs(p.z+15.7),abs(p.z+21.54)));
                c*=1-court*.93*exp2(-dot(fromLantern,fromLantern)*4.6);
                c*=1-court*.72*saturate(exp2(-abs(p.z+10.58)*1.46)+exp2(-abs(q.x-10.19)*2.14));
                c+=court*warm*.082*exp2(-dot(fromLantern,fromLantern)*.5);
                c+=float3(.18,.083,.033)*exp2(-.82*abs(p.z+24.76)-.43*(q.x-1.95)*(q.x-1.95)-.6*(p.y-1.33)*(p.y-1.33));
                float distanceToEye=length(_WorldSpaceCameraPos-p);
                float3 eye=_WorldSpaceCameraPos;
                float signX=sign(p.x);
                float halo=Wick(eye,float3(signX*1.62,1.73,-.31),v,distanceToEye)
                     + Wick(eye,float3(signX*5.012,2.67,-2.68),v,distanceToEye)
                     + Wick(eye,float3(signX*4.99,4.83,2.8),v,distanceToEye)
                     + Wick(eye,float3(signX*1.75,3.93,5.48),v,distanceToEye)
                     + Wick(eye,float3(signX*4.99,5.36,5.48),v,distanceToEye);
                halo+=Wick(eye,float3(signX*4.58,1.86,-15.7),v,distanceToEye)
                     + Wick(eye,float3(signX*4.58,1.86,-21.54),v,distanceToEye);
                halo+=Wick(eye,float3(12.491,4.89,.336),v,distanceToEye)*.75*room;
                c+=halo*warm*fl*.304;
                if (p.z > -6.05 && (p.y < -.37 || p.x < -8.12))
                {
                    float flame = Lamp(p,n,v,float3(-10.69,1.998,-4.12),1.25,m)*4.4;
                    flame += Lamp(p,n,v,float3(-9.02,.012,.21),1.12,m)*6.4;
                    flame += Lamp(p,n,v,float3(-10.63,-1.872,4.77),1.68,m)*4.8;
                    flame += Lamp(p,n,v,float3(-2.68,-1.302,3.833),.79,m)*3.8;
                    flame += Lamp(p,n,v,float3(-6,-1.485,-.589),.91,m)*3.85;
                    flame += Lamp(p,n,v,float3(2.61,-1.49,-1.726),1.1,m)*3.1;
                    float2 sconces = float2(min(abs(p.x+5.165),abs(p.x+7.654)),min(abs(p.x+2.594),abs(p.x-.43)));
                    flame += Lamp(float3(min(sconces.x,sconces.y),p.yz),n,v,float3(0,-2.24,4.924),1.78,m)*3.65;
                    float3 gateLamp = float3(p.xy,abs(p.z-3.35));
                    flame += Lamp(gateLamp,float3(n.xy,n.z*sign(p.z-3.35)),v,float3(4.68,-2.25,1.8),1.8,m)*3.8;
                    float azure = Lamp(p,n,v,float3(4.12,-2.51,3.35),.8,m)*4.93;
                    azure += Lamp(p,n,v,float3(.127,-.94,1.4),.27,m)*1.34;
                    flame += Lamp(p,n,v,float3(-5.75,-2.51,-.956),2.04,m)*3.81;
                    float3 reflected = float3(.112,.156,.271)*(.895+.28*n.y);
                    float3 pool = reflected + float3(1,.437,.128)*flame*fl + float3(.155,.49,1.05)*azure;
                    float below = 1-smoothstep(-3.99,-3.7,p.y);
                    float2 walls = min(abs(p.xz-float2(-8.11,-2.8)),abs(p.xz-float2(5.33,5.84)));
                    float edge = min(walls.y,min(walls.x+.018+smoothstep(3.2,3.6,p.z)*step(p.x,-6),abs(p.x+11.09)));
                    float shade = exp2(-edge*3.48);
                    shade += Shadow(p.xz,float2(-5.18,5.463),float2(2.16,.3),12);
                    shade += Shadow(p.xz,float2(2.65,5.463),float2(1.97,.3),12);
                    shade += exp2(-min(sconces.x,sconces.y)*3.4-abs(p.z-5.29)*3.1);
                    shade += Shadow(p.xz,float2(4.85,3.35+sign(p.z-3.35)*1.84),float2(.19,.22),22);
                    float2 pier = float2(min(abs(p.x+2.005),abs(p.x-2.415)),abs(p.z-1.475));
                    shade+=.96*exp2(-dot(pier,pier)*2.57);
                    shade+=Shadow(p.xz,float2(-5.12,-1.17),float2(.822,.37),6.21)*.71;
                    shade+=Shadow(p.xz,float2(-7.542,-1.85),float2(.32,.727),7.41);
                    shade+=Shadow(p.xz,float2(4.475,-1.955),float2(.49,.62),5.18);
                    float dark = 1-.91*saturate(shade)*below;
                    c=albedo*pool*dark*(1-saturate(f.fx.y*.78))*(1-.195*varnish(p.xz*12));
                    float lane=1-smoothstep(.915,1.335,abs(p.x+9.94));
                    float riser=lane*(1-smoothstep(.16,.29,abs(p.y-clamp((.18-p.z)*.61-2,-4,0))));
                    riser*=smoothstep(-5.63,-3.34,p.z)*(1-smoothstep(3.46,5.79,p.z));
                    float tread=.21+.79*saturate(n.y);
                    float stone=below*smoothstep(-9.79,-8.27,p.x)*saturate(n.y)*step(_Paint,.5);
                    c*=1+stone*.47+riser*tread*.85;
                    c+=(float3(.026,.036,.057)*tread+float3(.029,.016,.006)*flame)*riser*fl;
                    c+=dark*stone*(float3(.009,.014,.022)+.029*warm*flame+.022*cool*azure);
                    c+=albedo*(f.fx.x+_Glow)*fl;
                    c+=below*dark*float3(.017,.057,.147)*exp2(-.45*abs(p.x-4.67)-1.43*abs(p.z-3.35));
                    c+=m*float3(.63,.412,.16)*(.062+.32*pow(1-saturate(dot(n,v)),3));
                    c+=float3(.08,.349,.77)*Wick(eye,float3(4.91,-2.48,3.35),v,distanceToEye)*.315;
                    float soft = Wick(eye,float3(-10.69,1.998,-4.12),v,distanceToEye)
                        +Wick(eye,float3(-9.02,.012,.21),v,distanceToEye)
                        +Wick(eye,float3(-10.63,-1.872,4.77),v,distanceToEye)
                        +Wick(eye,float3(-2.68,-1.302,3.833),v,distanceToEye)
                        +Wick(eye,float3(-6,-1.485,-.589),v,distanceToEye)
                        +Wick(eye,float3(2.61,-1.49,-1.726),v,distanceToEye);
                    c+=warm*soft*fl*.39;
                    c=lerp(c,float3(.061,.104,.19),saturate((distanceToEye-3)*.0105));
                }
                c=lerp(c,c*float3(.81,.91,1.16),saturate(.5-dot(c,float3(.2126,.7152,.0722))));
                c=lerp(c,float3(.072,.128,.188),saturate((distanceToEye-4)*.009)*(1-hall*.83));
                c=c*(2.51*c+.03)/(c*(2.43*c+.59)+.14);
                return float4(saturate(c),1);
            }
            ENDHLSL
        }
    }
}