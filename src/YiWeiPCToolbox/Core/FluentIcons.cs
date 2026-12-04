using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Wpf.Ui.Controls;

namespace YiWeiPCToolbox;

/// <summary>
/// v1.5.1 统一图标：功能图标块、页面标题图标改用 Fluent UI System Icons（微软开源 MIT 图标库，WPF-UI 已内置，Win10 / Win11 显示一致），
/// 同一线宽、同一圆角风格。这里把旧代码里的 Segoe Fluent Icons 字形码映射到同义的 Fluent 图标；没有映射的仍用系统图标字体显示。
/// 小按钮里的内联图标继续用 Segoe Fluent Icons（与系统控件一致）。
/// </summary>
public static class FluentIcons
{
    private static readonly Dictionary<char, SymbolRegular> Map = new()
    {
        ['\uE80F'] = SymbolRegular.Home24,
        ['\uE8B7'] = SymbolRegular.Folder24,
        ['\uE838'] = SymbolRegular.FolderOpen24,
        ['\uEC50'] = SymbolRegular.Folder24,
        ['\uE7C4'] = SymbolRegular.PanelBottom20,
        ['\uE771'] = SymbolRegular.PaintBrush24,
        ['\uE790'] = SymbolRegular.Color24,
        ['\uE706'] = SymbolRegular.BrightnessHigh24,
        ['\uE72E'] = SymbolRegular.LockClosed24,
        ['\uE713'] = SymbolRegular.Settings24,
        ['\uE895'] = SymbolRegular.ArrowSync24,
        ['\uE7FC'] = SymbolRegular.Games24,
        ['\uEA18'] = SymbolRegular.Shield24,
        ['\uE7E8'] = SymbolRegular.Power24,
        ['\uE912'] = SymbolRegular.Wrench24,
        ['\uE7B8'] = SymbolRegular.Box24,
        ['\uE719'] = SymbolRegular.BuildingShop24,
        ['\uE896'] = SymbolRegular.ArrowDownload24,
        ['\uE8FD'] = SymbolRegular.TextBulletListLtr24,
        ['\uEA99'] = SymbolRegular.Broom24,
        ['\uE968'] = SymbolRegular.Globe24,
        ['\uE774'] = SymbolRegular.Globe24,
        ['\uE839'] = SymbolRegular.PlugConnected24,
        ['\uE701'] = SymbolRegular.Wifi124,
        ['\uE90F'] = SymbolRegular.Wrench24,
        ['\uE81C'] = SymbolRegular.History24,
        ['\uE721'] = SymbolRegular.Search24,
        ['\uE946'] = SymbolRegular.Info24,
        ['\uE7BA'] = SymbolRegular.Warning24,
        ['\uE783'] = SymbolRegular.ErrorCircle24,
        ['\uE930'] = SymbolRegular.CheckmarkCircle24,
        ['\uE8FB'] = SymbolRegular.Checkmark24,
        ['\uE711'] = SymbolRegular.Dismiss24,
        ['\uE72C'] = SymbolRegular.ArrowClockwise24,
        ['\uE7A7'] = SymbolRegular.ArrowUndo24,
        ['\uE74D'] = SymbolRegular.Delete24,
        ['\uE768'] = SymbolRegular.Play24,
        ['\uE769'] = SymbolRegular.Pause24,
        ['\uE71A'] = SymbolRegular.Stop24,
        ['\uEEA1'] = SymbolRegular.DeveloperBoard24,
        ['\uEEA0'] = SymbolRegular.Memory16,
        ['\uEDA2'] = SymbolRegular.HardDrive20,
        ['\uE7F4'] = SymbolRegular.Desktop24,
        ['\uE9D9'] = SymbolRegular.Pulse24,
        ['\uEC4A'] = SymbolRegular.TopSpeed24,
        ['\uE917'] = SymbolRegular.Clock24,
        ['\uE777'] = SymbolRegular.ArrowCounterclockwise24,
        ['\uE8A7'] = SymbolRegular.Open24,
        ['\uE8C8'] = SymbolRegular.Copy24,
        ['\uE70F'] = SymbolRegular.Edit24,
        ['\uE8B5'] = SymbolRegular.ArrowImport24,
        ['\uEDE1'] = SymbolRegular.ArrowExport24,
        ['\uE74E'] = SymbolRegular.Save24,
        ['\uE9D5'] = SymbolRegular.TaskListLtr24,
        ['\uE71B'] = SymbolRegular.Link24,
        ['\uEC7A'] = SymbolRegular.Code24,
        ['\uE943'] = SymbolRegular.Code24,
        ['\uE756'] = SymbolRegular.WindowConsole20,
        ['\uEA80'] = SymbolRegular.Lightbulb24,
        ['\uE8EC'] = SymbolRegular.Tag24,
        ['\uE71C'] = SymbolRegular.Filter24,
        ['\uE76C'] = SymbolRegular.ChevronRight24,
        ['\uE712'] = SymbolRegular.MoreHorizontal24,
        ['\uE962'] = SymbolRegular.CursorClick24,
        ['\uE789'] = SymbolRegular.Megaphone24,
        ['\uE91C'] = SymbolRegular.Alert24,
        ['\uEA8F'] = SymbolRegular.Alert24,
        ['\uE7EF'] = SymbolRegular.ShieldPerson20,
        ['\uE8D7'] = SymbolRegular.Key24,
        ['\uE8AD'] = SymbolRegular.ArrowRight24,
        ['\uEA86'] = SymbolRegular.PuzzlePiece24,
        ['\uE718'] = SymbolRegular.Pin24,
        ['\uE890'] = SymbolRegular.Eye24,
        ['\uED1A'] = SymbolRegular.EyeOff24,
        ['\uE945'] = SymbolRegular.Flash24,
        ['\uE83F'] = SymbolRegular.Battery524,
        ['\uE772'] = SymbolRegular.Laptop24,
        ['\uE8EF'] = SymbolRegular.Calculator24,
        ['\uE95E'] = SymbolRegular.HeartPulse24,
        ['\uE99A'] = SymbolRegular.Bot24,
        ['\uE8F1'] = SymbolRegular.Library24,
        ['\uE8D8'] = SymbolRegular.ArrowSyncOff16,
        ['\uE753'] = SymbolRegular.Cloud24,
        ['\uE7C1'] = SymbolRegular.Flag24,
        ['\uE715'] = SymbolRegular.Mail24,
        ['\uE9CE'] = SymbolRegular.QuestionCircle24,
        ['\uECA5'] = SymbolRegular.Apps24,
        ['\uE77B'] = SymbolRegular.Person24,
        ['\uE716'] = SymbolRegular.People24,
        ['\uE899'] = SymbolRegular.Emoji24,
        ['\uED15'] = SymbolRegular.PersonFeedback24,
        ['\uE71D'] = SymbolRegular.Apps24,
        ['\uE819'] = SymbolRegular.Rocket24,
        ['\uE928'] = SymbolRegular.Fingerprint24,
        ['\uE78A'] = SymbolRegular.Cut24,
        ['\uE8CB'] = SymbolRegular.ArrowSort24,
        ['\uE710'] = SymbolRegular.Add24,
        ['\uE9CA'] = SymbolRegular.Temperature24,
        ['\uE8F2'] = SymbolRegular.Megaphone24,
        ['\uE977'] = SymbolRegular.Print24,
        ['\uE915'] = SymbolRegular.VideoClip24,
        ['\uE898'] = SymbolRegular.ArrowUpload24,
        ['\uE7B5'] = SymbolRegular.Settings24,
        ['\uE770'] = SymbolRegular.Desktop24,
        ['\uE73E'] = SymbolRegular.CheckboxChecked24,
        ['\uE734'] = SymbolRegular.Star24,
    };

