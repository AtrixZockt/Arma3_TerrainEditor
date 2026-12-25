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

cbuffer Section : register(b1)
{
    float4 SectionColor;   // multiplies the texture; the whole colour where there is none
    float4 SectionFlags;   // x textured, y alpha mode (0 opaque, 1 cut out, 2 blended), z multi material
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
};

PSIn VSMain(VSIn input)
{
    Instance o = Instances[input.id];
    float3 ax = o.row0.xyz, ay = o.row1.xyz, az = o.row2.xyz;
    float3 t = float3(o.row0.w, o.row1.w, o.row2.w);
    float3 world = input.pos.x * ax + input.pos.y * ay + input.pos.z * az + t;

    PSIn r;
    r.world = world;
    r.normal = input.normal.x * ax + input.normal.y * ay + input.normal.z * az;
    r.uv = input.uv;
    r.uv1 = input.uv1;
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

// Finished pixels are always solid: the window blends the picture over its own background, so any alpha left
// below 1 lets that background shine through. Cut-out edges therefore go into the coverage, never into alpha.
float4 PSMain(PSIn input, out uint coverage : SV_Coverage) : SV_Target
{
    coverage = 0xFFFFFFFF;
    float4 c = SectionColor;
    if (SectionFlags.z > 0)
        c = float4(MultiMaterial(input), 1);
    else if (SectionFlags.x > 0)
        c *= Albedo.Sample(AlbedoSampler, input.uv);

    if (SectionFlags.y == 1)
    {
        // Cut out: a sharp edge, smoothed by covering only a share of the pixel's samples. The smaller the texture
        // gets, the more a thin trunk or twig is mixed with the gaps beside it, so the share is raised with the
        // mip level. Without that, trunks vanish far away and the crowns seem to float.
        c.a *= 1 + 0.25 * max(0, Albedo.CalculateLevelOfDetail(AlbedoSampler, input.uv));
        c.a = saturate((c.a - 0.5) / max(fwidth(c.a), 0.0001) + 0.5);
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
    if (SectionFlags.y == 1)
    {
        // Leaves let light through: the side away from the sun still glows, and the crown gets more sky.
        float d = dot(n, normalize(SunDir));
        float sun = d > 0 ? d : -d * 0.6;
        lit = c.rgb * (sun * 0.8 + 0.45 + 0.15 * n.y);
    }
    else
    {
        lit = Lighting(c.rgb, n);
    }
    lit = lerp(lit, HighlightColor, input.highlight * 0.55);
    return float4(ApplyFog(lit, input.world), c.a);
}
