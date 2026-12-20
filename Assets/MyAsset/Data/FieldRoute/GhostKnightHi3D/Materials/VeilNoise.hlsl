float hash21(float2 p)
{
    float3 q = frac(p.xyx * 0.1031);
    q += dot(q,q.yzx + 33.33);
    return frac((q.x + q.y)*q.z);
}
float fogNoise(float2 p)
{
    float2 i = floor(p), f = frac(p);
    f = f*f*(3-2*f);
    return lerp(lerp(hash21(i),hash21(i+float2(1,0)),f.x),lerp(hash21(i+float2(0,1)),hash21(i+1),f.x),f.y);
}
float clouds(float2 p)
{
    float2x2 m = float2x2(1.62,-1.17,1.17,1.62);
    float v = .54*fogNoise(p);
    p = mul(m,p)+.83;
    v += .267*fogNoise(p);
    p = mul(m,p)-.51;
    return v + .13*fogNoise(p)+.063*fogNoise(mul(m,p));
}