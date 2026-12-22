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
};

PSIn VSMain(VSIn input)
{
    Instance o = Instances[input.id];
    float3 local = lerp(o.bbMin.xyz, o.bbMax.xyz, input.unit);
    float3 ax = o.row0.xyz, ay = o.row1.xyz, az = o.row2.xyz;
    float3 t = float3(o.row0.w, o.row1.w, o.row2.w);
    float3 world = local.x * ax + local.y * ay + local.z * az + t;

    PSIn r;
    r.world = world;
    r.normal = normalize(input.normal.x * ax + input.normal.y * ay + input.normal.z * az);
    r.color = lerp(o.color.rgb, HighlightColor, o.bbMin.w);
    r.pos = mul(float4(world, 1), ViewProj);
    return r;
}

float4 PSMain(PSIn input) : SV_Target
{
    float3 c = Lighting(input.color, normalize(input.normal));
    return float4(ApplyFog(c, input.world), 1);
}
