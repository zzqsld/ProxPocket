using System.Windows;
using ProxPocket.Core.Services;

namespace ProxPocket.App.Views;

/// <summary>
/// 「暴力破解」配置弹窗：勾选生成模式 + 起止范围，确认后通过 <see cref="BuildPlan"/> 取生成计划。
/// </summary>
public partial class BruteForceDialog : Window
{
    public BruteForceDialog()
    {
        InitializeComponent();
        SeqBcdCheck.Checked += Recalc;
        SeqBcdCheck.Unchecked += Recalc;
        SeqHexCheck.Checked += Recalc;
        SeqHexCheck.Unchecked += Recalc;
        DateCheck.Checked += Recalc;
        DateCheck.Unchecked += Recalc;
        PhoneCheck.Checked += Recalc;
        PhoneCheck.Unchecked += Recalc;
        PatternCheck.Checked += Recalc;
        PatternCheck.Unchecked += Recalc;
        AsciiCheck.Checked += Recalc;
        AsciiCheck.Unchecked += Recalc;
        SeqBcdStartBox.TextChanged += Recalc;
        SeqBcdEndBox.TextChanged += Recalc;
        SeqHexStartBox.TextChanged += Recalc;
        SeqHexEndBox.TextChanged += Recalc;
        DateStartBox.TextChanged += Recalc;
        DateEndBox.TextChanged += Recalc;
        PhoneStartBox.TextChanged += Recalc;
        PhoneEndBox.TextChanged += Recalc;
        Recalc(this, null);
    }

    /// <summary>一段已命名的密钥流；Name 用于进度提示。</summary>
    public sealed record Segment(string Name, long Count, Func<IEnumerable<string>> Factory);

    public IReadOnlyList<Segment>? Plan { get; private set; }
    public long TotalKeys { get; private set; }

    /// <summary>用户确认后调用；校验失败返回 null 并在弹窗里红字提示。</summary>
    public IReadOnlyList<Segment>? BuildPlan() => Plan;

    private void Recalc(object? sender, RoutedEventArgs? e)
    {
        var (plan, error) = ComputePlan();
        if (error is not null)
        {
            EstimateText.Text = "";
            ErrorText.Text = error;
            Plan = null;
            TotalKeys = 0;
            return;
        }
        ErrorText.Text = "";
        Plan = plan;
        TotalKeys = plan.Sum(s => s.Count);
        var seconds = TotalKeys / 90.0;
        var eta = seconds < 90 ? $"{seconds:F0} 秒" : $"{seconds / 60:F0} 分钟";
        EstimateText.Text = $"预计共 {TotalKeys:N0} 把密钥，全程约 {eta}（按 90 把/秒估算）";
    }

    private (IReadOnlyList<Segment> Plan, string? Error) ComputePlan()
    {
        var segments = new List<Segment>();

        if (SeqBcdCheck.IsChecked == true)
        {
            if (!TryParseDecimal(SeqBcdStartBox.Text, out var start) || !TryParseDecimal(SeqBcdEndBox.Text, out var end) || end < start)
            {
                return (segments, "十进制顺序段：起止需要是 0–999999999999 的纯数字，且止 ≥ 起。");
            }
            var count = (long)(end - start) + 1;
            segments.Add(new Segment($"十进制顺序段 {start:D12}–{end:D12}", count, () => BruteKeyGenerator.BcdSequence(start, end)));
        }

        if (SeqHexCheck.IsChecked == true)
        {
            var start = ParseHex(SeqHexStartBox.Text);
            var end = ParseHex(SeqHexEndBox.Text);
            if (start is null || end is null || end < start)
            {
                return (segments, "十六进制顺序段：起止需要是 12 位以内十六进制，且止 ≥ 起。");
            }
            var count = (long)(end.Value - start.Value) + 1;
            segments.Add(new Segment($"十六进制顺序段 {start.Value:X12}–{end.Value:X12}", count, () => BruteKeyGenerator.HexSequence(start.Value, end.Value)));
        }

        if (DateCheck.IsChecked == true)
        {
            if (!int.TryParse(DateStartBox.Text, out var y0) || !int.TryParse(DateEndBox.Text, out var y1)
                || y0 < 1970 || y1 > 2099 || y1 < y0)
            {
                return (segments, "日期密钥：年份需要是 1970–2099，且止 ≥ 起。");
            }
            long days = 0;
            for (var y = y0; y <= y1; y++) days += DateTime.IsLeapYear(y) ? 366 : 365;
            segments.Add(new Segment($"日期密钥 {y0}–{y1}（每天 4 种排布）", days * 4, () => BruteKeyGenerator.DateKeys(y0, y1)));
        }

        if (PhoneCheck.IsChecked == true)
        {
            if (!int.TryParse(PhoneStartBox.Text, out var s0) || !int.TryParse(PhoneEndBox.Text, out var s1)
                || s0 < 0 || s1 > 9999 || s1 < s0)
            {
                return (segments, "手机号段：尾号需要是 0000–9999，且止 ≥ 起。");
            }
            var count = 70L * (s1 - s0 + 1);
            segments.Add(new Segment($"手机号段 130–199 尾号 {s0:D4}–{s1:D4}", count, () => BruteKeyGenerator.PhoneKeys(s0, s1)));
        }

        if (PatternCheck.IsChecked == true)
        {
            // 模式集合在生成时去重，规模按上限估（约 1 万），进度条略有出入可以接受。
            segments.Add(new Segment("常见模式（重复/顺子/镜像/厂商序列）", 12000, () => BruteKeyGenerator.PatternKeys()));
        }

        if (AsciiCheck.IsChecked == true)
        {
            segments.Add(new Segment("ASCII 数字 000000–999999", 1000000, () => BruteKeyGenerator.AsciiDigitKeys(0, 999999)));
        }

        if (segments.Count == 0)
        {
            return (segments, "至少勾选一个生成模式。");
        }
        return (segments, null);
    }

    private static bool TryParseDecimal(string text, out ulong value)
        => ulong.TryParse(text.Trim(), out value) && value <= 999999999999UL;

    private static ulong? ParseHex(string text)
    {
        var normalized = HexUtil.Normalize(text);
        if (normalized.Length == 0 || normalized.Length > 12) return null;
        return Convert.ToUInt64(normalized, 16);
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (Plan is null || Plan.Count == 0)
        {
            Recalc(this, null);
            if (Plan is null) return;
        }
        DialogResult = true;
    }
}
