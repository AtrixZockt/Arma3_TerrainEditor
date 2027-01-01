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
    row_major float4x4 ShadowFrom[4]; // the map to each picture of the shadows, the finest first
    float4 ShadowTexel;   // metres one pixel of each covers
    float4 ShadowBias;    // how much nearer to the sun something has to be to throw a shadow, in the depth of each
    float4 Shadows;       // x whether there are any, y metres from the eye they reach, z one pixel of a picture as a share of it; w whether the ground shows its relief
    float4 SunLight;      // rgb of the sun, 1 as usual
    float4 SkyLight;      // rgb of the light from all around
};

Texture2DArray<float> ShadowMap        : register(t20);
SamplerComparisonState ShadowCompare   : register(s6);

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

// How much of the sun reaches a place: 1 all of it, less where it lies in shadow. For pixel shaders.
float Sunlight(float3 p, float3 n)
{
    float away = distance(p, CameraPos);
    if (Shadows.x < 0.5 || away >= Shadows.y) return 1;
    float grazing = 1 - saturate(dot(n, normalize(SunDir)));
    [loop] for (int i = 0; i < 4; i++)
    {
        // A little off the surface, or it would throw shadows on itself.
        float3 s = mul(float4(p + n * ShadowTexel[i] * (0.7 + 1.6 * grazing), 1), ShadowFrom[i]).xyz;
        if (any(abs(s.xy) > 1 - 6 * Shadows.z) || s.z < 0 || s.z > 0.999) continue; // beside this picture, or before or behind it
        float2 uv = s.xy * float2(0.5, -0.5) + 0.5;
        float lit = 0;
        [unroll] for (int y = -1; y <= 1; y++)
            [unroll] for (int x = -1; x <= 1; x++)
                lit += ShadowMap.SampleCmpLevelZero(ShadowCompare, float3(uv + float2(x, y) * Shadows.z, i), s.z - ShadowBias[i]);
        // Never quite dark: what stands in the shade has to be seen to work on it.
        return lerp(0.22 + 0.78 * lit / 9, 1, smoothstep(0.8, 1, away / Shadows.y));
    }
    return 1;
}

float3 Lighting(float3 albedo, float3 n, float sunlight)
{
    float sun = saturate(dot(n, normalize(SunDir))) * sunlight;
    float sky = 0.5 + 0.5 * n.y;
    return albedo * (sun * 0.85 * SunLight.rgb + (sky * 0.35 + 0.05) * SkyLight.rgb);
}
