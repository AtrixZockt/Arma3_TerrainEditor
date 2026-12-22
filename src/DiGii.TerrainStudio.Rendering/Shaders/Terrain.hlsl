// Terrain: one shared 65 x 65 vertex patch, drawn once per visible chunk (instanced).
// Heights come from a float texture, so the same patch serves every chunk and level of detail.

Texture2D<float> HeightTex : register(t0);
Texture2DArray SatTex      : register(t1);
Texture2D<uint> TileIndex  : register(t2);
SamplerState LinearClamp   : register(s0);
SamplerState SatSampler    : register(s1);

struct VSIn
{
    float3 grid  : POSITION; // x, z = sample offset inside the chunk (0..64); y = 1 for skirt vertices
    float2 chunk : CHUNK;    // instance: first sample of the chunk
};

struct PSIn
{
    float4 pos   : SV_Position;
    float3 world : WORLDPOS;
};

float LoadHeight(int2 s)
{
    s = clamp(s, int2(0, 0), int2(HeightTexSize) - 1);
    return HeightTex.Load(int3(s, 0));
}

PSIn VSMain(VSIn input)
{
    int2 s = int2(input.chunk + input.grid.xz);
    float h = LoadHeight(s);
    h -= input.grid.y * Options.z;
    float3 world = float3(s.x * HeightCell, h, s.y * HeightCell);
    PSIn o;
    o.world = world;
    o.pos = mul(float4(world, 1), ViewProj);
    return o;
}

float SampleHeight(float2 xz)
{
    float2 uv = (xz / HeightCell + 0.5) / HeightTexSize;
    return HeightTex.SampleLevel(LinearClamp, uv, 0);
}

float3 HeightColor(float h, float slope)
{
    float3 sand = float3(0.76, 0.70, 0.52);
    float3 grass = float3(0.36, 0.45, 0.24);
    float3 high = float3(0.52, 0.50, 0.42);
    float3 rock = float3(0.45, 0.43, 0.40);
    float3 c = h < 2 ? sand : lerp(grass, high, saturate((h - 80) / 300));
    if (h < 0) c = float3(0.55, 0.52, 0.42);
    return lerp(c, rock, saturate((slope - 0.55) * 4));
}

float GridLine(float coord, float spacing, float width)
{
    float g = coord / spacing;
    float d = abs(frac(g - 0.5) - 0.5) / max(fwidth(g), 1e-6);
    return 1 - saturate(d - width);
}

float4 PSMain(PSIn input) : SV_Target
{
    float3 p = input.world;
    float c = HeightCell;
    float hl = SampleHeight(p.xz - float2(c, 0)), hr = SampleHeight(p.xz + float2(c, 0));
    float hd = SampleHeight(p.xz - float2(0, c)), hu = SampleHeight(p.xz + float2(0, c));
    float3 n = normalize(float3(hl - hr, 2 * c, hd - hu));

    float3 albedo = HeightColor(p.y, 1 - n.y);

    if (SatInfo.z > 0.5)
    {
        float west = SatGrid.x, north = SatGrid.y, step = SatGrid.z, size = SatGrid.w;
        float inset = (size - step) * 0.5;
        int col = (int)floor((p.x - west - inset) / step);
        int row = (int)floor((north - inset - p.z) / step);
        col = clamp(col, 0, (int)SatInfo.x - 1);
        row = clamp(row, 0, (int)SatInfo.y - 1);
        uint slice = TileIndex.Load(int3(col, row, 0));
        if (slice != 0xFFFF)
        {
            float2 uv = float2((p.x - (west + col * step)) / size, ((north - row * step) - p.z) / size);
            // Gradients from world position, so mip selection does not jump at tile borders.
            float2 dx = float2(ddx(p.x), -ddx(p.z)) / size;
            float2 dy = float2(ddy(p.x), -ddy(p.z)) / size;
            albedo = SatTex.SampleGrad(SatSampler, float3(uv, slice), dx, dy).rgb;
        }
    }

    float3 color = Lighting(albedo, n);

    if (SatInfo.w > 0.5)
    {
        float camH = abs(CameraPos.y - p.y);
        float km = max(GridLine(p.x, 1000, 0.6), GridLine(p.z, 1000, 0.6));
        float hm = max(GridLine(p.x, 100, 0.3), GridLine(p.z, 100, 0.3)) * saturate(1.5 - camH / 1500);
        color = lerp(color, float3(1, 1, 1), km * 0.55);
        color = lerp(color, float3(1, 1, 1), hm * 0.22);
    }

    if (Cursor.w > 0)
    {
        float d = distance(p.xz, Cursor.xz);
        float ring = 1 - saturate(abs(d - Cursor.w) / max(fwidth(d) * 1.5, 1e-4));
        float dot_ = 1 - saturate((d - Cursor.w * 0.06) / max(fwidth(d), 1e-4));
        color = lerp(color, float3(1.0, 0.62, 0.15), saturate(ring + dot_));
    }

    return float4(ApplyFog(color, p), 1);
}
