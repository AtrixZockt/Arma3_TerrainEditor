// Move, rotate and scale handles: flat colours, shaded a little by how a face turns to the camera,
// drawn over everything at a constant size on screen.

cbuffer Handle : register(b2)
{
    row_major float4x4 World;
    float4 HandleColor;
};

struct VSIn
{
    float3 pos    : POSITION;
    float3 normal : NORMAL;
};

struct PSIn
{
    float4 pos    : SV_Position;
    float3 world  : WORLDPOS;
    float3 normal : NORMAL;
};

PSIn VSMain(VSIn input)
{
    PSIn r;
    float4 w = mul(float4(input.pos, 1), World);
    r.world = w.xyz;
    r.normal = mul(float4(input.normal, 0), World).xyz;
    r.pos = mul(w, ViewProj);
    return r;
}

float4 PSMain(PSIn input) : SV_Target
{
    float3 n = normalize(input.normal);
    float3 v = normalize(CameraPos - input.world);
    float shade = 0.62 + 0.38 * abs(dot(n, v));
    return float4(HandleColor.rgb * shade, HandleColor.a);
}
