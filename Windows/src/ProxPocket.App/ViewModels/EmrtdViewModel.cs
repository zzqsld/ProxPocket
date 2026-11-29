using System.Collections.ObjectModel;
using System.IO;
using Microsoft.Win32;
using ProxPocket.Core.Models;
using ProxPocket.Core.Services;

namespace ProxPocket.App.ViewModels;

public sealed class EmrtdViewModel : PageViewModelBase
{
    private string _documentNumber = "";
    private string _dateOfBirth = "";
    private string _expiry = "";
    private string _mrzLine2 = "";
    private string _can = "";
    private bool _forcePace;
    private bool _forceBac;
    private string _documentType = "";
    private string _formFactor = "";
    private string _issuingState = "";
    private string _nationality = "";
    private string _name = "";
    private string _parsedDocumentNumber = "";
    private string _parsedDateOfBirth = "";
    private string _sex = "";
    private string _parsedExpiry = "";
    private string _communication = "";
    private string _authentication = "";
    private string _pace = "";
    private string _authResult = "";
    private string _session = "";
    private string _warnings = "";
    private string _output = "";
    private string _dumpDirectory = "";
    private string _status = "eMRTD：护照、港澳通行证等电子证件。读卡与 dump 全部由固件 hf emrtd 完成。";

    public EmrtdViewModel(Pm3Service service) : base(service)
    {
        ReadInfoCommand = new AsyncRelayCommand(() => ReadInfo());
        DumpCommand = new AsyncRelayCommand(() => Dump());
        ChooseDirectoryCommand = new RelayCommand(_ => ChooseDirectory());
        OfflineInfoCommand = new AsyncRelayCommand(() => OfflineInfo());
        RefreshFilesCommand = new RelayCommand(_ => RefreshFiles());
    }

    public override string Title => "护照 / 港澳通行证";

    public string DocumentNumber { get => _documentNumber; set => SetProperty(ref _documentNumber, value); }
    public string DateOfBirth { get => _dateOfBirth; set => SetProperty(ref _dateOfBirth, value); }
    public string Expiry { get => _expiry; set => SetProperty(ref _expiry, value); }
    public string MrzLine2 { get => _mrzLine2; set => SetProperty(ref _mrzLine2, value); }
    public string Can { get => _can; set => SetProperty(ref _can, value); }
    public bool ForcePace { get => _forcePace; set => SetProperty(ref _forcePace, value); }
    public bool ForceBac { get => _forceBac; set => SetProperty(ref _forceBac, value); }

    public string DocumentType { get => _documentType; set => SetProperty(ref _documentType, value); }
    public string FormFactor { get => _formFactor; set => SetProperty(ref _formFactor, value); }
    public string IssuingState { get => _issuingState; set => SetProperty(ref _issuingState, value); }
    public string Nationality { get => _nationality; set => SetProperty(ref _nationality, value); }
    public string Name { get => _name; set => SetProperty(ref _name, value); }
    public string ParsedDocumentNumber { get => _parsedDocumentNumber; set => SetProperty(ref _parsedDocumentNumber, value); }
    public string ParsedDateOfBirth { get => _parsedDateOfBirth; set => SetProperty(ref _parsedDateOfBirth, value); }
    public string Sex { get => _sex; set => SetProperty(ref _sex, value); }
    public string ParsedExpiry { get => _parsedExpiry; set => SetProperty(ref _parsedExpiry, value); }
    public string Communication { get => _communication; set => SetProperty(ref _communication, value); }
    public string Authentication { get => _authentication; set => SetProperty(ref _authentication, value); }
    public string Pace { get => _pace; set => SetProperty(ref _pace, value); }
    public string AuthResult { get => _authResult; set => SetProperty(ref _authResult, value); }
    public string Session { get => _session; set => SetProperty(ref _session, value); }
    public string Warnings { get => _warnings; set => SetProperty(ref _warnings, value); }
    public string Output { get => _output; set => SetProperty(ref _output, value); }
    public string DumpDirectory { get => _dumpDirectory; set => SetProperty(ref _dumpDirectory, value); }
    public string Status { get => _status; set => SetProperty(ref _status, value); }

    public ObservableCollection<string> DumpFiles { get; } = [];

    public AsyncRelayCommand ReadInfoCommand { get; }
    public AsyncRelayCommand DumpCommand { get; }
    public RelayCommand ChooseDirectoryCommand { get; }
    public AsyncRelayCommand OfflineInfoCommand { get; }
    public RelayCommand RefreshFilesCommand { get; }

    private EmrtdAuthInput AuthInput() => new(DocumentNumber, DateOfBirth, Expiry, MrzLine2, Can, ForcePace, ForceBac);

