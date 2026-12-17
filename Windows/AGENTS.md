# ProxPocket Windows — 开发约定

面向在本仓库改代码的人/AI。先读本文件再动手。

## 架构

```
src/ProxPocket.Core/           net10.0，无 UI 依赖，可单独测试
  Transport/    IPm3Transport → CliTransport（真机）/ FakeTransport（无硬件）
                ExternalProcessRunner（Job Object 杀进程树）、Pm3OutputParser（着色分类）
  Services/     Pm3Service（唯一入口）、DeviceInfoParser、CardParser、
                MifareKeyTableParser、MfcInfoParser、MfcBlockParser、MfcUnlockPipeline、
                DumpService、DictionaryService、LegacyKeyStore、HexUtil
  Models/       record 类型：Pm3Settings / DeviceInfo / CardInfo / LogLine / MfcCardInfo /
                MifareSectorRow / BlockRow / KeyRecord / DictionaryFile / CardDumpData / Pm3CommandResult
src/ProxPocket.App/            net10.0-windows, UseWPF，AssemblyName=ProxPocket.Client
  ViewModels/   MainViewModel 持有 Pm3Service、内容页 VM 和「高频卡片」二级菜单容器 HighFrequencyGroupViewModel
  Views/        每页一个 UserControl；DataTemplate 统一放在 App.xaml，按 VM 类型选择
  Converters/   LogKindToBrushConverter、BoolToVisibilityConverter
```

依赖方向只能是 App → Core。Core 里不要 `using System.Windows`。
命令一律经 `Pm3Service.RunAsync`，不要自己 `Process.Start`。

## 不可破坏的规则

1. **每次拉起 `proxmark3.exe` 必须带 `--incognito`。** 否则客户端会在 `%USERPROFILE%\.proxmark3\logs` 写日志。
   只有 `Pm3Service.BuildCommandArgs` / `CliTransport` 负责拼参数，别绕过它们。
2. **写操作要确认 + 记日志**（`hf mf wrbl`、`hf 15 wrbl/writedsfid/csetuid`、`lf t55xx write/wipe`、`--flash`），
   统一用 `MessageBox` 二次确认；不要用“付费/授权”来挡功能。设备页的 `AllowWriteCommands` 是总开关。
3. **不做付费客户端的东西**：分区 tier（钻石版/密狗/★）、闭源 CPU 卡助手、复刻的“固件专刷”镜像。
4. **不伪造结果。** 界面文案必须和实现对齐：功能没做就在页面上写“未实现”，不要假装成功、不要生成假数据或假截图。
   文案与实现不符时，把功能做出来，而不是删掉那句话。
5. 成功/失败按 stdout 判定（`Pm3CommandResult.LooksSuccessful`）。客户端退出码不可靠，见 README“已知现象”。
6. 命令的工作目录 = 客户端目录，字典用裸文件名（`-f xxx.dic`），否则客户端找不到 `dictionaries/`。

## 构建 / 验证

```bash
./.dotnet/dotnet.exe build ProxPocket.slnx -c Release
./.dotnet/dotnet.exe exec src/ProxPocket.App/bin/Release/net10.0-windows/ProxPocket.Client.dll --selftest
./.dotnet/dotnet.exe exec src/ProxPocket.App/bin/Release/net10.0-windows/ProxPocket.Client.dll --screenshot
./.dotnet/dotnet.exe exec src/ProxPocket.App/bin/Release/net10.0-windows/ProxPocket.Client.dll --probe   # 需要真机
```

- 改了任何页面或解析器都要跑 `--selftest`：它离屏渲染 14 个页面（8 个导航页 + 高频卡片二级页，捕获 XAML 运行时错误）、断言解析器、
  用合成 dump 断言 `.json/.eml/.bin/-key.bin` 的密钥与块往返，并用 `SimulatedCardTransport` 模拟 5 类卡
  （全加密后门、弱 PRNG darkside、半加密普通 nonce、Gen1a 魔法卡、后门未知）跑完 11 步流水线，
  输出写到 `%TEMP%\proxpocket-selftest.txt`，期望全部 `OK`、没有 `FAIL`。改流水线/后门逻辑必须同步改模拟卡。
- 调界面用 `--screenshot`：`RenderTargetBitmap` 把每个页面按主窗口内容区尺寸（1170×555）渲染成
  `%TEMP%\proxpocket-ui\NN-页面.png`，并在 `index.txt` 里打印每个 `DataGrid` 的真实列宽。这是本仓库唯一的“看图”手段，
  渲染时用的是 `FakeTransport`，所以图里没有真卡数据——不要把它当成真机效果发给别人。