    public static SymbolRegular? FromGlyph(string? glyph) =>
        !string.IsNullOrEmpty(glyph) && glyph.Length == 1 && Map.TryGetValue(glyph[0], out var s) ? s : null;

    /// <summary>生成图标元素：有对应 Fluent 图标时用 SymbolIcon，否则用系统图标字体。前景色用资源键（随主题变化）。</summary>
    public static FrameworkElement Create(string glyph, double size, string brushKey = "AccentTextFillColorPrimaryBrush", bool filled = false)
    {
        FrameworkElement e;
        if (FromGlyph(glyph) is { } sym)
        {
            var icon = new SymbolIcon { Symbol = sym, FontSize = size, Filled = filled };
            icon.SetResourceReference(Control.ForegroundProperty, brushKey);
            e = icon;
        }
        else
        {
            var t = new System.Windows.Controls.TextBlock { Text = glyph, FontSize = size * 0.92, FontFamily = new FontFamily(Glyphs.FontFamily) };
            t.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, brushKey);
            e = t;
        }
        e.HorizontalAlignment = HorizontalAlignment.Center;
        e.VerticalAlignment = VerticalAlignment.Center;
        return e;
    }

    public static FrameworkElement Create(string glyph, double size, Brush brush, bool filled = false)
    {
        var e = Create(glyph, size, "AccentTextFillColorPrimaryBrush", filled);
        if (e is Control c) c.Foreground = brush; else if (e is System.Windows.Controls.TextBlock t) t.Foreground = brush;
        return e;
    }
}
