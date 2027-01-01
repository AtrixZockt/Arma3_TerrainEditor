// Real models: the visual LODs of the P3D files, instanced. Each instance is an object id that
// indexes the terrain's object buffer (WRP transform, box, highlight).

struct Instance
{
    float4 row0;     // axis X | translation x
    float4 row1;     // axis Y | translation y
    float4 row2;     // axis Z | translation z
    float4 color;    // box colour (not used here)
    float4 bbMin;    // w = highlight
    float4 bbMax;
};

StructuredBuffer<Instance> Instances : register(t0);
Texture2D Albedo : register(t1);
// Multi material (houses, rocks): four layers, the mask that blends them, macro map, ambient shadow map.
Texture2D Layer0 : register(t2);
Texture2D Layer1 : register(t3);
Texture2D Layer2 : register(t4);
Texture2D Layer3 : register(t5);
Texture2D Mask   : register(t6);
Texture2D Macro  : register(t7);
Texture2D Shadow : register(t8);
SamplerState AlbedoSampler : register(s0);
// For the plants on the ground, which take on the light and dark of the satellite picture.
Texture2DArray SatTex     : register(t9);
Texture2D<uint> TileIndex : register(t10);
SamplerState LinearClamp  : register(s0); // of the vertex shader
// For ponds: how far down the ground is below them.
Texture2D<float> HeightTex : register(t11);
SamplerState HeightClamp   : register(s1);

cbuffer Section : register(b1)
{
    float4 SectionColor;   // multiplies the texture; the whole colour where there is none
    float4 SectionFlags;   // x textured, y alpha mode (0 opaque, 1 cut out, 2 blended, 3 solid with holes, 4 still water: SectionColor is its colour and the metres one sees into it), z multi material, w a plant on the ground
    float4 StageColor[7];  // colour of a stage without texture (procedural)
    float4 StageUv[7];     // UV transform: u' = dot(uv, xy) + offset.x, v' = dot(uv, zw) + offset.y
    float4 StageOffset[7]; // xy offset, z UV set, w textured
};

static const float3 HighlightColor = float3(1.0, 0.62, 0.15);

struct VSIn
{
    float3 pos    : POSITION;
    float3 normal : NORMAL;
    float2 uv     : TEXCOORD0;
    float2 uv1    : TEXCOORD1;
    uint   id     : INSTANCE;
};

struct PSIn
{
    float4 pos       : SV_Position;
    float3 world     : WORLDPOS;
    float3 normal    : NORMAL;
    float2 uv        : TEXCOORD0;
    float2 uv1       : TEXCOORD1;
    float  highlight : HIGHLIGHT;
    float  tint      : TINT;
};

// How much brighter or darker the ground is where a plant stands than its picture is elsewhere: the game does the same.
float GroundTint(float3 p, float3 surface)
{
    if (SatInfo.z < 0.5 || Painted.y < 0.5) return 1;
    float west = SatGrid.x, north = SatGrid.y, step = SatGrid.z, size = SatGrid.w, inset = (size - step) * 0.5;
    int col = clamp((int)floor((p.x - west - inset) / step), 0, (int)SatInfo.x - 1);
    int row = clamp((int)floor((north - inset - p.z) / step), 0, (int)SatInfo.y - 1);
    uint slice = TileIndex.Load(int3(col, row, 0));
    if (slice == 0xFFFF) return 1;
    float2 uv = float2((p.x - (west + col * step)) / size, ((north - row * step) - p.z) / size);
    float3 grey = float3(0.299, 0.587, 0.114);
    return clamp(dot(SatTex.SampleLevel(LinearClamp, float3(uv, slice), 1).rgb, grey) / max(dot(surface, grey), 0.02), 0.5, 1.35);
}

PSIn VSMain(VSIn input)
{
    Instance o = Instances[input.id];
    float3 ax = o.row0.xyz, ay = o.row1.xyz, az = o.row2.xyz;
    float3 t = float3(o.row0.w, o.row1.w, o.row2.w);
    float3 world = input.pos.x * ax + input.pos.y * ay + input.pos.z * az + t;

    PSIn r;
    r.tint = 1;
    if (SectionFlags.w > 0)
    {
        // color: the normal of the ground, and how far plants are drawn; bbMin: where it stands; bbMax.x: on which surface.
        float away = distance(o.bbMin.xyz, CameraPos) / o.color.w;
        world.y = lerp(o.bbMin.y, world.y, saturate((1 - away) * 6)); // the last ones grow out of the ground instead of springing up
        r.tint = GroundTint(o.bbMin.xyz, SurfaceColour[(uint)o.bbMax.x].rgb);
    }
    r.world = world;
    r.normal = input.normal.x * ax + input.normal.y * ay + input.normal.z * az;
    r.uv = input.uv;
    r.uv1 = input.uv1;
    if (SectionFlags.w > 0) r.normal = o.color.xyz;
    r.highlight = o.bbMin.w;
    r.pos = mul(float4(world, 1), ViewProj);
    return r;
}

float4 SampleStage(Texture2D t, int i, PSIn input)
{
    if (StageOffset[i].w <= 0) return StageColor[i];
    float2 uv = StageOffset[i].z > 0.5 ? input.uv1 : input.uv;
    uv = float2(dot(uv, StageUv[i].xy), dot(uv, StageUv[i].zw)) + StageOffset[i].xy;
    return t.Sample(AlbedoSampler, uv);
}

