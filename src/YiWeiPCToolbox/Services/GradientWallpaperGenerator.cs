namespace YiWeiPCToolbox.Services;

/// <summary>
/// 原创渐变壁纸生成器（v1.11.0 前界面上叫「Mac 风格」）：在本机按像素计算柔和的色彩光斑与层叠波浪，可输出任意分辨率（默认 4K）。
/// 这些壁纸是程序原创生成的，并非苹果公司的官方壁纸（苹果官方壁纸受版权保护，本程序不内置、不转载）。
/// 纯数学计算，无界面依赖，相同参数每次生成的结果完全一致。
/// </summary>
public static class GradientWallpaperGenerator
{
    public sealed record Palette(string Name, (byte R, byte G, byte B) SkyTop, (byte R, byte G, byte B) SkyBottom,
        (byte R, byte G, byte B)[] Blobs, (byte R, byte G, byte B)[] Waves);

    public static readonly Palette[] Palettes =
    {
        new("海湾蓝", (18, 40, 110), (70, 150, 230), new[] { ((byte)120, (byte)200, (byte)255), ((byte)60, (byte)90, (byte)220), ((byte)150, (byte)110, (byte)255) },
            new[] { ((byte)20, (byte)60, (byte)170), ((byte)40, (byte)110, (byte)220), ((byte)90, (byte)170, (byte)245), ((byte)170, (byte)220, (byte)255) }),
        new("暮光紫", (40, 20, 90), (240, 120, 120), new[] { ((byte)255, (byte)170, (byte)120), ((byte)180, (byte)70, (byte)160), ((byte)90, (byte)60, (byte)200) },
            new[] { ((byte)60, (byte)20, (byte)90), ((byte)130, (byte)40, (byte)120), ((byte)210, (byte)80, (byte)120), ((byte)250, (byte)150, (byte)130) }),
        new("晨曦橙", (255, 214, 170), (255, 140, 120), new[] { ((byte)255, (byte)230, (byte)190), ((byte)250, (byte)150, (byte)160), ((byte)255, (byte)190, (byte)120) },
            new[] { ((byte)150, (byte)60, (byte)110), ((byte)215, (byte)90, (byte)120), ((byte)245, (byte)140, (byte)130), ((byte)255, (byte)190, (byte)150) }),
        new("极光绿", (8, 20, 40), (20, 70, 90), new[] { ((byte)40, (byte)220, (byte)160), ((byte)60, (byte)120, (byte)220), ((byte)120, (byte)70, (byte)200) },
            new[] { ((byte)6, (byte)20, (byte)35), ((byte)10, (byte)40, (byte)60), ((byte)20, (byte)80, (byte)90), ((byte)40, (byte)140, (byte)120) }),
        new("薄荷青", (210, 245, 235), (120, 205, 200), new[] { ((byte)235, (byte)255, (byte)240), ((byte)110, (byte)200, (byte)220), ((byte)170, (byte)230, (byte)190) },
            new[] { ((byte)20, (byte)110, (byte)120), ((byte)40, (byte)150, (byte)150), ((byte)90, (byte)190, (byte)180), ((byte)160, (byte)225, (byte)210) }),
        new("深空蓝", (4, 8, 24), (24, 30, 70), new[] { ((byte)70, (byte)60, (byte)200), ((byte)20, (byte)120, (byte)200), ((byte)160, (byte)60, (byte)180) },
            new[] { ((byte)5, (byte)8, (byte)22), ((byte)14, (byte)20, (byte)50), ((byte)30, (byte)40, (byte)90), ((byte)60, (byte)70, (byte)140) }),
        new("沙丘金", (250, 228, 190), (230, 170, 110), new[] { ((byte)255, (byte)240, (byte)210), ((byte)240, (byte)180, (byte)120), ((byte)220, (byte)140, (byte)100) },
            new[] { ((byte)140, (byte)80, (byte)50), ((byte)190, (byte)115, (byte)70), ((byte)225, (byte)155, (byte)95), ((byte)245, (byte)200, (byte)140) }),
        new("樱花粉", (255, 230, 240), (245, 170, 200), new[] { ((byte)255, (byte)245, (byte)250), ((byte)240, (byte)150, (byte)190), ((byte)200, (byte)160, (byte)240) },
            new[] { ((byte)170, (byte)70, (byte)130), ((byte)215, (byte)110, (byte)160), ((byte)240, (byte)160, (byte)190), ((byte)250, (byte)205, (byte)220) }),
    };

    public static readonly string[] Styles = { "层峦", "流光" };

    public static string NameOf(int palette, int style) => $"{Palettes[palette].Name} · {Styles[style]}";

