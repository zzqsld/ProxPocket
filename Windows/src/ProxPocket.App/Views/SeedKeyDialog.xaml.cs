using System.Windows;
using ProxPocket.Core.Services;

namespace ProxPocket.App.Views;

/// <summary>
/// 「知一求全」输入弹窗：密钥（12 位 hex）+ 块号 + A/B 类型。
/// 校验不通过时留在弹窗里红字提示，确认后通过 <see cref="SeedKey"/> / <see cref="SeedBlock"/> 取值。
/// </summary>
public partial class SeedKeyDialog : Window
{
    public SeedKeyDialog()
    {
        InitializeComponent();
    }

    public string SeedKey { get; private set; } = "";
    public int SeedBlock { get; private set; }
    public bool IsKeyB => KeyBCheck.IsChecked == true;

    /// <summary>预填（比如把「附加密钥」里的值带过来），块号默认 0。</summary>
    public void Preset(string? key, int block = 0)
    {
        var normalized = HexUtil.Normalize(key);
        KeyBox.Text = normalized;
        BlockBox.Text = block.ToString();
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        var key = HexUtil.Normalize(KeyBox.Text);
        if (key.Length != 12)
        {
            ErrorText.Text = "密钥需要 12 位十六进制（6 字节），可以带空格。";
            return;
        }
        if (!int.TryParse(BlockBox.Text, out var block) || block < 0 || block > 255)
        {
            ErrorText.Text = "块号需要 0–255 的数字（数据块/密钥块都行，按所属扇区算）。";
            return;
        }
        SeedKey = key;
        SeedBlock = block;
        DialogResult = true;
    }
}