- 有硬件时用 `--probe`（写 `%TEMP%\proxpocket-probe.txt`），期望 `success=True` 且设备摘要含 `PM3Max`、`v4.23346`、`emu 8192B`。
- 目标固件/客户端是 v4.23346（capabilities v11，`source/include/pm3_cmd.h`）。升级版本时同步改
  `DefaultSettings()` 里的 `client-v4.23346` 路径和 `FirmwareViewModel` 的 fullimage 候选。

## 加一个页面

1. `ViewModels/XxxViewModel.cs` 继承 `PageViewModelBase`（`Title` 必填），命令用 `RelayCommand` / `AsyncRelayCommand`
   （内部已 `CanExecute= !Busy` 与异常兜底）。
2. `Views/XxxView.xaml` + `.xaml.cs`，绑定 `DataContext`，不要在 code-behind 写业务。
3. `MainViewModel` 里 new 一个 VM（或加进 `HighFrequencyGroupViewModel.Tabs`）；`App.xaml` 加一条 `DataTemplate`
   （不能放 MainWindow.xaml：`--selftest`/`--screenshot` 在独立窗口里渲染，只有 App 级资源能找到模板）；
   `App.xaml.cs` 的 `BuildPages()` 里加一对 `(vm, viewFactory)`（`--selftest` 和 `--screenshot` 共用这一张表）。

## 踩过的坑

- `Grid` 写 `</RowDefinitions>` 会报 MC3000（正确：`</Grid.RowDefinitions>`）；`DataGrid` 没有 `GridLinesHorizontalThickness`。
- C# 方法组转 `Func<byte[], string>` 会因为 `HexUtil.ToHex(ReadOnlySpan<byte>)` 重载失败 → 用 lambda。
- `Application.StartupUri` 不能设成 `null`：App.xaml 里不要写 `StartupUri`，窗口在 `OnStartup` 里手动 new。
- 没有全局 .NET 10 Desktop Runtime 时 Debug 目录的 apphost 会失败并打开 `aka.ms/dotnet-core-applaunch`；
  本地用 `./.dotnet/dotnet.exe exec ... --selftest` 验证，交付用下面的 publish（自包含，实测无需运行时）：

  ```bash
  ./.dotnet/dotnet.exe publish src/ProxPocket.App/ProxPocket.App.csproj -c Release -r win-x64 \
    --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
    -p:EnableCompressionInSingleFile=true -o publish/win-x64
  ```

- 不要依赖外部截图工具/UIA 自动化来看界面（应用内浏览器/截图在这台机器上不可靠）；用 `--screenshot` 的 `RenderTargetBitmap`。
- `DataGrid` 的 `Width="*"` 列实测会塌成 20px（固定列合计接近视口宽度时 star 列不再吃剩余空间），表头被截成“说…”。
  页面列宽按“主窗口内容区 = 窗口宽 1360 − 导航 188 = 1170”算好写死，配 `HorizontalScrollBarVisibility="Auto"`，
  改完跑 `--screenshot` 看 `index.txt` 里的“列合计 ≤ DataGrid 宽”。
- 进度点：`NOLF` 在 `include/ansi.h:20` 是 `"\xff"`，但真机抓包（`%TEMP%\proxpocket-probe.txt`）里每个点仍然
  是独立一行、带日志前缀：`[=] .`，spinner 态是 `[ \] .` / `[|] .`。
  `ExternalProcessRunner.IsProgressToken` 先剥掉 `[…] ` 前缀再判断纯进度字符，攒到 32 个或隔 5 秒吐一行；
  只判 `.` 永远匹配不上，别在别处再把这些行拆回去。
- 1px 描边的 `Border` 在 150% 缩放下会丢掉骑在边线外侧的那半个像素（表现为“按钮只有右边没有竖框”）。
  Button 模板改成框内四个 1px `Rectangle`（上/下/左/右），边完全画在自己的边界内；
  `--screenshot` 里的 `CheckButtonBorders` 会在 96/144 DPI 下各渲一次并数四条边的深色像素。
- 客户端**每试一个密钥就打一行**：`hf mf autopwn --1k` 带 100 个候选密钥 = 100×16 行，再加字典是几万行，
  真机跑到 385 秒还没完。慢的不是解析，是设备端逐块认证 + 逐行输出。所以「一键解析」是
  `MfcUnlockPipeline` 的分级流水线：`info` 分类 → 魔法卡 `cgetblk/csave` → `chk`（默认键 + ≤100 个 `-k`，3 秒级）
  → 后门 `rdbl -c 4` → `staticnested`（4 秒级）→ `nested` → 剩硬骨头扇区补 `hardnested` → `sen` → `brute` → `darkside` → 可选字典 → `dump`；
  `-k` 缓冲区是 `100 * 6` 字节，超了会写坏，别放开这个上限。
