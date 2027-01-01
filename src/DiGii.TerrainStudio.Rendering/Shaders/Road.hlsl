// Road surfaces: strips laid on the ground. Their heights come from the height texture, so they follow every change of it.

Texture2D<float> HeightTex : register(t0);
Texture2D RoadTex          : register(t1);
SamplerState LinearClamp   : register(s0);
SamplerState Tiling        : register(s2);

struct VSIn
{
    float2 pos : POSITION; // x east, z north
    float2 uv  : TEXCOORD0;
};

struct PSIn
{
    float4 pos   : SV_Position;
    float3 world : WORLDPOS;
    float2 uv    : TEXCOORD0;
};

float SampleHeight(float2 xz)
{
    return HeightTex.SampleLevel(LinearClamp, (xz / HeightCell + 0.5) / HeightTexSize, 0);
}

PSIn VSMain(VSIn input)
{
    PSIn o;
    o.world = float3(input.pos.x, SampleHeight(input.pos), input.pos.y);
    // A little towards the camera, more from far out where the ground is drawn coarser: it stays at its place on the screen.
    float3 to = CameraPos - o.world;
    float d = length(to);
    float3 near_ = o.world + to / d * min(0.12 + d * 0.006, d * 0.5);
    o.pos = mul(float4(near_, 1), ViewProj);
    o.uv = input.uv;
    return o;
}

float4 PSMain(PSIn input) : SV_Target
{
    float3 p = input.world;
    float c = HeightCell;
    float3 n = normalize(float3(SampleHeight(p.xz - float2(c, 0)) - SampleHeight(p.xz + float2(c, 0)), 2 * c, SampleHeight(p.xz - float2(0, c)) - SampleHeight(p.xz + float2(0, c))));
    float4 t = RoadTex.Sample(Tiling, input.uv);
    float a = t.a * saturate(2.5 - distance(p, CameraPos) / 2000); // far out the satellite picture shows them
    clip(a - 0.004);
    // Far out the ground is drawn coarser than it is and may lie over the road: that is no shadow.
    float sunlight = Sunlight(p + float3(0, 0.05 + distance(p, CameraPos) * 0.003, 0), n);
    return float4(ApplyFog(Lighting(t.rgb, n, sunlight), p), a);
}
