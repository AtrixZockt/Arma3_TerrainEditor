// Terrain: one shared 65 x 65 vertex patch, drawn once per visible chunk (instanced).
// Heights come from a float texture, so the same patch serves every chunk and level of detail.

Texture2D<float> HeightTex : register(t0);
Texture2DArray SatTex      : register(t1);
Texture2D<uint> TileIndex  : register(t2);
Texture2D<uint> MaskTex    : register(t3);
Texture2DArray SurfaceTex  : register(t4);
Texture2D<uint> TileFill   : register(t5); // surfaces in each tile of the mask
Texture2D MiddleTex        : register(t6); // the game's grain over the satellite picture, grey for no change
Texture2DArray ReliefTex   : register(t7); // how the pictures of the surfaces lean: alpha to the left, green down
SamplerState LinearClamp   : register(s0);
SamplerState SatSampler    : register(s1);
SamplerState Tiling        : register(s2);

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

float3 RampColor(float v)
{
    float3 c = Ramp[0].rgb;
    [unroll] for (int i = 1; i < 12; i++)
        c = lerp(c, Ramp[i].rgb, saturate((v - Ramp[i - 1].w) / max(Ramp[i].w - Ramp[i - 1].w, 1e-4)));
    return c;
}

// Contour lines at a constant width on screen, each fifth stronger. Level ground at exactly the height of a line
// would be one large line: it gets none, and lines count from a centimetre above, where a terrace has its edge.
float Contours(float h, float gradient, float step)
{
    float g = (h - 0.01) / step;
    float w = max(fwidth(g), 1e-6);
    float near_ = abs(frac(g - 0.5) - 0.5) / w;
    float strong = abs(frac(g / 5 - 0.5) - 0.5) * 5 / w;
    // Steep ground far out: lines would run into each other. In perspective they stop earlier, for there it is most of the picture.
    float crowded = Map.x > 0 ? saturate((0.45 - w) * 5) : saturate((0.2 - w) * 9);
    float bundled = Map.x > 0 ? saturate((2.2 - w) * 2) : saturate((0.7 - w) * 3);
    float a = max((1 - saturate(near_ - 0.15)) * 0.42 * crowded, (1 - saturate(strong - 0.45)) * 0.75 * bundled);
    return a * smoothstep(0.0006, 0.003, gradient);
}

uint MaskAt(int2 p)
{
    return MaskTex.Load(int3(clamp(p, 0, (int)SurfaceMap.x - 1), 0)); // bit 7: painted by hand
}

uint SurfaceAt(int2 p)
{
    return MaskAt(p) & 63;
}

// What was painted by hand, in the colours the surfaces have elsewhere in the satellite picture; a = how much of it.
float4 PaintedSatellite(float3 p)
{
    float2 m = float2(p.x, SurfaceMap.x * SurfaceMap.y - p.z) / SurfaceMap.y;
    float2 mx = ddx(m), my = ddy(m);
    mx *= max(1, 1.5 / max(length(mx), 1e-6)); // never less than a pixel and a half of the mask: soft edges close up
    my *= max(1, 1.5 / max(length(my), 1e-6));
    float4 sum = 0;
    [unroll] for (int j = 0; j < 4; j++)
        [unroll] for (int i = 0; i < 4; i++)
        {
            uint v = MaskAt((int2)floor(m + mx * ((i + 0.5) / 4 - 0.5) + my * ((j + 0.5) / 4 - 0.5)));
            float4 c = SatelliteColour[v & 63];
            if (v > 127 && c.a > 0.5) sum += float4(c.rgb, 1);
        }
    return float4(sum.rgb / max(sum.a, 1), sum.a / 16);
}

// The surface below a point. From far out several pixels of the mask lie in one of the screen: their mean, or it would
// flicker. Close up the pictures of the surfaces run into each other over one pixel of the mask, as in the game.
// "plain" is the same with the mean colour of every surface in place of its picture, blended alike: divided by it, the
// brightness of a picture is that of its details alone. Blended otherwise, borders get light and dark rims.
// "lean" is how much the ground leans east and north there, in metres a metre, from the reliefs of the pictures.
float3 SurfaceGround(float3 p, bool pictures, out float3 plain, out float2 lean)
{
    lean = 0;
    float2 m = float2(p.x, SurfaceMap.x * SurfaceMap.y - p.z) / SurfaceMap.y;
    float2 mx = ddx(m), my = ddy(m);
    float footprint = max(length(mx), length(my));
    float3 far_ = 0;
    [unroll] for (int j = 0; j < 4; j++)
        [unroll] for (int i = 0; i < 4; i++)
            far_ += SurfaceColour[SurfaceAt((int2)floor(m + mx * ((i + 0.5) / 4 - 0.5) + my * ((j + 0.5) / 4 - 0.5)))].rgb / 16;
    plain = far_;
    if (!pictures || footprint > 6) return far_;

    float2 uv = p.xz / SurfaceMap.z, dx = ddx(uv), dy = ddy(uv);
    float2 corner = floor(m - 0.5), t = m - 0.5 - corner;
    float3 near_ = 0, flat_ = 0;
    [unroll] for (int k = 0; k < 4; k++)
    {
        int2 o = int2(k & 1, k >> 1);
        uint s = SurfaceAt((int2)corner + o);
        float w = (o.x ? t.x : 1 - t.x) * (o.y ? t.y : 1 - t.y);
        float3 c = SurfaceColour[s].rgb;
        if (SurfaceColour[s].a > 0.5) c = SurfaceTex.SampleGrad(Tiling, float3(uv, s), dx, dy).rgb;
        near_ += c * w;
        [branch] if (Shadows.w > 0.5)
        {
            float2 r = ReliefTex.SampleGrad(Tiling, float3(uv, s), dx, dy).ag * 2 - 1;
            r.x = -r.x;
            lean += r / sqrt(max(1 - dot(r, r), 0.04)) * w;
        }
        flat_ += SurfaceColour[s].rgb * w;
    }
    float out_ = saturate(footprint / 3 - 1);
    plain = lerp(flat_, far_, out_);
    lean *= 1 - out_;
    return lerp(near_, far_, out_);
}