- SEOS 密钥只存在客户端进程内存：`hf seos managekeys --load -f <file>; hf seos info …` 必须在同一个 `-c` 里；
  不要加 `-p`，否则密钥会进日志。FMCOS 外部认证同理：`authexternal … -k; balance|history` 链在一起，
  `Pm3Service.RunSensitiveAsync` 用掩码命令写控制台，实际命令里才带 `--key`。
- 新页面的解析测试数据直接抄固件源码里的打印格式：FeliCa `Code` 行尾带 `( 厂商 )`，取十六进制前先截括号；
  FMCOS `DF Name (84):` 用的是冒号而不是点线；SEOS `RND.ICC` 的 key 含点，`DotValueRegex` 的 key 字符类必须允许点。
- `hf mfu ndefread/ndefwrite/ndefformat/rdbl` 都在 `cmdhfmfu.c`（约 7000 行往后，grep 时别被读取窗口截断骗了）。
  `-c` 在 `proxmark3.c` 里无条件把 `;` 换成 NUL；cliparser 的引号状态遇到单引号或双引号都结束参数。
  所以 NDEF 文本/URI 不能含 `;`、`"`、`'`，`Pm3Service.CleanNdefText` 遇到就直接抛错，避免静默写坏。
- `hf mf dump` 不接受 `-k` 以外的密钥来源：不给 `-k` 就去找 `hf-mf-<UID>-key.bin`，找不到报 `can't find`
  （真机上的“提示没有找到”）。`Pm3Service.DumpMifareAsync` 先写 192B 的 `<前缀>-key.bin`
  （前 16 个 KeyA + 后 16 个 KeyB，未知填全 F），再传绝对路径；模拟卡会校验这个文件存在，回退就会自检失败。
- 后门读取只能用 `hf mf rdbl --blk N -c 4|5 -k <键>`（键类型 A+4/B+4，全加密卡也能认证）。
  **不要用 `hf mf rdsc`**：固件会把打印出来的 trailer Key B 换成输入键（`cmdhfmf.c`，`CmdHF14AMfRdSc`）。
  批量用客户端 `-c "cmd1;cmd2;…"`：它把 `;` 换成 NUL 后逐条执行，单条失败不影响后续，也没有 256B 上限
  （256B 是脚本文件/stdin 的限制）；4K 卡 256 条 `rdbl` 约 10 秒。
- 后门相关固件事实：`Backdoor key..... same as key A/B` 表示用扇区 0 的 A/B 键以键类型 4/5 认证；
  `detected but unknown!` 会用 `nested --blk 0 -a|-b -k <扇区0键> --tblk 0 --tc 4` 反推（固件会打印
  `key type 04 -- found valid key [ X ]`）；`staticnested` 没有 `-c`，只有后门键时用不了；
  `nested` 遇到静态 nonce 直接 `Static nonce detected. Quitting...`。后门直读的 dump 由客户端解析
  `rdbl` 块行后用 `DumpService` 落盘，密钥取自每个扇区 trailer（全 0 的屏蔽值不当密钥）。
- `MfcBlockParser` 只认“块号 + 32 个十六进制”的行：数据块/无空格 trailer 行都行，行尾 ascii 里带 `|` 不影响；
  `hf mf chk` 以外别拿 `MifareKeyTableParser` 去解析 `rdbl`，两者格式不同。
- `DumpService.LoadJson` 读 `blocks` 时既认十六进制字符串，也认 `{ "data": "…" }`；以前只走 `GetHex(prop, ...)`
  没有名字参数，读回来 64 个全 0 块（只在 dump 面板里露馅，`--selftest` 现在断言块内容而不是只看数量）。
- `MfcUnlockPipeline` 的 nested/darkside 结果只有一行 `found valid key [ X ]`，没有密钥表行；
  合并时除了 `MifareKeyTableParser.Parse` 还必须调 `RecoveredKey(...)`，否则解出密钥但 `SolvedSectors` 不涨，
  后面的 dump 门禁永远过不去（自检的 darkside 场景专门盯这个）。
- 国内仿卡多为静态 nonce：`hf mf nested` 会 `[!] Static nonce detected. Quitting...` 并让人改用
  `hf mf staticnested`，所以补漏必须先 staticnested 再 nested。
