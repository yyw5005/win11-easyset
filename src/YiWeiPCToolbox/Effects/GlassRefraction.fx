// YiWeiPCToolbox v1.9.0 - liquid glass refraction pixel shader (original work, MIT).
// Compiled in CI on the Windows runner:  fxc /T ps_3_0 /E main /O3 /Fo GlassRefraction.ps GlassRefraction.fx
// Input (s0) is the element's own rendering: a rectangle filled with a snapshot of the window's
// background layer, aligned to where the glass sits. The shader bends it near the rounded edge,
// magnifies the centre slightly, splits colour a little at the rim, lays the glass tint over it,
// adds a directional edge light and a soft top sheen, and cuts the rounded shape with 1px AA.
// Text never goes through this shader (it sits in a sibling element above).
// ASCII only on purpose (fxc code page).

sampler2D Input : register(s0);

// x = width (DIP), y = height (DIP), z = corner radius (DIP), w = refraction shift at the rim (DIP)
float4 Geometry : register(c0);
// x = refraction band width (DIP), y = centre magnification (0..0.1), z = dispersion (DIP), w = edge light strength
float4 Optics : register(c1);
// premultiplied tint colour; alpha = tint coverage in the centre
float4 Tint : register(c2);
// x,y = direction towards the light (unit vector, y down), z = top sheen strength, w = overall opacity
float4 Light : register(c3);

float RoundRectSdf(float2 p, float2 halfSize, float r)
{
    float2 q = abs(p) - halfSize + r;
    return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - r;
}

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float2 size = max(Geometry.xy, float2(1.0, 1.0));
    float2 halfSize = size * 0.5;
    float r = min(Geometry.z, min(halfSize.x, halfSize.y));
    float2 p = (uv - 0.5) * size;

    float d = RoundRectSdf(p, halfSize, r);
    float mask = saturate(0.5 - d);

    // edge factor: 1 on the rim, 0 at "band" inside
    float band = max(Optics.x, 1.0);
    float edge = saturate(1.0 + d / band);
    float edge2 = edge * edge;

    // outward normal from the SDF gradient (central differences)
    float dx = RoundRectSdf(p + float2(1.0, 0.0), halfSize, r) - RoundRectSdf(p - float2(1.0, 0.0), halfSize, r);
    float dy = RoundRectSdf(p + float2(0.0, 1.0), halfSize, r) - RoundRectSdf(p - float2(0.0, 1.0), halfSize, r);
    float2 n = float2(dx, dy);
    float nl = length(n);
    n = n / max(nl, 0.0001);

    // centre magnification + edge pulls the background inwards (lens)
    float2 uvMag = 0.5 + (uv - 0.5) * (1.0 - Optics.y);
    float2 baseUv = uvMag - n * edge2 * Geometry.w / size;
    float2 disp = n * edge2 * Optics.z / size;

    float4 cg = tex2D(Input, baseUv);
    float4 cr = tex2D(Input, baseUv - disp);
    float4 cb = tex2D(Input, baseUv + disp);
    float4 col = float4(cr.r, cg.g, cb.b, cg.a);

    // tint: thinner towards the rim so the bent background shows there (clear rim, frosted centre)
    float tintA = Tint.a * (1.0 - edge2 * 0.55);
    float4 tint = Tint * (tintA / max(Tint.a, 0.0001));
    col = tint + col * (1.0 - tint.a);

    // directional edge light: the rim facing the light is bright, the opposite rim gets a weaker bounce
    float facing = saturate(dot(n, Light.xy));
    float bounce = saturate(dot(n, -Light.xy));
    float rim = saturate(1.0 + d / 1.6);
    float lightAmt = rim * (0.20 + 0.80 * facing + 0.35 * bounce) + edge2 * (0.22 * facing + 0.08 * bounce);
    lightAmt *= Optics.w;

    // soft sheen over the top part
    float sheen = Light.z * pow(saturate(1.0 - uv.y * 2.2), 2.0);

    float add = saturate(lightAmt + sheen);
    col.rgb = col.rgb + add * (1.0 - col.rgb * 0.35);
    col.a = saturate(col.a + add * 0.6);

    return col * (mask * Light.w);
}
