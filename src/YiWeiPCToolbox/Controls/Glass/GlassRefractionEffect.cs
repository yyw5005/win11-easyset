using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Media3D;
using YiWeiPCToolbox.Core;

namespace YiWeiPCToolbox.Controls.Glass;

/// <summary>
/// v1.9.0 玻璃折射着色器（WPF ShaderEffect，ps_3_0，源码 Effects/GlassRefraction.fx，原创）。
/// 字节码 GlassRefraction.ps 由 CI 在 Windows 构建机上用 Windows SDK 的 fxc 编译后作为资源打进程序；
/// 本地（非 Windows）构建没有这个文件，或显卡不支持 ps_3_0、渲染出错时，<see cref="Available"/> 为 false，
/// 玻璃自动改用纯 XAML 的多层渐变方案，不会崩溃。
/// 只用于不含文字的背景层：文字永远不放进带 Effect 的元素（否则会关闭 ClearType，高 DPI 下发虚）。
/// </summary>
public sealed class GlassRefractionEffect : ShaderEffect
{
    private static PixelShader? _shader;
    private static bool _probed;
    private static bool _failed;

    /// <summary>状态说明（设置页显示，便于真机排查）。</summary>
    public static string Status { get; private set; } = "未检测";

    public static bool Available
    {
        get
        {
            Probe();
            return _shader != null && !_failed;
        }
    }

    /// <summary>着色器在运行中出错时触发（之后全部改用 XAML 方案）。</summary>
    public static event Action? Failed;

    private static void Probe()
    {
        if (_probed) return;
        _probed = true;
        try
        {
            if ((RenderCapability.Tier >> 16) < 2)
            {
                Status = "显卡渲染级别不足（软件渲染），已改用 XAML 玻璃";
                return;
            }
            if (!RenderCapability.IsPixelShaderVersionSupported(3, 0))
            {
                Status = "显卡不支持像素着色器 3.0，已改用 XAML 玻璃";
                return;
            }
            var uri = new Uri("pack://application:,,,/YiWeiPCToolbox;component/Effects/GlassRefraction.ps", UriKind.Absolute);
            System.Windows.Resources.StreamResourceInfo? info;
            try { info = Application.GetResourceStream(uri); }
            catch { info = null; }
            if (info?.Stream == null)
            {
                Status = "程序里没有折射着色器（本地构建未编译 HLSL），已改用 XAML 玻璃";
                return;
            }
            var ps = new PixelShader { ShaderRenderMode = ShaderRenderMode.HardwareOnly };
            using (info.Stream) ps.SetStreamSource(info.Stream);
            ps.Freeze();
            _shader = ps;
            PixelShader.InvalidPixelShaderEncountered += OnInvalidShader;
            Status = "折射着色器已启用（ps_3_0，硬件渲染）";
        }
        catch (Exception e)
        {
            _shader = null;
            Status = "折射着色器加载失败，已改用 XAML 玻璃：" + e.Message;
            Logger.Warn("玻璃着色器加载失败：" + e.Message);
        }
    }

    private static void OnInvalidShader(object? sender, EventArgs e)
    {
        if (_failed) return;
        _failed = true;
        Status = "折射着色器渲染出错，已改用 XAML 玻璃";
        Logger.Warn("玻璃着色器渲染出错（InvalidPixelShaderEncountered），已退回 XAML 玻璃");
        try { Application.Current?.Dispatcher.BeginInvoke(() => Failed?.Invoke()); } catch { }
    }

    public static readonly DependencyProperty InputProperty =
        RegisterPixelShaderSamplerProperty("Input", typeof(GlassRefractionEffect), 0);

    /// <summary>x 宽、y 高、z 圆角、w 边缘折射位移（单位：与设备无关的像素）。</summary>
    public static readonly DependencyProperty GeometryProperty = DependencyProperty.Register(nameof(Geometry), typeof(Point4D), typeof(GlassRefractionEffect),
        new UIPropertyMetadata(new Point4D(100, 40, 12, 6), PixelShaderConstantCallback(0)));

    /// <summary>x 折射带宽、y 中心放大量、z 色散、w 边缘光强度。</summary>
    public static readonly DependencyProperty OpticsProperty = DependencyProperty.Register(nameof(Optics), typeof(Point4D), typeof(GlassRefractionEffect),
        new UIPropertyMetadata(new Point4D(14, 0.04, 1.2, 0.8), PixelShaderConstantCallback(1)));

    /// <summary>预乘后的玻璃底色（r, g, b, a）。</summary>
    public static readonly DependencyProperty TintProperty = DependencyProperty.Register(nameof(Tint), typeof(Point4D), typeof(GlassRefractionEffect),
        new UIPropertyMetadata(new Point4D(0.4, 0.4, 0.4, 0.4), PixelShaderConstantCallback(2)));

    /// <summary>x, y 光源方向（单位向量，y 向下），z 顶部光泽强度，w 整体不透明度。</summary>
    public static readonly DependencyProperty LightProperty = DependencyProperty.Register(nameof(Light), typeof(Point4D), typeof(GlassRefractionEffect),
        new UIPropertyMetadata(new Point4D(-0.45, -0.89, 0.18, 1), PixelShaderConstantCallback(3)));

    public GlassRefractionEffect()
    {
        PixelShader = _shader;
        UpdateShaderValue(InputProperty);
        UpdateShaderValue(GeometryProperty);
        UpdateShaderValue(OpticsProperty);
        UpdateShaderValue(TintProperty);
        UpdateShaderValue(LightProperty);
    }

    public Brush Input
    {
        get => (Brush)GetValue(InputProperty);
        set => SetValue(InputProperty, value);
    }

    public Point4D Geometry
    {
        get => (Point4D)GetValue(GeometryProperty);
        set => SetValue(GeometryProperty, value);
    }

    public Point4D Optics
    {
        get => (Point4D)GetValue(OpticsProperty);
        set => SetValue(OpticsProperty, value);
    }

    public Point4D Tint
    {
        get => (Point4D)GetValue(TintProperty);
        set => SetValue(TintProperty, value);
    }

    public Point4D Light
    {
        get => (Point4D)GetValue(LightProperty);
        set => SetValue(LightProperty, value);
    }

    /// <summary>把颜色转成着色器要的预乘 float4。</summary>
    public static Point4D Premultiplied(Color c)
    {
        var a = c.A / 255.0;
        return new Point4D(c.R / 255.0 * a, c.G / 255.0 * a, c.B / 255.0 * a, a);
    }
}
