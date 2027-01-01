// Sea surface at sea level: a large quad around the terrain, blended over the ground.
// Its opacity follows the water depth read from the height texture, so shallows stay clear
// and the open sea beyond the map edge looks the same as deep water inside it.

Texture2D<float> HeightTex : register(t0);
SamplerState LinearClamp   : register(s0);

struct VSIn
{
    float3 pos : POSITION; // x, z in metres; y ignored
};

struct PSIn
{
    float4 pos   : SV_Position;
    float3 world : WORLDPOS;
};

PSIn VSMain(VSIn input)
{
    PSIn o;
    o.world = float3(input.pos.x, SeaLevel, input.pos.z);
    o.pos = mul(float4(o.world, 1), ViewProj);
    return o;
}

float4 PSMain(PSIn input) : SV_Target
{
    float2 xz = input.world.xz;
    bool inside = all(xz >= 0) && all(xz <= TerrainSize);
    float2 uv = (xz / HeightCell + 0.5) / HeightTexSize;
    float ground = HeightTex.SampleLevel(LinearClamp, uv, 0);
    float depth = inside ? SeaLevel - ground : 100;

    float3 v = normalize(CameraPos - input.world);
    float fresnel = pow(1 - saturate(v.y), 4);
    float3 shallow = float3(0.16, 0.42, 0.46);
    float3 deep = float3(0.04, 0.17, 0.25);
    float3 c = lerp(shallow, deep, saturate(depth / 25));
    c = lerp(c * (SunLight.rgb + SkyLight.rgb) * 0.5, FogColor.rgb, fresnel * 0.6);
    float a = saturate(Options.y + depth / 12);
    a = lerp(a, 1, fresnel);
    return float4(ApplyFog(c, input.world), a);
}