float4 PSMain(PSIn input) : SV_Target
{
    float3 p = input.world;
    float c = HeightCell;
    float hl = SampleHeight(p.xz - float2(c, 0)), hr = SampleHeight(p.xz + float2(c, 0));
    float hd = SampleHeight(p.xz - float2(0, c)), hu = SampleHeight(p.xz + float2(0, c));
    float3 n = normalize(float3(hl - hr, 2 * c, hd - hu));

    float3 albedo = HeightColor(p.y, 1 - n.y);
    float2 lean = 0;

    if (Map.w > 0.5 && Map.w < 2.5)
    {
        albedo = Map.w < 1.5 ? RampColor(p.y) : p.y < SeaLevel ? float3(0.38, 0.52, 0.62) : RampColor(degrees(acos(saturate(n.y))));
    }
    else if (SatInfo.z > 0.5)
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
            if (Painted.x > 0.5)
            {
                float4 paint = PaintedSatellite(p);
                [branch] if (paint.a > 0)
                {
                    // Light and dark spots of the picture stay, so the paint does not look like a flat colour.
                    float3 grey = float3(0.3, 0.6, 0.1);
                    float spots = clamp(dot(albedo, grey) / max(dot(SatTex.SampleLevel(LinearClamp, float3(uv, slice), 5).rgb, grey), 0.02), 0.65, 1.45);
                    albedo = lerp(albedo, paint.rgb * spots, paint.a);
                }
            }
        }
    }

    [branch] if (Painted.y > 0.5 && Map.w < 0.5)
    {
        // As the game: grain over the satellite picture, and close to the eye the pictures of the surfaces, made darker
        // or a little brighter to go with it.
        float away = distance(CameraPos, p);
        float3 grey = float3(0.299, 0.587, 0.114);
        float light = dot(albedo, grey);
        // The grain only, not its tint: a colour painted on the picture looks as it was chosen.
        albedo *= MiddleTex.Sample(Tiling, p.xz / (SurfaceMap.z * 10)).rgb / max(MiddleTex.SampleLevel(Tiling, 0.5, 20).rgb, 0.05);
        [branch] if (Map.x == 0 && away < Painted.w)
        {
            float3 plain, ground = SurfaceGround(p, true, plain, lean);
            ground *= clamp(light / max(dot(plain, grey), 0.02), 0.15, 1.15);
            float shown = 1 - smoothstep(Painted.z, Painted.w, away);
            albedo = lerp(albedo, ground, shown);
            lean *= shown;
        }
    }

    float3 mean;
    if (Map.w > 3.5) albedo = SurfaceGround(p, true, mean, lean);
    else if (Map.w > 2.5) albedo = lerp(albedo, SurfaceGround(p, false, mean, lean), 0.42); // the colours of the mask over the picture

    float3 color;
    if (Map.w > 0.5 && Map.w < 2.5)
    {
        // The relief of a map: level ground shows its colour as it is, slopes to the light brighter, away from it darker.
        // Drawn steeper than it is the further out, or hills would not show; under the sea softly.
        float steeper = (Map.w > 1.5 ? 0.8 : 1.6) * (1 + saturate(Map.x / 12) * 1.6) * (p.y < SeaLevel ? 0.5 : 1);
        float3 m = normalize(float3(n.x * steeper, n.y, n.z * steeper));
        float3 l = normalize(SunDir);
        color = albedo * clamp(0.38 + 0.62 * dot(m, l) / l.y, 0.35, 1.22);
    }
    else
    {
        color = Lighting(albedo, normalize(n + float3(lean.x, 0, lean.y)), Sunlight(p, n));
    }

    if (Map.z > 0)
    {
        float3 ink = Map.w > 0.5 && Map.w < 2.5 ? float3(0.24, 0.15, 0.08) : float3(0.05, 0.04, 0.03);
        if (p.y < SeaLevel) ink = float3(0.05, 0.14, 0.24);
        color = lerp(color, ink, Contours(SampleHeight(p.xz), length(float2(hl - hr, hd - hu)) / (2 * c), Map.z));
    }

    if (SurfaceMap.w > 0)
    {
        // The tiles: a full one amber, one with too many surfaces red. Lines lie inside their tile, so both sides show.
        float2 t = float2(p.x, SurfaceMap.x * SurfaceMap.y - p.z) / SurfaceMap.w;
        uint has = TileFill.Load(int3((int2)floor(t), 0));
        float2 off = min(frac(t), 1 - frac(t)) / max(fwidth(t), 1e-6);
        float edge = min(off.x, off.y);
        bool full = has >= 6, over = has > 6;
        float3 ink = over ? float3(0.93, 0.33, 0.27) : full ? float3(0.93, 0.70, 0.29) : float3(1, 1, 1);
        color = lerp(color, ink, (1 - saturate(edge - (full ? 1.6 : 0.3))) * (full ? 0.85 : 0.4));
    }

    if (SatInfo.w > 0.5)
    {
        float camH = abs(CameraPos.y - p.y);
        float km = max(GridLine(p.x, 1000, 0.6), GridLine(p.z, 1000, 0.6));
        float near100 = Map.x > 0 ? saturate((100 / Map.x - 24) / 40) : saturate(1.5 - camH / 1500);
        float hm = max(GridLine(p.x, 100, 0.3), GridLine(p.z, 100, 0.3)) * near100;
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
