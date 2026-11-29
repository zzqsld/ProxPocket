using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Windows;
using Microsoft.Win32;
using ProxPocket.Core.Models;
using ProxPocket.Core.Services;

namespace ProxPocket.App.ViewModels;

public sealed class DictionaryViewModel : PageViewModelBase
{
    private string _selectedDictionaryPath = "";
    private string _keysText = "";
    private string _newKey = "";
    private string _newKeyType = "MFC";
    private string _newNote = "";
    private string _searchText = "";
    private KeyRecord? _selectedVaultKey;
    private string _status = "字典：直接读写客户端 dictionaries 目录下的 .dic 文件，本地密钥库保存在 %LOCALAPPDATA%\\ProxPocket。";

    public DictionaryViewModel(Pm3Service service) : base(service)
    {
        RefreshCommand = new RelayCommand(_ => Refresh());
        LoadKeysCommand = new RelayCommand(_ => LoadKeys());
        SaveKeysCommand = new RelayCommand(_ => SaveKeys());
        DedupeCommand = new RelayCommand(_ => Dedupe());
        ExportVaultCommand = new RelayCommand(_ => ExportVault());
        AddVaultKeyCommand = new RelayCommand(_ => AddVaultKey());
        RemoveVaultKeyCommand = new RelayCommand(_ => RemoveVaultKey());
        ImportFileCommand = new RelayCommand(_ => ImportFile());
        ImportLegacyCommand = new RelayCommand(_ => ImportLegacyKeys());

        foreach (var record in DictionaryService.LoadLocalVault())
        {
            VaultKeys.Add(record);
        }
        ApplyFilter();
        Refresh();
    }

    public override string Title => "字典管理";

    public string SelectedDictionaryPath
    {
        get => _selectedDictionaryPath;
        set
        {
            if (SetProperty(ref _selectedDictionaryPath, value))
            {
                LoadKeys();
            }
        }
    }