// Arma's multi material: black of the mask shows layer 0, red layer 1, green layer 2, blue layer 3;
// the macro map's alpha blends in its colour; the ambient shadow map (green) darkens hollows.
float3 MultiMaterial(PSIn input)
{
    float3 mask = SampleStage(Mask, 4, input).rgb;
    float3 c = SampleStage(Layer0, 0, input).rgb;
    c = lerp(c, SampleStage(Layer1, 1, input).rgb, mask.r);
    c = lerp(c, SampleStage(Layer2, 2, input).rgb, mask.g);
    c = lerp(c, SampleStage(Layer3, 3, input).rgb, mask.b);
    float4 macro = SampleStage(Macro, 5, input);
    c = lerp(c, macro.rgb, macro.a);
    return c * SampleStage(Shadow, 6, input).g;
}

// Still water of a model, in the way of the sea: clear where it is shallow, the more sky in it the flatter one looks.
float4 StillWater(PSIn input)
{
    float2 xz = input.world.xz;
    // A picture of the model alone has no ground under it.
    bool ground = HeightTexSize.x > 0 && all(xz >= 0) && all(xz <= TerrainSize);
    float depth = ground ? input.world.y - HeightTex.SampleLevel(HeightClamp, (xz / HeightCell + 0.5) / HeightTexSize, 0) : SectionColor.a;
    float fresnel = pow(1 - saturate(normalize(CameraPos - input.world).y), 2.5);
    float into = saturate(depth / SectionColor.a);
    float3 c = SectionColor.rgb * lerp(1.15, 0.85, into) * (SunLight.rgb + SkyLight.rgb) * 0.5;
    c = lerp(c, FogColor.a > 0 ? FogColor.rgb : float3(0.60, 0.70, 0.80), fresnel * 0.7);
    return float4(c, lerp(lerp(0.5, 0.94, into), 1, fresnel) * smoothstep(0, 0.12, depth));
}

// What a cut-out surface throws a shadow with.
void PSShadow(PSIn input)
{
    float a = SectionColor.a;
    if (SectionFlags.x > 0) a *= Albedo.Sample(AlbedoSampler, input.uv).a * (1 + 0.25 * max(0, Albedo.CalculateLevelOfDetail(AlbedoSampler, input.uv)));
    clip(a - 0.5);
}

// Finished pixels are always solid: the window blends the picture over its own background, so any alpha left
// below 1 lets that background shine through. Cut-out edges therefore go into the coverage, never into alpha.
float4 PSMain(PSIn input, out uint coverage : SV_Coverage) : SV_Target
{
    coverage = 0xFFFFFFFF;
    if (SectionFlags.y == 4)
    {
        float4 water = StillWater(input);
        water.rgb = lerp(water.rgb, HighlightColor, input.highlight * 0.55);
        Lit = input.highlight;
        return float4(ApplyFog(water.rgb, input.world), water.a);
    }
    float4 c = SectionColor;
    if (SectionFlags.z > 0)
        c = float4(MultiMaterial(input), 1);
    else if (SectionFlags.x > 0)
        c *= Albedo.Sample(AlbedoSampler, input.uv);

    if (SectionFlags.y == 1 || SectionFlags.y == 3)
    {
        // Cut out: a sharp edge, smoothed by covering only a share of the pixel's samples. The smaller the texture
        // gets, the more a thin trunk or twig is mixed with the gaps beside it, so the share is raised with the
        // mip level. Without that, trunks vanish far away and the crowns seem to float.
        // The materials of the plants on the ground say themselves where to cut (AlphaTest32), so blades keep their thin ends.
        float cut = SectionFlags.w > 0 ? 32.0 / 255 : 0.5;
        if (SectionFlags.w == 0) c.a *= 1 + 0.25 * max(0, Albedo.CalculateLevelOfDetail(AlbedoSampler, input.uv));
        c.a = saturate((c.a - cut) / max(fwidth(c.a), 0.0001) + 0.5);
        uint samples = GetRenderTargetSampleCount();
        uint covered = (uint)round(c.a * samples);
        clip((int)covered - 1);
        coverage = (1u << covered) - 1;
        c.a = 1;
    }
    else if (SectionFlags.y == 0)
    {
        c.a = 1;
    }

    // Both sides of a face are lit as the side facing the camera (leaves, thin walls).
    float3 n = normalize(input.normal);
    if (dot(n, CameraPos - input.world) < 0) n = -n;
    float3 lit;
    if (SectionFlags.w > 0)
    {
        n = normalize(input.normal);
        lit = Lighting(c.rgb * input.tint, n, Sunlight(input.world, n));
    }
    else if (SectionFlags.y == 1)
    {
        // Leaves let light through: the side away from the sun still glows, and the crown gets more sky.
        float d = dot(n, normalize(SunDir));
        float sun = (d > 0 ? d : -d * 0.6) * lerp(0.25, 1, Sunlight(input.world, d > 0 ? n : -n));
        lit = c.rgb * (sun * 0.8 * SunLight.rgb + (0.45 + 0.15 * n.y) * SkyLight.rgb);
    }
    else
    {
        lit = Lighting(c.rgb, n, Sunlight(input.world, n));
    }
    lit = lerp(lit, HighlightColor, input.highlight * 0.55);
    Lit = input.highlight;
    return float4(ApplyFog(lit, input.world), c.a);
}
