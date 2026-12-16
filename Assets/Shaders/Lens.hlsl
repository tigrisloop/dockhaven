// Dockhaven glass lens (pixel shader 2.0, so WPF can also run it in software). Input: the screen behind the dock.
// The edges of the dock bend what is behind them toward the inside (a lens), split the colours slightly
// (chromatic aberration), get a thin bright rim, and the whole piece gets a dark veil so icons and text stay readable.
sampler2D input : register(s0);
float4 P0 : register(c0); // width, height in pixels, corner radius, edge band width
float4 P1 : register(c1); // refraction pixels, aberration pixels, highlight 0..1, veil alpha 0..1
float4 V  : register(c2); // veil colour (rgb)

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float2 size = P0.xy;
    float2 p = uv * size - size * 0.5;
    float2 q = abs(p) - (size * 0.5 - P0.z);
    float2 outside = max(q, 0);
    float d = length(outside) + min(max(q.x, q.y), 0) - P0.z;      // negative inside, 0 on the edge
    float edge = 1 - saturate(-d / max(P0.w, 1));                    // 1 on the edge, 0 deeper than the band
    float2 axis = (q.x > q.y) ? float2(1, 0) : float2(0, 1);
    float2 dir = (dot(outside, outside) > 0) ? normalize(outside) : axis;
    float2 toward = -dir * float2((p.x < 0) ? -1 : 1, (p.y < 0) ? -1 : 1); // pointing to the inside
    float e2 = edge * edge;
    float2 step = toward * e2 / size;
    float r = tex2D(input, uv + step * (P1.x + P1.y)).r;
    float g = tex2D(input, uv + step * P1.x).g;
    float b = tex2D(input, uv + step * max(P1.x - P1.y, 0)).b;
    float3 color = float3(r, g, b);
    color = lerp(color, V.rgb, P1.w);
    float rim = saturate(1 - abs(d + 1.5) / 1.5) * P1.z;
    float glow = e2 * edge * 0.18 * P1.z;
    color = saturate(color + rim * 0.55 + glow);
    return float4(color, 1);
}
