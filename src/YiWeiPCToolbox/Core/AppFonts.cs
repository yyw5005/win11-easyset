using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace YiWeiPCToolbox.Core;

/// <summary>
/// 界面字体（v1.5.1）。
/// • 正文：HarmonyOS Sans SC（华为，《HarmonyOS Sans Fonts License Agreement》允许随软件嵌入、捆绑、再分发未修改的字体文件，
///   要求在软件中显著声明使用了该字体、保留许可协议、不得修改、不得单独分发）。只内嵌 Regular 与 Medium 两个字重。
/// • 标题：用户选的「钉钉进步体」的法律声明禁止未经授权「上传、发布、转载」字体文件，不能随程序分发；
///   所以本机已安装钉钉进步体时优先用它，否则使用风格相近的开源字体「得意黑 Smiley Sans」（SIL OFL 1.1，可随软件分发）。
/// • 回退：Segoe UI Variable / Segoe UI / 微软雅黑 UI（系统自带）。
/// 许可证文本：Assets/Fonts/HarmonyOS-Sans-LICENSE.txt、Assets/Fonts/SmileySans-OFL.txt；「设置 → 关于」里有显著声明。
/// </summary>
public static class AppFonts
{
    private static readonly Uri Base = new("pack://application:,,,/");

    public static readonly FontFamily Ui = new(Base, "./Assets/Fonts/#HarmonyOS Sans SC, Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI");

    public static readonly FontFamily Display = new(Base, "钉钉进步体, DingTalk JinBuTi, ./Assets/Fonts/#Smiley Sans Oblique, ./Assets/Fonts/#Smiley Sans, ./Assets/Fonts/#HarmonyOS Sans SC, Microsoft YaHei UI");

    public const string Notice = "界面正文字体：HarmonyOS Sans SC（© 华为终端有限公司，按 HarmonyOS Sans Fonts License Agreement 随软件分发，未作修改）。"
        + "标题字体：得意黑 Smiley Sans（© atelierAnchor，SIL Open Font License 1.1）；本机装有钉钉进步体时优先使用本机字体（程序不附带钉钉进步体）。";

    /// <summary>在创建任何窗口之前调用：全局默认字体、文字渲染方式。</summary>
    public static void Apply(Application app)
    {
        try
        {
            TextElement.FontFamilyProperty.OverrideMetadata(typeof(TextElement), new FrameworkPropertyMetadata(Ui));
            TextBlock.FontFamilyProperty.OverrideMetadata(typeof(TextBlock), new FrameworkPropertyMetadata(Ui));
            Control.FontFamilyProperty.OverrideMetadata(typeof(Window), new FrameworkPropertyMetadata(Ui));
        }
        catch (Exception e) { Logger.Warn("设置界面字体失败：" + e.Message); }
        app.Resources["UiFont"] = Ui;
        app.Resources["DisplayFont"] = Display;
        app.Resources["NumberFont"] = Ui;
    }
}
