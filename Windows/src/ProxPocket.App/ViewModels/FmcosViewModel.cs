using System.Collections.ObjectModel;
using ProxPocket.Core.Models;
using ProxPocket.Core.Services;

namespace ProxPocket.App.ViewModels;

public sealed class FmcosViewModel : PageViewModelBase
{
    private bool _usePassbook;
    private string _keyId = "";
    private string _key = "";
    private string _fid = "18";
    private string _count = "10";
    private string _infoSummary = "";
    private string _balanceText = "";
    private string _output = "";
    private string _status = "卡余额 / FMCOS：读取 PBOC 金融 IC 卡的钱包、存折余额和交易记录。全部是只读命令。";

    public FmcosViewModel(Pm3Service service) : base(service)
    {
        InfoCommand = new AsyncRelayCommand(() => Info());
        BalanceCommand = new AsyncRelayCommand(() => Balance());
        HistoryCommand = new AsyncRelayCommand(() => History());
        ClearHistoryCommand = new RelayCommand(_ => HistoryRows.Clear());
    }

    public override string Title => "卡余额（FMCOS）";

    public bool UsePassbook { get => _usePassbook; set => SetProperty(ref _usePassbook, value); }
    public string KeyId { get => _keyId; set => SetProperty(ref _keyId, value); }
    public string Key { get => _key; set => SetProperty(ref _key, value); }
    public string Fid { get => _fid; set => SetProperty(ref _fid, value); }
    public string Count { get => _count; set => SetProperty(ref _count, value); }
    public string InfoSummary { get => _infoSummary; set => SetProperty(ref _infoSummary, value); }
    public string BalanceText { get => _balanceText; set => SetProperty(ref _balanceText, value); }
    public string Output { get => _output; set => SetProperty(ref _output, value); }
    public string Status { get => _status; set => SetProperty(ref _status, value); }

    public ObservableCollection<FmcosHistoryRow> HistoryRows { get; } = [];

    public AsyncRelayCommand InfoCommand { get; }
    public AsyncRelayCommand BalanceCommand { get; }
    public AsyncRelayCommand HistoryCommand { get; }
    public RelayCommand ClearHistoryCommand { get; }

    private async Task Info()
    {
        try
        {
            Status = "正在执行 hf fmcos info：选择主文件并读取 FCI…";
            var result = await Service.FmcosInfoAsync(CancellationToken.None);
            Output = result.RawText;
            var info = AdvancedCardParser.ParseFmcosInfo(result.RawText);
            if (!info.MasterFileSelected && string.IsNullOrWhiteSpace(info.DfName))
            {
                InfoSummary = "";
                Status = string.IsNullOrWhiteSpace(info.StatusWord)
                    ? "hf fmcos info 没有选中金融主文件；确认卡片是 PBOC / FMCOS 金融 IC 卡。"
                    : $"hf fmcos info 失败，状态字 {info.StatusWord}。";
                return;
            }

            var lines = new List<string>();
            if (info.MasterFileSelected) lines.Add("主文件 3F00 选择成功");
            if (!string.IsNullOrWhiteSpace(info.DfName)) lines.Add($"DF Name：{info.DfName}");
            if (!string.IsNullOrWhiteSpace(info.IssuerId)) lines.Add($"发卡机构：{info.IssuerId}");
            if (!string.IsNullOrWhiteSpace(info.Sfi)) lines.Add($"SFI：{info.Sfi}");
            if (!string.IsNullOrWhiteSpace(info.StatusWord)) lines.Add($"状态字：{info.StatusWord}");
            if (!string.IsNullOrWhiteSpace(info.Fci)) lines.Add($"FCI：{info.Fci}");
            InfoSummary = string.Join(Environment.NewLine, lines);
            Status = "FMCOS 信息读取完成。读取余额 / 流水前可能需要先做外部认证。";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
    }

    private async Task Balance()
    {
        try
        {
            var type = UsePassbook ? "passbook" : "wallet";
            Status = $"正在执行 hf fmcos balance --type {type}：读取{(UsePassbook ? "存折" : "钱包")}余额…";
            var result = await Service.FmcosBalanceAsync(type, KeyIdOrNull(), KeyOrNull(), CancellationToken.None);
            Output = result.RawText;
            var balances = AdvancedCardParser.ParseFmcosBalances(result.RawText);
            if (balances.Count == 0)
            {
                BalanceText = "";
                Status = KeyIdOrNull() is null
                    ? "没有读到余额。该卡多半要求外部认证：填写密钥 ID 和 DES / 3DES 密钥后重试；本页不猜密钥。"
                    : "没有读到余额：认证失败或该卡不使用这个余额文件，查看原始输出。";
                return;
            }

            BalanceText = string.Join(Environment.NewLine,
                balances.Select(b => $"{(b.Type == "wallet" ? "钱包" : "存折")}余额：{b.Amount}（0x{b.Hex}）"));
            var amount = balances[0].Amount;
            Status = $"读取成功：{(balances[0].Type == "wallet" ? "钱包" : "存折")}余额原始值 {amount}（0x{balances[0].Hex}）。单位由卡应用定义，常见为分。";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
    }

    private async Task History()
    {
        try
        {
            if (!int.TryParse(Count.Trim(), out var count) || count is < 1 or > 255)
            {
                Status = "读取条数需要 1–255 的整数。";
                return;
            }

            Status = $"正在执行 hf fmcos history --fid {Fid} --count {count}：读取交易明细…";
            var result = await Service.FmcosHistoryAsync(Fid, count, KeyIdOrNull(), KeyOrNull(), CancellationToken.None);
            Output = result.RawText;
            var rows = AdvancedCardParser.ParseFmcosHistory(result.RawText);
            HistoryRows.Clear();
            foreach (var row in rows) HistoryRows.Add(row);
            Status = rows.Count == 0
                ? "没有解析到交易记录：检查文件标识（18 钱包 / 19 存折）、认证密钥和条数，原始输出里可能有状态字。"
                : $"读取到 {rows.Count} 条交易记录。金额为固件打印的原始值，单位由卡应用定义。";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
    }

    private string? KeyIdOrNull() => string.IsNullOrWhiteSpace(KeyId) ? null : KeyId;

    private string? KeyOrNull() => string.IsNullOrWhiteSpace(Key) ? null : Key;
}