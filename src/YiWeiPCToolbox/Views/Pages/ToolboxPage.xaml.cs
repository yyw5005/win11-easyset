using System.Windows;
using System.Windows.Controls;
using YiWeiPCToolbox.Services;

namespace YiWeiPCToolbox.Views.Pages;

public partial class ToolboxPage : Page, IHighlightable
{
    public ToolboxPage()
    {
        InitializeComponent();
        ToolsList.ItemsSource = ToolboxService.SystemTools;
        FoldersList.ItemsSource = ToolboxService.SpecialFolders;
    }

    private void OnToolClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not ToolEntry t) return;
        try { t.Open(); }
        catch (Exception ex) { Shell.ShowError(t.Title, ex); }
    }

    private void OnHostsClick(object sender, RoutedEventArgs e) => Shell.Navigate(typeof(NetworkPage), "hosts");

    private static void Copy(string text, string name)
    {
        try
        {
            Clipboard.SetText(text);
            Shell.Toast.Success("已复制", $"{name} 地址已复制，请粘贴到浏览器地址栏打开。");
        }
        catch (Exception ex)
        {
            Shell.ShowError("复制失败", ex);
        }
    }

    private void OnCopyEdge(object sender, RoutedEventArgs e) => Copy("edge://flags/#enable-force-dark", "Edge");
    private void OnCopyChrome(object sender, RoutedEventArgs e) => Copy("chrome://flags/#enable-force-dark", "Chrome");

    public void Highlight(string id)
    {
        if (id != "darkweb") return;
        DarkWebCard.BringIntoView();
        DarkWebCard.SetResourceReference(Border.BorderBrushProperty, "AccentFillColorDefaultBrush");
        DarkWebCard.BorderThickness = new Thickness(2);
        _ = Task.Delay(2400).ContinueWith(_ => Dispatcher.BeginInvoke(() =>
        {
            DarkWebCard.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
            DarkWebCard.BorderThickness = new Thickness(1);
        }));
    }
}