    /// <summary>生成 BGRA32 像素数组（宽 w，高 h，行跨度 w*4）。</summary>
    public static byte[] Render(int palette, int style, int w, int h)
    {
        var p = Palettes[palette % Palettes.Length];
        var rnd = new Random(palette * 131 + style * 17 + 7);
        var blobCount = style == 1 ? 5 : 3;
        var blobs = new (double cx, double cy, double r2, double R, double G, double B)[blobCount];
        for (var i = 0; i < blobCount; i++)
        {
            var c = p.Blobs[i % p.Blobs.Length];
            var r = style == 1 ? 0.22 + rnd.NextDouble() * 0.25 : 0.25 + rnd.NextDouble() * 0.2;
            blobs[i] = (0.1 + rnd.NextDouble() * 0.8, style == 1 ? rnd.NextDouble() : 0.05 + rnd.NextDouble() * 0.55, 2 * r * r, c.R, c.G, c.B);
        }
        if (style == 1 && blobCount > 3)
        {
            // 流光：额外的两个光斑使用波浪色，让画面更饱满
            var w0 = p.Waves[1]; var w1 = p.Waves[3];
            blobs[3] = (blobs[3].cx, blobs[3].cy, blobs[3].r2, w0.R, w0.G, w0.B);
            blobs[4] = (blobs[4].cx, blobs[4].cy, blobs[4].r2, w1.R, w1.G, w1.B);
        }
        var waveN = style == 0 ? p.Waves.Length : 0;
        var waves = new (double baseY, double A, double ph, double f)[waveN];
        double[] bases = { 0.88, 0.76, 0.64, 0.54 };
        double[] amps = { 0.05, 0.06, 0.07, 0.06 };
        for (var i = 0; i < waveN; i++)
            waves[i] = (bases[i % 4], amps[i % 4], rnd.NextDouble() * Math.PI * 2, 1.0 + rnd.NextDouble() * 0.8);
        var aspect = (double)w / h;
        var buf = new byte[w * h * 4];
        Parallel.For(0, h, y =>
        {
            var v = (double)y / h;
            var noise = new Random(y * 7919 + palette * 31 + style);
            var row = y * w * 4;
            for (var x = 0; x < w; x++)
            {
                var u = (double)x / w;
                // 天空：竖向渐变（流光风格带一点斜向）
                var t = style == 1 ? Math.Clamp(0.7 * v + 0.3 * u, 0, 1) : v;
                double R = p.SkyTop.R + (p.SkyBottom.R - p.SkyTop.R) * t;
                double G = p.SkyTop.G + (p.SkyBottom.G - p.SkyTop.G) * t;
                double B = p.SkyTop.B + (p.SkyBottom.B - p.SkyTop.B) * t;
                foreach (var b in blobs)
                {
                    var dx = (u - b.cx) * aspect;
                    var dy = v - b.cy;
                    var k = Math.Exp(-(dx * dx + dy * dy) / b.r2) * 0.75;
                    R += (b.R - R) * k; G += (b.G - G) * k; B += (b.B - B) * k;
                }
                for (var i = waveN - 1; i >= 0; i--)
                {
                    var wv = waves[i];
                    var yy = wv.baseY + wv.A * Math.Sin(u * wv.f * Math.PI * 2 / 1.6 + wv.ph) + wv.A * 0.4 * Math.Sin(u * wv.f * 2.3 * Math.PI + wv.ph * 1.7);
                    var edge = (v - yy) * h;
                    if (edge < 0)
                    {
                        // 波浪上方的柔和阴影
                        var sh = Math.Exp(edge / (h * 0.02)) * 0.18;
                        R *= 1 - sh; G *= 1 - sh; B *= 1 - sh;
                    }
                    var cov = Math.Clamp(edge + 0.5, 0, 1);
                    if (cov <= 0) continue;
                    var c = p.Waves[i];
                    var c2 = p.Waves[Math.Max(i - 1, 0)];
                    var g = Math.Clamp((v - yy) / 0.35, 0, 1);
                    double cr = c.R * (1 - g) + (c2.R * 0.6 + c.R * 0.4) * g;
                    double cg = c.G * (1 - g) + (c2.G * 0.6 + c.G * 0.4) * g;
                    double cb = c.B * (1 - g) + (c2.B * 0.6 + c.B * 0.4) * g;
                    var rim = Math.Exp(-Math.Abs(edge) / (h * 0.004)) * 0.25;
                    cr += (255 - cr) * rim; cg += (255 - cg) * rim; cb += (255 - cb) * rim;
                    R = R * (1 - cov) + cr * cov; G = G * (1 - cov) + cg * cov; B = B * (1 - cov) + cb * cov;
                }
                // 轻微抖动，避免大面积渐变出现色带
                var d = noise.NextDouble() * 2.4 - 1.2;
                var o = row + x * 4;
                buf[o] = (byte)Math.Clamp(B + d, 0, 255);
                buf[o + 1] = (byte)Math.Clamp(G + d, 0, 255);
                buf[o + 2] = (byte)Math.Clamp(R + d, 0, 255);
                buf[o + 3] = 255;
            }
        });
        return buf;
    }
}
