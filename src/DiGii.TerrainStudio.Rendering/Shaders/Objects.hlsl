// Objects as instanced boxes (or the simple plant shape): drawn while a model is loading, when
// it cannot be read, and for every object when real models are switched off. Each instance is an
// object id into the terrain's object buffer: WRP transform, the model's box, category colour.

struct Instance
{
    float4 row0;     // axis X | translation x
    float4 row1;     // axis Y | translation y
    float4 row2;     // axis Z | translation z
    float4 color;    // category colour
    float4 bbMin;    // w = highlight
    float4 bbMax;
};

StructuredBuffer<Instance> Instances : register(t0);

static const float3 HighlightColor = float3(1.0, 0.62, 0.15);

struct VSIn
{
    float3 unit   : POSITION;  // corner of the unit cube, 0..1
    float3 normal : NORMAL;
    uint   id     : INSTANCE;
};

struct PSIn
{
    float4 pos    : SV_Position;
    float3 world  : WORLDPOS;
    float3 normal : NORMAL;
    float3 color  : COLOR;
    float3 edge   : EDGE;      // on a map: metres from the middle of the shape along its axes
    float3 half_  : HALFSIZE;
    float  lit    : LIT;       // highlighted: stays bright while the rest is dimmed
};

PSIn VSMain(VSIn input)
{
    Instance o = Instances[input.id];
    float3 local = lerp(o.bbMin.xyz, o.bbMax.xyz, input.unit);
    float3 ax = o.row0.xyz, ay = o.row1.xyz, az = o.row2.xyz;
    float3 axis = float3(length(ax), length(ay), length(az));
    float3 halfSize = (o.bbMax.xyz - o.bbMin.xyz) * 0.5 * axis;
    if (Map.x > 0)
    {
        // What was built never gets smaller than some pixels on a map. Plants and rocks do, or they would cover it.
        halfSize = max(halfSize, Map.x * Map.y * 0.5 * o.bbMax.w);
        local = (o.bbMin.xyz + o.bbMax.xyz) * 0.5 + (input.unit * 2 - 1) * halfSize / axis;
    }
    float3 t = float3(o.row0.w, o.row1.w, o.row2.w);
    float3 world = local.x * ax + local.y * ay + local.z * az + t;

    PSIn r;
    r.world = world;
    r.normal = normalize(input.normal.x * ax + input.normal.y * ay + input.normal.z * az);
    r.color = lerp(o.color.rgb, HighlightColor, o.bbMin.w);
    r.lit = o.bbMin.w;
    r.edge = (input.unit * 2 - 1) * halfSize;
    r.half_ = halfSize;
    r.pos = mul(float4(world, 1), ViewProj);
    return r;
}

float4 PSMain(PSIn input) : SV_Target
{
    if (Map.x > 0)
    {
        // Flat colour with a thin dark edge, once there is room for one.
        float2 inside = (input.half_.xz - abs(input.edge.xz)) / Map.x;
        float line_ = 1 - saturate(min(inside.x, inside.y) - 0.4);
        float room = saturate(min(input.half_.x, input.half_.z) / Map.x - 1.5);
        float3 shade = input.color * (0.85 + 0.25 * saturate(dot(normalize(input.normal), normalize(SunDir))));
        Lit = input.lit;
        return float4(ApplyDim(lerp(shade, input.color * 0.3, line_ * room * 0.8)), 1);
    }
    Lit = input.lit;
    float3 n = normalize(input.normal);
    float3 c = Lighting(input.color, n, Sunlight(input.world, n));
    return float4(ApplyFog(c, input.world), 1);
}
