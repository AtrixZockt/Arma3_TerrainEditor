// Shared by every DiGii Terrain Studio shader. World axes are Arma's: X east, Y up, Z north.
// Matrices are uploaded from System.Numerics (row vectors): mul(float4(p, 1), M).

cbuffer Frame : register(b0)
{
    row_major float4x4 ViewProj;
    float3 CameraPos;     float Time;
    float3 SunDir;        float HeightCell;      // SunDir points towards the sun
    float2 HeightTexSize; float TerrainSize;     float SeaLevel;
    float4 SatGrid;       // x first tile west, y first tile north, z tile step, w tile world size
    float4 SatInfo;       // x columns, y rows, z has satellite, w show grid
    float4 FogColor;      // rgb, a = density per metre
    float4 Cursor;        // xyz world position, w radius (0 = hidden)
    float4 Options;       // x object draw distance, y water alpha, z skirt depth, w fog start (m)
    float4 Map;           // x metres per pixel of a map (0: perspective), y smallest shape (pixels), z contour step (0: none), w ground: 0 satellite, 1 height, 2 slope, 3 surfaces, 4 their pictures
    float4 Ramp[12];      // colours of heights (m) or slopes (degrees): rgb, value
    float4 SurfaceMap;    // x pixels per side, y metres per pixel, z metres one surface picture covers
    float4 SurfaceColour[64]; // rgb, a = has a picture
    float4 SatelliteColour[64]; // rgb of a surface in the satellite picture; a = known
    float4 Painted;       // x: the satellite picture takes on what was painted; y: ground as in the game, z and w: metres from the eye to which surfaces show fully and at all
    float4 Dim;           // x how far what is not highlighted is darkened, 0 to 1
};

// Set by the shaders of objects for those that stay bright.
static float Lit = 0;

float3 ApplyDim(float3 color)
{
    if (Dim.x <= 0 || Lit > 0) return color;
    float grey = dot(color, float3(0.299, 0.587, 0.114));
    return lerp(color, lerp(grey.xxx, color, 0.6) * 0.34, Dim.x);
}

float3 ApplyFog(float3 color, float3 worldPos)
{
    float d = max(distance(worldPos, CameraPos) - Options.w, 0);
    float f = 1.0 - exp(-d * FogColor.a);
    return ApplyDim(lerp(color, FogColor.rgb, saturate(f)));
}

float3 Lighting(float3 albedo, float3 n)
{
    float sun = saturate(dot(n, normalize(SunDir)));
    float sky = 0.5 + 0.5 * n.y;
    return albedo * (sun * 0.85 + sky * 0.35 + 0.05);
}
