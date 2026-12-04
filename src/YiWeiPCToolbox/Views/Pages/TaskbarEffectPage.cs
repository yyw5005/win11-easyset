using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Services;
using YiWeiPCToolbox.Tweaks;
using YiWeiPCToolbox.ViewModels;
using Wpf.Ui.Controls;
using static YiWeiPCToolbox.Views.UiKit;
using TextBlock = System.Windows.Controls.TextBlock;

namespace YiWeiPCToolbox.Views.Pages;

/// <summary>任务栏透明效果（自行实现，原理见 TaskbarService）。</summary>
public sealed class TaskbarEffectPage : ToolPage
{
    private readonly List<System.Windows.Controls.RadioButton> _modes = new();
    private readonly Slider _alpha = new() { Minimum = 0, Maximum = 255, Width = 240, TickFrequency = 1, IsSnapToTickEnabled = true };
    private readonly TextBlock _alphaText = Caption("");
    private readonly ComboBox _color = new() { MinWidth = 160 };
    private readonly Border _preview = new() { Width = 120, Height = 28, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1) };
    private readonly TextBlock _state = Caption("");
    private readonly Wpf.Ui.Controls.ToggleSwitch _autostart = new();
    private bool _suppress;

    private static readonly (string Name, uint Rgb)[] Colors =
    {
        ("黑色", 0x000000), ("白色", 0xFFFFFF), ("深蓝", 0x1E3A8A), ("紫色", 0x5B21B6), ("深灰", 0x1F2937), ("墨绿", 0x064E3B),
    };

    public TaskbarEffectPage() : base("任务栏透明", Glyphs.Taskbar, "让任务栏变成全透明、亚克力模糊、毛玻璃或自定义颜色（支持多显示器）")
    {
        Add(Info("使用前请了解", "资源管理器会不断重置任务栏外观，所以效果只在本程序运行期间有效：关闭主窗口后程序会缩到右下角托盘继续保持效果；" +
                          "也可以打开下方「开机自动启动到托盘」。Windows 11 22H2 及以后的新任务栏由 XAML 绘制，部分版本上效果可能不完整或无效（未在 24H2 真机验证）。",
            InfoBarSeverity.Warning));

        Add(Section("效果"));
        var modes = new[] { TaskbarMode.Default, TaskbarMode.Clear, TaskbarMode.Acrylic, TaskbarMode.Blur, TaskbarMode.Tinted };
        var descs = new Dictionary<TaskbarMode, string>
        {
            [TaskbarMode.Default] = "不做任何修改，由 Windows 自己绘制",
            [TaskbarMode.Clear] = "完全透明，只保留图标",
            [TaskbarMode.Acrylic] = "半透明 + 高斯模糊（与开始菜单相同的质感），可设置颜色与透明度",
            [TaskbarMode.Blur] = "经典毛玻璃模糊",
            [TaskbarMode.Tinted] = "纯色 + 自定义透明度，不模糊",
        };
        var panel = new StackPanel();
        foreach (var m in modes)
        {
            var rb = new System.Windows.Controls.RadioButton { GroupName = "tbmode", Tag = m, Content = TaskbarService.ModeText(m), MinWidth = 0, FontWeight = FontWeights.SemiBold };
            rb.Checked += (_, _) => { if (!_suppress) Apply(); };
            _modes.Add(rb);
            panel.Children.Add(Stack(rb, Caption("　　" + descs[m])));
            ((FrameworkElement)panel.Children[^1]).Margin = new Thickness(0, 0, 0, 8);
        }
        Add(Card(panel, padding: new Thickness(20, 16, 20, 8)));

        Add(Section("颜色与透明度（亚克力 / 纯色模式）"));
        foreach (var c in Colors) _color.Items.Add(c.Name);
        _color.SelectionChanged += (_, _) => { if (!_suppress) Apply(); };
        _alpha.ValueChanged += (_, _) => { _alphaText.Text = $"不透明度 {_alpha.Value * 100 / 255:0}%"; if (!_suppress) Apply(); };
        _preview.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        Add(Card(Wrap(Row(Caption("颜色　"), _color), Row(Caption("　　不透明度　"), _alpha, _alphaText), Row(Caption("　　预览　"), _preview)), padding: new Thickness(20, 12, 20, 12)));
        Add(_state);

        Add(Section("后台运行"));
        _autostart.Click += async (_, _) => await ToggleAutostartAsync();
        Add(SettingRow(Glyphs.PowerButton, "开机自动启动到托盘", "登录 Windows 后自动在后台启动本程序（只显示托盘图标），保持任务栏效果。使用「最高权限」的计划任务实现。", _autostart));

        Add(Section("系统透明效果"));
        var t = TweakCatalog.Find("appearance.transparency");
        if (t != null)
        {
            var vm = new TweakItemViewModel(t);
            var cc = new ContentControl { Content = vm };
            cc.SetResourceReference(ContentControl.ContentTemplateProperty, "TweakCardTemplate");
            Add(cc);
            _ = vm.LoadAsync();
        }
        Add(Caption("「透明效果」是 Windows 自带的开关，控制窗口、开始菜单与任务栏的半透明材质；关闭后上面的亚克力 / 毛玻璃效果也可能失效。"));
    }

    protected override Task OnFirstShownAsync()
    {
        Load();
        return Task.CompletedTask;
    }

    private void Load()
    {
        _suppress = true;
        var s = AppSettings.Current;
        var mode = Enum.TryParse<TaskbarMode>(s.TaskbarMode, true, out var m) ? m : TaskbarMode.Default;
        foreach (var rb in _modes) rb.IsChecked = (TaskbarMode)rb.Tag == mode;
        var rgb = s.TaskbarColor & 0xFFFFFF;
        var idx = Array.FindIndex(Colors, c => c.Rgb == rgb);
        _color.SelectedIndex = idx < 0 ? 0 : idx;
        _alpha.Value = (s.TaskbarColor >> 24) & 0xFF;
        _alphaText.Text = $"不透明度 {_alpha.Value * 100 / 255:0}%";
        _autostart.IsChecked = TaskbarService.IsAutoStartEnabledSync();
        UpdatePreview();
        UpdateState();
        _suppress = false;
    }

    private void UpdatePreview()
    {
        var c = Colors[Math.Max(0, _color.SelectedIndex)].Rgb;
        _preview.Background = new SolidColorBrush(Color.FromArgb((byte)_alpha.Value, (byte)(c >> 16), (byte)(c >> 8), (byte)c));
    }

    private void UpdateState()
    {
        _state.Text = TaskbarService.IsRunning
            ? $"当前：{TaskbarService.ModeText(Enum.Parse<TaskbarMode>(AppSettings.Current.TaskbarMode, true))}（正在保持，关闭主窗口会缩到托盘）"
            : "当前：系统默认";
    }

    private void Apply()
    {
        var mode = _modes.FirstOrDefault(r => r.IsChecked == true)?.Tag as TaskbarMode? ?? TaskbarMode.Default;
        var c = Colors[Math.Max(0, _color.SelectedIndex)].Rgb;
        var s = AppSettings.Current;
        s.TaskbarMode = mode.ToString();
        s.TaskbarColor = ((uint)_alpha.Value << 24) | c;
        s.Save();
        UpdatePreview();
        try
        {
            if (mode == TaskbarMode.Default)
            {
                TaskbarService.Stop();
                if (!s.KeepInTray) TrayIcon.Hide();
            }
            else
            {
                TaskbarService.Start();
                TrayIcon.Show();
            }
        }
        catch (Exception e) { Shell.ShowError("任务栏效果", e); }
        UpdateState();
    }

    private async Task ToggleAutostartAsync()
    {
        var on = _autostart.IsChecked == true;
        try
        {
            await TaskbarService.SetAutoStartAsync(on);
            Shell.Toast.Success("开机自动启动", on ? "已开启：登录后会自动在托盘运行" : "已关闭");
        }
        catch (Exception e)
        {
            Shell.ShowError("开机自动启动", e);
        }
        _suppress = true;
        _autostart.IsChecked = TaskbarService.IsAutoStartEnabledSync();
        _suppress = false;
    }
}