- `hf mf staticnested` / `chk` / `nested` 结尾都打同一种密钥表：`[+]  002 | 011 | DD4992EFFFFF | 1 | ...`，
  未知密钥位是 `------------`。`MifareKeyTableParser` 靠剥前缀的正则匹配，且不能把 `------------` 过 `HexUtil.Normalize`
  （会被补成 `000000000000` 当成真密钥）。
- 连接/探测的输出走 `Pm3Service.StartBuffering/FlushBuffering`：成功只留一行摘要，失败或 `VerboseConnectOutput` 才全量打印。
  新增“只要一行结果”的命令时照这个模式包，不要直接 `RaiseLog`。
- ViewModel 里弹 `MessageBox` 前必须判 `App.IsHeadless`（--selftest/--screenshot 无界面模式置真），
  否则自检会卡在弹窗上。当前唯一弹窗：一键解析完全无解（0 密钥、无 dump）时给用户解释两条出路。
- 「知一求全」= `UnlockOptions.SeedKey/SeedBlock/SeedKeyB`：流水线在第 0 步后把种子密钥并入结果，
  后续 staticnested/nested 自动拿它当种子（`MfcUnlockPipeline.Seed()`），darkside 因已有已知密钥自然跳过。
  「临时禁用卡号历史密钥」是 VM 上的会话级开关（不落盘），只挡 `CandidateKeys()` 里的
  `DictionaryService.SectorKeysForUid(Uid)`，不删历史记录。
- dump 往返的三条硬规矩：`-key.bin` 只能当密钥文件（`DumpService.IsKeyBin` + `PickDumpFile` 排序）；
  `.bin` 和 `.eml` 都必须过 `ApplyMifareMetadata` 才能拿到扇区密钥（漏了就会出现“导出再导入 A/B 全是 0”）；
  导出时要保留 `_loadedDump` 里读到的真实数据块，不能凭扇区表重建出全 0。
- 解析 `hw version` 时：点号对齐行（`Firmware...... PM3 GENERIC`）要用 `(?:\.{2,}|:)`；
  真实输出没有 caps 行，只有报错时才有 `(v10 != v11)`。
- `hf 14a reader` 没卡时 `LooksSuccessful` 仍是 `true`（客户端正常退出），所以判“读到卡”必须要求解析出 UID。
- 「读卡类型」先跑 `hf 14a reader`（14A 占绝大多数，2 秒内出结果），没解析出 UID 再回退完整 `hf search`
  （`CardParser.ParseHfSearch`）——14B/ISO15693/FeliCa/iCLASS 靠这个回退兜底，不能省。
  `hf search` 的 UID 行有 `UID....`（ISO15693/LTO）、`UID:`（14A/14B/Topaz）、FeliCa `IDm:`、iCLASS `CSN:` 几种格式，解析器都要认；
  只有 `TypeGuess` 以 `M1` 开头才更新扇区表、才允许「一键解析」跑 MFC 流水线，其它卡型如实提示去对应页面。
- 写块 0 前必须过卡号 BCC 校验（`MifareBlock0.Check`：4 字节卡号 BCC = UID 四字节异或；7 字节卡号级联标志
  0x88 参与计算）。`LoadFromPath` 导入时自动检测并在 dump 头部显示警告（`HasBlock0BccProblem`），
  `WriteWholeCard` 勾选「写入 0 扇区」时不符弹窗、默认修复 BCC（只改块 0 第 5 字节）再写；
  `hf mf csetuid`（改卡号）由客户端自己算 BCC，不走这道检查。

## 非 PM3 读卡器（PN532 / ACR122）

PN532 后端（驱动、原生会话、专属页面、并行自动扫描）已于 2026-12-11 从本仓库移除：
它已经独立成单独的项目 `D:\NfcPocket`（Windows WPF，后续做 Android），本仓库保持纯 Proxmark3 客户端。
**不要在本仓库重新加入 PN532/ACR122 等原生读卡器后端**；移除前的未提交代码留档在
`D:\NfcPocket\reference\proxpocket-pn532\` 仅供参考（Pn532ViewModel/Pn532View/NfcReaderService/Pn532Driver）。

## 引用参考

- 参照的付费客户端界面截图：本目录 `屏幕截图 *.png`（只参考布局与功能覆盖，不复制其代码/授权逻辑）。
- 固件源码：`D:\ProxPocket\pm3max-openfw`（命令与标志以 `client/` 里的 usage 文本为准，不要凭记忆写参数）。
