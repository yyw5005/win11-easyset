using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace YiWeiPCToolbox.Controls;

public enum PillTone { Neutral, Success, Caution, Critical, Accent, Info }

/// <summary>彩色小标签（Badge）。颜色取自 WPF-UI 主题资源，随深浅色自动切换。</summary>
public sealed class Pill : Border
{
    private readonly TextBlock _text = new()
    {
        FontSize = 12,
        FontWeight = FontWeights.SemiBold,
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(Pill), new PropertyMetadata("", (d, e) => ((Pill)d)._text.Text = e.NewValue as string ?? ""));

    public static readonly DependencyProperty ToneProperty = DependencyProperty.Register(
        nameof(Tone), typeof(PillTone), typeof(Pill), new PropertyMetadata(PillTone.Neutral, (d, _) => ((Pill)d).ApplyTone()));

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public PillTone Tone { get => (PillTone)GetValue(ToneProperty); set => SetValue(ToneProperty, value); }

    public Pill()
    {
        CornerRadius = new CornerRadius(10);
        Padding = new Thickness(8, 2, 8, 3);
        VerticalAlignment = VerticalAlignment.Center;
        SnapsToDevicePixels = true;
        Child = _text;
        ApplyTone();
    }

    private void ApplyTone()
    {
        var (bg, fg) = Tone switch
        {
            PillTone.Success => ("SystemFillColorSuccessBackgroundBrush", "SystemFillColorSuccessBrush"),
            PillTone.Caution => ("SystemFillColorCautionBackgroundBrush", "SystemFillColorCautionBrush"),
            PillTone.Critical => ("SystemFillColorCriticalBackgroundBrush", "SystemFillColorCriticalBrush"),
            PillTone.Accent => ("AccentFillColorDefaultBrush", "TextOnAccentFillColorPrimaryBrush"),
            PillTone.Info => ("SubtleFillColorSecondaryBrush", "AccentTextFillColorPrimaryBrush"),
            _ => ("SubtleFillColorSecondaryBrush", "TextFillColorSecondaryBrush"),
        };
        SetResourceReference(BackgroundProperty, bg);
        _text.SetResourceReference(TextBlock.ForegroundProperty, fg);
        // 边框让浅色背景在 Mica 上也清晰
        BorderThickness = new Thickness(1);
        SetResourceReference(BorderBrushProperty, Tone == PillTone.Neutral || Tone == PillTone.Info ? "ControlStrokeColorDefaultBrush" : fg);
        if (Tone is not (PillTone.Neutral or PillTone.Info))
        {
            // 边框使用半透明前景色
            BorderBrush = null;
            BorderThickness = new Thickness(0);
        }
    }
}
