using System.Windows;
using System.Windows.Controls;
using WpfApp1.Services;

namespace WpfApp1.Views;

public partial class UrlCodecPage : Page
{
    public UrlCodecPage()
    {
        InitializeComponent();
    }

    private void BtnBack_Click(object sender, RoutedEventArgs e) => NavigationService.GoBack();

    private void TxtInput_TextChanged(object sender, TextChangedEventArgs e) => TxtOutput.Clear();

    private void BtnEncode_Click(object sender, RoutedEventArgs e) =>
        TxtOutput.Text = Uri.EscapeDataString(TxtInput.Text);

    private void BtnDecode_Click(object sender, RoutedEventArgs e) =>
        TxtOutput.Text = Uri.UnescapeDataString(TxtInput.Text);

    private void BtnClear_Click(object sender, RoutedEventArgs e)
    {
        TxtInput.Clear();
        TxtInput.Focus();
    }

    private void BtnCopy_Click(object sender, RoutedEventArgs e)
    {
        if (TxtOutput.Text.Length == 0)
        {
            ToastService.Show(this, "请先编码或解码");
            return;
        }

        try
        {
            Clipboard.SetText(TxtOutput.Text);
            ToastService.Show(this, "已复制转换结果");
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            ToastService.Show(this, "剪贴板暂时不可用，请稍后重试");
        }
    }
}