    public string KeysText { get => _keysText; set => SetProperty(ref _keysText, value); }
    public string NewKey { get => _newKey; set => SetProperty(ref _newKey, value); }
    public string NewKeyType { get => _newKeyType; set => SetProperty(ref _newKeyType, value); }
    public string NewNote { get => _newNote; set => SetProperty(ref _newNote, value); }
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
            {
                ApplyFilter();
            }
        }
    }

    public string Status { get => _status; set => SetProperty(ref _status, value); }

    public ObservableCollection<DictionaryFile> Dictionaries { get; } = [];
    public ObservableCollection<KeyRecord> VaultKeys { get; } = [];
    public ObservableCollection<KeyRecord> FilteredVaultKeys { get; } = [];

    public KeyRecord? SelectedVaultKey
    {
        get => _selectedVaultKey;
        set => SetProperty(ref _selectedVaultKey, value);
    }

    public IReadOnlyList<string> KeyTypes { get; } = ["MFC", "MFU", "15693", "T55xx", "Other"];

    public RelayCommand RefreshCommand { get; }
    public RelayCommand LoadKeysCommand { get; }
    public RelayCommand SaveKeysCommand { get; }
    public RelayCommand DedupeCommand { get; }
    public RelayCommand ExportVaultCommand { get; }
    public RelayCommand AddVaultKeyCommand { get; }
    public RelayCommand RemoveVaultKeyCommand { get; }
    public RelayCommand ImportFileCommand { get; }
    public RelayCommand ImportLegacyCommand { get; }

    public void CollectKey(string key, string keyType, string source, string? uid = null, int? sector = null, string slot = "")
    {
        var normalized = HexUtil.Normalize(key);
        if (normalized.Length is not (6 or 8 or 12 or 16 or 32)) return;
        if (VaultKeys.Any(k => k.Key.Equals(normalized, StringComparison.OrdinalIgnoreCase)
                               && k.KeyType == keyType
                               && string.Equals(k.Uid, uid, StringComparison.OrdinalIgnoreCase)
                               && k.Sector == sector
                               && k.Slot == slot))
        {
            return;
        }
        VaultKeys.Add(new KeyRecord
        {
            Id = VaultKeys.Count + 1,
            Key = normalized,
            KeyType = keyType,
            Note = source,
            Source = source,
            Uid = uid,
            Sector = sector,
            Slot = slot,
            Time = DateTime.Now
        });
        SaveVault();
        ApplyFilter();
    }

    public void CollectFromKeyTable(string output, string? uid = null)
    {
        var added = 0;
        foreach (var found in MifareKeyTableParser.Parse(output))
        {
            foreach (var (key, slot) in new[] { (found.KeyA, "A"), (found.KeyB, "B") })
            {
                if (string.IsNullOrWhiteSpace(key)) continue;
                var before = VaultKeys.Count;
                CollectKey(key, "MFC", $"sector {found.Sector:00} {slot}", uid, found.Sector, slot);
                added += VaultKeys.Count - before;
            }
        }
        Status = added > 0 ? $"从解析结果新增 {added} 个密钥到本地密钥库。" : "解析结果里没有发现新密钥。";
    }

    private void ImportLegacyKeys()
    {
        var report = LegacyKeyStore.Scan();
        if (report.ScannedFiles.Count == 0)
        {
            Status = "没有找到 RDV4GUI / 20260415MAX 的密钥文件：" +
                     (report.MissingRoots.Count > 0 ? string.Join("、", report.MissingRoots) : "目录存在但里面没有可解析的 .dic/.json");
            return;
        }

        var before = VaultKeys.Count;
        foreach (var card in report.Cards)
        {
            foreach (var (sector, keys) in card.SectorKeys)
            {
                if (!string.IsNullOrWhiteSpace(keys.KeyA))
                {
                    CollectKey(keys.KeyA, "MFC", $"RDV4GUI {Path.GetFileName(card.SourceFile)}", card.Uid, sector, "A");
                }
                if (!string.IsNullOrWhiteSpace(keys.KeyB))
                {
                    CollectKey(keys.KeyB, "MFC", $"RDV4GUI {Path.GetFileName(card.SourceFile)}", card.Uid, sector, "B");
                }
            }
        }

        foreach (var key in report.CandidateKeys)
        {
            CollectKey(key, "MFC", "RDV4GUI 候选密钥");
        }

        var added = VaultKeys.Count - before;
        Status = $"{report.Summary}；本地密钥库新增 {added} 条。"
                 + (report.MissingRoots.Count > 0 ? $"（未找到：{string.Join("、", report.MissingRoots)}）" : string.Empty);

        if (report.CandidateKeys.Count > 0 &&
            MessageBox.Show(
                $"导入 {report.CandidateKeys.Count} 个候选密钥。\n要不要顺便写进客户端字典 dictionaries/proxpocket_imported.dic，让“字典扫描”直接用它们？",
                "写入客户端字典", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            var target = Path.Combine(Service.ClientDirectory(), "dictionaries", "proxpocket_imported.dic");
            DictionaryService.WriteKeys(target, report.CandidateKeys);
            Status += $" 已写入 {target}";
            Refresh();
        }
    }

    private void Refresh()
    {
        Dictionaries.Clear();
        foreach (var file in DictionaryService.EnumerateClientDictionaries(Service.Settings.ClientPath))
        {
            Dictionaries.Add(file);
        }
        if (Dictionaries.Count == 0)
        {
            Status = "没找到客户端 dictionaries 目录，请先在设备页选择正确的 proxmark3.exe。";
            return;
        }
        SelectedDictionaryPath = string.IsNullOrWhiteSpace(_selectedDictionaryPath)
            ? Dictionaries.FirstOrDefault(f => f.Name.Contains("mfc", StringComparison.OrdinalIgnoreCase))?.Path ?? Dictionaries[0].Path
            : _selectedDictionaryPath;
        LoadKeys();
    }

    private void LoadKeys()
    {
        if (string.IsNullOrWhiteSpace(SelectedDictionaryPath) || !File.Exists(SelectedDictionaryPath))
        {
            KeysText = "";
            return;
        }
        KeysText = string.Join(Environment.NewLine, DictionaryService.ReadKeys(SelectedDictionaryPath));
        Status = $"已载入 {Path.GetFileName(SelectedDictionaryPath)}，{KeysText.Split('\n').Length} 行。";
    }

    private void SaveKeys()
    {
        if (string.IsNullOrWhiteSpace(SelectedDictionaryPath))
        {
            Status = "请先选择要保存的字典文件。";
            return;
        }
        try
        {
            DictionaryService.WriteKeys(SelectedDictionaryPath, SplitKeys(KeysText));
            Status = $"已保存 {Path.GetFileName(SelectedDictionaryPath)}。";
            Refresh();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "保存字典失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Dedupe()
    {
        KeysText = DictionaryService.DeduplicateAndSort(SplitKeys(KeysText));
        Status = "已去重并排序。";
    }

    private void ExportVault()
    {
        var dlg = new SaveFileDialog
        {
            Filter = "Proxmark3 字典|*.dic|文本|*.txt",
            FileName = $"local-keys-{DateTime.Now:yyyyMMdd}.dic",
            InitialDirectory = Path.GetDirectoryName(SelectedDictionaryPath) ?? Service.OutputDirectory()
        };
        if (dlg.ShowDialog() != true) return;
        File.WriteAllLines(dlg.FileName, VaultKeys.Select(k => HexUtil.Normalize(k.Key)).Where(k => k.Length > 0).Distinct(), new UTF8Encoding(false));
        Status = $"已导出 {VaultKeys.Count} 个密钥到 {Path.GetFileName(dlg.FileName)}。";
    }

    private void AddVaultKey()
    {
        var normalized = HexUtil.Normalize(NewKey);
        if (normalized.Length is not (6 or 8 or 12 or 16 or 32))
        {
            Status = "密钥长度需要是 3/4/6/8/16 字节。";
            return;
        }
        CollectKey(normalized, NewKeyType, string.IsNullOrWhiteSpace(NewNote) ? "manual" : NewNote);
        NewKey = "";
        NewNote = "";
        Status = "已加入本地密钥库。";
    }

    private void RemoveVaultKey()
    {
        if (SelectedVaultKey is null)
        {
            Status = "请先选中一条密钥记录。";
            return;
        }
        VaultKeys.Remove(SelectedVaultKey);
        SaveVault();
        ApplyFilter();
        Status = "已删除选中的密钥记录。";
    }

    private void ImportFile()
    {
        var dlg = new OpenFileDialog
        {
            Filter = "字典/文本|*.dic;*.txt;*.keys|所有文件|*.*",
            InitialDirectory = Service.OutputDirectory()
        };
        if (dlg.ShowDialog() != true) return;
        var before = VaultKeys.Count;
        foreach (var key in DictionaryService.ReadKeys(dlg.FileName))
        {
            CollectKey(key, "MFC", Path.GetFileName(dlg.FileName));
        }
        Status = $"从文件导入 {VaultKeys.Count - before} 个新密钥。";
    }

    private void ApplyFilter()
    {
        FilteredVaultKeys.Clear();
        var needle = SearchText.Trim();
        foreach (var record in VaultKeys
                     .Where(r => needle.Length == 0
                                 || r.Key.Contains(needle, StringComparison.OrdinalIgnoreCase)
                                 || r.Note.Contains(needle, StringComparison.OrdinalIgnoreCase)
                                 || r.Scope.Contains(needle, StringComparison.OrdinalIgnoreCase))
                     .OrderByDescending(r => r.Time))
        {
            FilteredVaultKeys.Add(record);
        }
    }

    private void SaveVault() => DictionaryService.SaveLocalVault(VaultKeys);

    private static IEnumerable<string> SplitKeys(string text) =>
        text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#'));
}