    private async Task ReadInfo()
    {
        try
        {
            Status = "正在执行 hf emrtd info：建立安全通道并读 DG1 身份页，未填认证信息时可能只读取芯片能力…";
            var result = await Service.EmrtdInfoAsync(AuthInput(), CancellationToken.None);
            Output = result.RawText;
            Apply(AdvancedCardParser.ParseEmrtdInfo(result.RawText));
            if (!string.IsNullOrWhiteSpace(ParsedDocumentNumber) || !string.IsNullOrWhiteSpace(Name))
            {
                Status = $"eMRTD：{DocumentType}，姓名 {Name}，证件号 {ParsedDocumentNumber}。";
                return;
            }

            Status = string.IsNullOrWhiteSpace(Warnings)
                ? "hf emrtd info 没有返回身份字段。请确认证件贴在天线中央；有的证件必须先提供证件号 + 生日 + 有效期或 CAN。"
                : $"未读取到身份页：{Warnings.Replace(Environment.NewLine, " ")}";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
    }

    private async Task Dump()
    {
        try
        {
            var dir = Path.Combine(Service.OutputDirectory(), $"emrtd-{DateTime.Now:yyyyMMddHHmmss}");
            DumpDirectory = dir;
            Status = "正在执行 hf emrtd dump：建立安全通道后读取全部数据组并写入目录，可能持续几分钟，请勿移走证件…";
            var result = await Service.EmrtdDumpAsync(AuthInput(), dir, CancellationToken.None);
            Output = result.RawText;
            RefreshFiles();
            var info = AdvancedCardParser.ParseEmrtdInfo(result.RawText);
            if (info.HasIdentity) ApplyIdentity(info);
            Status = result.LooksSuccessful
                ? $"eMRTD dump 完成，{DumpFiles.Count} 个文件已写入 {dir}。"
                : "eMRTD dump 未完成：认证失败或读取中断，查看输出与警告。";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
    }

    private void ChooseDirectory()
    {
        var dialog = new OpenFolderDialog
        {
            Title = "选择 hf emrtd dump 生成的目录",
            InitialDirectory = Directory.Exists(DumpDirectory) ? DumpDirectory : Service.OutputDirectory()
        };
        if (dialog.ShowDialog() == true)
        {
            DumpDirectory = dialog.FolderName;
            RefreshFiles();
            Status = $"已选择目录：{dialog.FolderName}，可点「离线解析」。";
        }
    }

    private async Task OfflineInfo()
    {
        try
        {
            if (!Directory.Exists(DumpDirectory))
            {
                Status = "请先选择一个包含 emrtd dump 文件的目录。";
                return;
            }

            Status = "正在执行 hf emrtd info --dir：离线解析已 dump 的身份证件文件，不接触卡片…";
            var result = await Service.EmrtdOfflineInfoAsync(DumpDirectory, CancellationToken.None);
            Output = result.RawText;
            Apply(AdvancedCardParser.ParseEmrtdInfo(result.RawText));
            RefreshFiles();
            Status = !string.IsNullOrWhiteSpace(ParsedDocumentNumber) || !string.IsNullOrWhiteSpace(Name)
                ? $"离线解析完成：{DocumentType}，姓名 {Name}。"
                : "离线解析没有读到身份字段，确认目录里是完整的 emrtd dump。";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
    }

    private void RefreshFiles()
    {
        DumpFiles.Clear();
        if (!Directory.Exists(DumpDirectory)) return;
        foreach (var file in Directory.EnumerateFiles(DumpDirectory, "*", SearchOption.AllDirectories)
                     .OrderBy(name => name, StringComparer.OrdinalIgnoreCase))
        {
            DumpFiles.Add(Path.GetRelativePath(DumpDirectory, file));
        }
    }

    private void Apply(EmrtdInfo info)
    {
        ApplyIdentity(info);
        Communication = info.Communication ?? "";
        Authentication = info.Authentication ?? "";
        Pace = info.Pace ?? "";
        AuthResult = info.AuthResult ?? "";
        Session = info.Session ?? "";
        Warnings = info.Warnings.Count == 0 ? "" : string.Join(Environment.NewLine, info.Warnings);
    }

    private void ApplyIdentity(EmrtdInfo info)
    {
        DocumentType = info.DocumentType ?? "";
        FormFactor = info.FormFactor ?? "";
        IssuingState = info.IssuingState ?? "";
        Nationality = info.Nationality ?? "";
        Name = info.Name ?? "";
        ParsedDocumentNumber = info.DocumentNumber ?? "";
        ParsedDateOfBirth = info.DateOfBirth ?? "";
        Sex = info.Sex ?? "";
        ParsedExpiry = info.DateOfExpiry ?? "";
    }
}