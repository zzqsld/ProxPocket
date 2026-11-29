# ProxPocket Windows

Proxmark3 的 Windows 图形客户端，参照 `D:\ProxPocket` 下的付费客户端界面重做，但只调用官方开源客户端
`proxmark3.exe`（v4.23346，对应 `D:\ProxPocket\pm3max-openfw`）已有的命令，不内置闭源算法、不联网、不收费、不校验授权。

- 技术栈：C# + WPF + .NET 10（`net10.0-windows`）
- 引擎方式：每条命令一次性拉起 `proxmark3.exe --incognito -p COMx -f -c "<命令>"`，解析 stdout 驱动界面
- 目标设备：PM3Max（`AT91SAM7S512` + FPGA，capabilities v11）

## 环境

SDK 随仓库放在 `.dotnet/`（由 `.tools/dotnet-install.ps1` 安装，`global.json` 固定 10.0.404），不需要另外装 .NET。
所有命令都用仓库内的 dotnet：

```bash
./.dotnet/dotnet.exe build ProxPocket.slnx -c Debug
./.dotnet/dotnet.exe run --project src/ProxPocket.App/ProxPocket.App.csproj
```

`.gitignore` 忽略 `bin/ obj/ .dotnet/ .tools/ .artifacts/ publish/`。

## 运行

```bash
# 图形界面
./.dotnet/dotnet.exe run --project src/ProxPocket.App/ProxPocket.App.csproj

# 无硬件自检：渲染 14 个页面（8 个导航页 + 高频卡片二级页） + 解析断言 + dump/密钥往返断言 + 模拟卡解密流水线，结果写 %TEMP%\proxpocket-selftest.txt
./.dotnet/dotnet.exe exec src/ProxPocket.App/bin/Release/net10.0-windows/ProxPocket.Client.dll --selftest

# 界面渲染检查：不弹窗口，把 14 个页面按 100/125/150/200% DPI 渲染成 PNG 到 %TEMP%\proxpocket-ui\，
# 同时在 index.txt 里打印每个 DataGrid 的真实列宽；常用功能按钮另在 96/144 DPI 检查四边描边
./.dotnet/dotnet.exe exec src/ProxPocket.App/bin/Release/net10.0-windows/ProxPocket.Client.dll --screenshot

# 真机探测：探测客户端版本 → 连接 → 设备识别 → 读一张卡并尝试载入它的 dump，结果写 %TEMP%\proxpocket-probe.txt
./.dotnet/dotnet.exe exec src/ProxPocket.App/bin/Release/net10.0-windows/ProxPocket.Client.dll --probe
```

启动行为：主窗口加载时自动探测客户端版本，然后扫描所有串口并连接（在「设备」页可关掉“启动时自动扫描端口并连接”）。
连接成功时控制台只留一行 `[+] 已连接 COM8 · …` 摘要；失败才打印客户端全文。想每次都看全文就勾“连接时显示客户端完整输出”。

### 蓝牙连接（SPP）

Windows 客户端通过经典蓝牙 SPP 虚拟 COM 端口连接，不支持 BLE GATT 直连。TD5322A 需为支持 BLE&SPP
双模的版本，并配置 `AT+MODE=1` 后重启；BLE-only 模块不会创建可供客户端使用的 COM 端口。
在 Windows 蓝牙设置中配对模块并创建 Outgoing COM 端口，然后回到「设备」页刷新端口并选择对应 COM。
模块 UART 默认 115200、8N1、无流控；如 `BLE_CONN`/`SPP_CONN` 状态文本影响 PM3 握手，可先经 UART 配置
`AT+LOG=0` 并重启。蓝牙吞吐低于 USB，读大块数据可能更慢。

界面留空 `proxmark3.exe` 路径或没有设备时，勾「设备」页的“模拟模式”会切到 `FakeTransport`，所有页面都能在没有设备的情况下渲染。

## 发布给别人的版本

本机没有安装 .NET 10 Desktop Runtime 时，`ProxPocket.Client.exe`（apphost）会启动失败并打开 `aka.ms/dotnet-core-applaunch`。
给他人使用要出自包含单文件包；从 `Windows` 目录运行以下脚本，会发布到 `publish/win-x64/` 并生成 exe 的本地 SHA-256 sidecar：

```bash
.\tools\publish-windows.ps1
```

`.sha256` 是本次本地构建的完整性摘要，不是代码签名，也不能证明文件来自官方发布；分发时请通过可信渠道提供该摘要。
发布包只含 UI，仍需把官方客户端目录（`client-v4.23346/`，含 `dictionaries/`）一起给用户，或在“设备”页指向自己的客户端目录。

「设备」页的“探测版本”会显示客户端文件大小、修改时间和 SHA-256，并提示是否与 v4.23346 测试基线一致。
“导出脱敏诊断”只收集应用/运行时版本、经过限制的客户端版本与指纹、连接状态和设备能力摘要；
不写绝对路径、控制台日志、命令历史、UID、dump、密钥或证件数据。发送前仍应自行检查导出的文本。

## dump 与密钥的落盘格式

- 「读取卡片 dump」走 `hf mf dump -f <前缀> --sk`。注意 `hf mf dump` **自己不携带密钥**：不给 `-k` 时客户端会去找
  `hf-mf-<UID>-key.bin`，找不到直接 `Error - can't find …`（这就是真机上“提示没有找到”的来源）。
  本程序先把已知密钥写成 192 字节的 `<前缀>-key.bin`（前 16 个 KeyA + 后 16 个 KeyB，未知位填全 F），
  再用 `-k "<绝对路径>"` 显式传给客户端（`Pm3Service.DumpMifareAsync`）。
- 「保存 dump」按选中格式写；`.json` 由本程序自己拼 `mfc v2` 结构（`blocks` 是“块号 → 32 位十六进制字符串”），
  `.bin` 会顺带写同名 `-key.bin`，`.eml` 每行一个块。载入 `.json` 时同时认字符串和 `{ "data": "…" }` 两种块写法。
- 载入时 `-key.bin` 只当密钥文件解析（`DumpService.IsKeyBin`），不会被误当成 dump；`PickDumpFile` 优先 `.json`，其次 `-dump.bin`。
- 「当前 dump」面板显示文件名 + UID/ATQA/SAK/扇区密钥数，下面是扇区表（扇区 / Akey / 控制位 / Bkey / 状态 / 密钥掩码）和块表（块 / 位置 / 数据 / 字符）。
- 「读卡类型」只跑 `hf search`（依次探测 14A / 14B / ISO15693 / FeliCa / iCLASS / Topaz / LEGIC 等 13.56 MHz 卡型），
  只显示类型和 UID，不读数据块、不填密钥库、不自动 dump；完成后显示命令端到端耗时和 UI 本地解析耗时，便于区分设备/客户端响应与界面处理；
  只有 MIFARE Classic 会更新扇区表，其它卡型会提示去对应页面。
  读 dump 请点「同步当前卡片」，解卡请点「一键解析」。
- 「同步当前卡片」、「读取卡片 dump」只显示本次命令新生成的 dump，不会自动拿磁盘上的历史文件冒充本次读取结果；
  历史文件仍列在“最近输出”中，需要显示时请手动载入。启动和刷新历史文件列表的自检会确认当前 dump 仍为空；
  读取完成后也显示客户端命令耗时和本地解析/载入耗时。读不出数据块时会如实提示需要先拿到密钥。
- 「字典管理 → 导入 RDV4GUI/MAX 密钥」只读 `D:\RDV4GUI260105\User|Client`、`D:\20260415MAX\user|client` 里的
  `<UID>.dic`、`all.dic/key.dic/DFK.dic`、`*-dump.json`、`*-key.bin`，解析成带 UID/扇区/A|B 的密钥记录；不调用也不复刻它们的算法。
- 一键解析/字典扫描解出的密钥表会自动进本地密钥库（`%LOCALAPPDATA%\ProxPocket`），同一密钥按 `密钥+类型+UID+扇区+槽` 去重。

## NTAG / FeliCa / eMRTD / SEOS / 卡余额

这些页面都只是把固件 v4.23346 已有的命令接到界面上，再解析 stdout 里打印出来的字段，没有内置或复刻
Proxmark3-GUI-NEW 等客户端的闭源算法：

- **NTAG / Ultralight**（在「ISO15693 / Ultralight」页）：`hf mfu info` 显示型号、UID、Lock/OTP、版本、容量、签名校验、
  计数器、Capability Container；`rdbl` 按块读；`ndefread / ndefwrite / ndefformat` 读写 NDEF。
  写 NDEF 或格式化要设备页打开写卡开关并二次确认；`ndefformat --erase` 会写 OTP，不可逆。
  NDEF 内容不能含英文分号或单双引号：客户端 `-c` 用分号分隔命令、参数解析器又会吞掉引号，含这些字符时程序直接报错而不是写坏。
- **FeliCa**：`hf felica info` 解析 IDm、Code、NFCID2、制造日期、PMM、IC 型号、MRT、系统码；
  `dump` 把 JSON 写到应用输出目录；`litedump` 只读 Lite 服务，最长约 200 秒；`rdbl` 接受服务号 / 服务码 / 块号 / 元素。
  需要认证的加密服务要有对应密钥，固件不会破解。
- **护照 / 港澳通行证（eMRTD）**：`hf emrtd info` 用证件号 + 生日 + 有效期（YYMMDD）、44 位 MRZ 第二行或 CAN 建立
  PACE / BAC 安全通道，再解析 DG1 的姓名、证件号、国籍、生日、性别、有效期和校验警告；`dump` 用 `--dir` 把全部数据组
  写进应用输出目录下的 `emrtd-时间戳\`（设备页可改输出目录，默认是客户端目录），之后可「离线解析」。dump 里有个人资料，
  不要上传或提交到仓库。
- **HID SEOS**：`hf seos info/gdf/pacs` 只读 ADF、全局目录和 PACS 数据。密钥槽位 0–15 直接传给固件；可选
  `managekeys --load -f <file>` 的 `.bin` 密钥文件。固件只在客户端进程内存里保存密钥，所以加载和读取拼在同一个
  `-c` 调用里，且不传 `-p`，密钥不会进日志。没有正确密钥时如实显示失败，本页不提供猜密钥或写 PACS。
- **卡余额（FMCOS）**：`hf fmcos info` 读主文件 / DF Name / 发卡机构；`balance --type wallet|passbook` 和
  `history --fid 18|19` 读余额与交易记录。需要外部认证时，界面把 `authexternal --id … --key … -k` 和读取链在同一个
  客户端进程里（`-k` 保持射频场）；控制台里密钥显示为 `****`。金额是卡内原始整数，单位由卡应用定义（常见为分），
  不替用户换算；圈存、消费、改透支额度等写卡命令都没有接。

## 一键解析：按卡型分级解密

「一键解析」不是一条 `hf mf autopwn`，而是 `MfcUnlockPipeline` 的 11 级流水线；先 `hf mf info` 给卡片分类，
再按代价从低到高尝试，每步的用时/结果都显示在「解密步骤」面板里，可随时取消：

| # | 步骤 | 命令 / 条件 |
| --- | --- | --- |
| 1 | 识别卡片 | `hf mf info`（偶发选卡失败会重试一次）；解析指纹、魔法卡、PRNG、nonce、后门 |
| 2 | 魔法卡免密钥直读 | `hf mf cgetblk --blk 0` 探针成功 → `hf mf csave` 整卡直读（Gen1a，加不加密都行） |
| 3 | 默认密钥 + 密钥库 | `hf mf chk --1k -* -k …`，63 个内置默认键 + 密钥库候选（≤100 个） |
| 4 | 后门密钥直读 | 见下方“后门卡”说明；成功后整卡数据直接来自 trailer，不需要逐扇区破 |
| 5 | 静态 nonce 恢复 | `hf mf staticnested`（一个已知键做种子）；只有后门键时跳过（客户端不支持 `-c`） |
| 6 | 逐扇区 nested | 普通 nonce 卡，剩下的扇区逐个 `hf mf nested … --tblk T --ta/--tb` |
| 7 | FM11RF08S SEn | 指纹含 RF08S 或 `Static enc nonce` 时 `hf mf sen`，再补一次 `chk` |
| 8 | 弱密钥生成器爆破 | `hf mf brute --emu`（卡号派生、全 0/全 F 变体） |
| 9 | Darkside | 一个密钥都没有、PRNG 又弱时 `hf mf darkside` 撬扇区 0，再 nested 链补齐 |
| 10 | 整本字典 | 仅勾选「允许整本字典」时 `hf mf chk -f <dic>`（慢） |
| 11 | 生成 dump | 密钥齐全后 `hf mf dump -f … -k <key.bin>`；后门/魔法卡已在第 2/4 步拿到整卡数据就跳过 |

卡型覆盖（都有模拟卡自检，见下文）：

- **Gen1a 魔法卡（含全加密）**：第 2 步 csave 免密钥整卡直读，0.5 秒级。
- **支持后门的卡（含全加密）**：第 4 步用 `hf mf rdbl --blk N -c 4 -k <后门键>` 逐块读。固件把 `-c 4/5`
  映射成后门 A/B 认证，全加密卡也不用知道任何扇区密钥；密钥直接从每个扇区 trailer 取（全 0 的屏蔽值不当密钥）。
  批量读是客户端支持的 `-c "cmd1;cmd2;…"` 多命令（一个进程跑 64/256 条 `rdbl`，4K 卡约 10 秒）。
  - `Backdoor key..... same as key A/B`：用扇区 0 的 A/B 键当后门凭据（键类型 4/5）。
  - `detected but unknown!`：先 `hf mf nested --blk 0 -a|-b -k <扇区0键> --tblk 0 --tc 4` 反推后门键（需普通 nonce），再直读。
  - 不用 `hf mf rdsc`：它会把打印出来的 trailer Key B 替换成输入键（固件 `cmdhfmf.c` 里写死的行为），dump 会坏。
- **半加密无漏洞卡**：`chk` 解出一部分 → `staticnested`（静态 nonce）或逐扇区 `nested`（普通 nonce）补齐。
- **全加密无漏洞卡**：`brute`（弱 KDF）→ `darkside` → nested 链；静态 nonce 卡会如实跳过 nested/darkside，
  提示补「附加密钥」或勾整本字典，而不是假装成功。

速度对比：同一张 1K 静态 nonce 卡，老路径 `hf mf chk` 3.3 秒 14/16 + `staticnested` 4.1 秒补齐（**7.4 秒**），
`hf mf autopwn --1k` 跑到 **385 秒**仍未结束；`hf mf info` 加一次 `csave`（魔法卡）总耗时约 **3.1 秒**。
autopwn 慢的根因是对每个候选密钥、每个目标块都单独打一行（100 键 × 16 扇区 ≈ 1600 行，加字典是几万行），
设备端认证本身又是 3-8 毫秒一次。

## 页面

| 页面 | 内容 / 二级页 | 对应命令 |
| --- | --- | --- |
| 设备 | — | `hw version` / 串口枚举 / 客户端探测 |
| 高频卡片 | ISO14443A | `hf search`、`hf mf info`、`hf mf cgetblk/csave`、`hf mf chk`、`hf mf staticnested`、`hf mf nested`、`hf mf autopwn`、`hf mf hardnested`、`hf mf rdbl -c`（后门直读）、`hf mf dump/restore/rdbl/wrbl/eload/sim` + 当前 dump 面板 |
| 高频卡片 | ISO15693 / Ultralight | `hf 15 reader/dump/restore/rdbl/wrbl/writedsfid/csetuid`、`hf mfu info/rdbl/ndefread/ndefwrite/ndefformat/dump` |
| 高频卡片 | FeliCa | `hf felica info/dump/litedump/rdbl`，IDm、系统码、Lite 密钥与块输出 |
| 高频卡片 | 护照 / 港澳通行证 | `hf emrtd info/dump`（PACE / BAC、MRZ / CAN、`--dir` 落盘）、`hf emrtd info --dir` 离线解析 |
| 高频卡片 | HID SEOS | `hf seos info/gdf/pacs`，AID、Privacy / Auth 密钥槽位、可选 `managekeys --load` 密钥文件 |
| 高频卡片 | 卡余额（FMCOS） | `hf fmcos info`、`balance --type wallet\|passbook`、`history --fid 18\|19`，可选链式外部认证 |
| 低频卡片 | — | `lf search`、`lf t55xx detect/read/write/dump/wipe`、`lf em 410x clone` |
| 嗅探采集 | — | `hf sniff`、`lf sniff`、`hf 14a list`、`hf 15 list`、`data plot`、trace 文件列表 |
| 字典管理 | — | 客户端 `dictionaries/*.dic` 增删改、本地密钥库、从 `hf mf chk` 输出回填密钥、导入 RDV4GUI/20260415MAX 密钥 |
| 宏命令 | — | 逐行命令队列（可延时、可循环），等价于简易脚本 |
| 固件刷写 | — | `proxmark3.exe com<N> --flash --image fullimage_v4.23346_pm3max.elf --force --incognito` |
| 命令行 | — | 原始命令输入 + 历史（50 条）+ 中断当前命令 |

「高频卡片」左侧导航只有一项，点开后用顶部的二级标签切换 ISO14443A / ISO15693 / Ultralight / FeliCa / 护照 /
HID SEOS / 卡余额，和参照 GUI 的菜单分组一致，不挤占左侧导航空间。

底部控制台实时显示客户端输出（按 `[+] / [-] / [=] / [?]` 着色），连续的进度符号会合并显示在同一行；“停止当前命令”会杀掉整个子进程树
（Windows Job Object + `Kill(entireProcessTree: true)`）。

## 实现边界

明确没有做的事，界面上也写了，不要当成 bug：

- 嗅探页只做抓包和 trace 查看，不从 trace 提取密钥。
- 不实现 CUID/FUID/UFUID 魔术卡写入。
- 没有付费客户端的“夏天IC助手”CPU 卡算法，也没有分区 tier（钻石版/密狗/★）。
- 没有从 Proxmark3-GUI-NEW 复刻护照 / 港澳通行证 / 卡余额算法：eMRTD、SEOS、FMCOS 页面只调用固件命令和解析打印字段；
  SEOS / FMCOS 遇到密钥要求就如实失败，不内置尝试密钥、不绕过认证。
- 固件页只刷 `D:\ProxPocket` 里已有的官方 fullimage，不含复刻的“固件专刷”镜像。
- 扇区表里的“控制位”列显示 dump/`hf mf chk` 给出的访问条件原始 12 位十六进制值，未做按位解码成读/写/递增key。

## 验证情况

真机（COM8 + PM3Max-OpenFW v4.23346）已验证：

- 客户端探测 → `v4.23346`
- 连接 → `LooksSuccessful=true`，握手锚点 `[+] Communicating with PM3 over USB-CDC`、`[+] Max frame size: 624 bytes`、`[+] Emulator memory: 8192 bytes`
- 设备识别 → `PM3 GENERIC / v4.23346 / PM3Max / AT91SAM7S512 Rev B / caps 与客户端匹配 / emu 8192B`，`IsPm3MaxFamily=true`
- `hf 14a reader` → UID `A51FA6FD`，`PickDumpFile` 选中 `hf-mf-A51FA6FD-dump-003.json`，`DumpService.Load` 读回 64 块 / 16 组密钥 / UID 一致
- 分步破解计时（密钥库为空）：第 1 步 `hf mf chk --1k -*` 3.3 秒解出 14/16；第 2 步 `hf mf staticnested --1k --blk 0 -a -k FFFFFFFFFFFF` 4.1 秒补齐扇区 02、15 → 16/16，合计 7.4 秒
- 同一张卡用 `hf mf autopwn --1k`（不带字典）跑到 385 秒仍未结束，已放弃作为默认路径
- 这张卡是静态 nonce 卡：`hf mf nested` 直接 `[!] Static nonce detected. Quitting...` 并提示改用 `hf mf staticnested`
- 新版流水线在卡 `7071E606`（Gen1a 魔法卡 + 后门，弱 PRNG）上跑通：`--probe` 里 11 步约 3.1 秒，
  第 1 步 `info` 2.4 秒、第 2 步 `csave` 0.7 秒直接拿到 64 块整卡 dump，其余步骤全部按“密钥已齐”跳过；
  生成的 `hf-mf-7071E606-*.json` 重新载入为 64 块 / 16 组密钥，块数据与卡上一致（`blocks` 不再是全 0）
- `hf mf info` 偶发一次选卡失败（同一次会话里紧接着的 `cgetblk`/`csave` 正常），流水线现在会重试一次再分类
- 「读卡类型」改走 `hf search` 后在 COM8 实测：14A 命中 `7071E606` / ATQA `0004` / SAK `08` / `MIFARE Classic 1K`，
  14B/ISO15693/iCLASS/FeliCa 段无卡正常走完；按钮不再读数据块或跑 dump

无硬件已验证（`--selftest` 断言）：

- 14 个页面渲染（8 个导航页 + 高频卡片二级页）、固件 tag/家族/模拟器/caps 匹配与不匹配、14A UID 与型号解析、`hf mf chk` 密钥表解析
- `hf search` 解析：14A（UID/ATQA/SAK/M1 型号）、ISO15693 的 `UID....`、FeliCa 的 `IDm:`、无卡输出
- NTAG / Ultralight：`hf mfu info` 的型号/UID/签名/CC/NDEF 容量、`rdbl` 块行
- FeliCa：`info` 的 IDm/Code/制造日期/系统码/IC 型号、`rdbl` 块行
- eMRTD：`info` 的证件类型、姓名、证件号、生日、有效期、认证结果、会话和校验警告
- HID SEOS：ADF、加密 / MAC 算法、RND.ICC、PACS 标签 / 值、响应码和 `Likely wrong …` 错误行
- FMCOS：主文件 / DF Name / 发卡机构 / 状态字、钱包余额、8 列流水行
- `hf mf info` 的 UID/密钥行/后门三种形态（密钥、`same as key A/B`、`detected but unknown!`）、FM11RF08S 分类
- `hf mf rdbl` 块行解析（数据块、无空格 trailer、行尾 ascii 带 `|` 也不串行）与失败行不产块
- 16 扇区合成 dump 的 `.json` / `.eml` / `.bin` 往返：密钥 16 组、块 64、UID `A51FA6FD` 都能读回（就是“导出后再导入全是 0”那条回归）
- `-key.bin` 识别与往返、`PickDumpFile` 优先 dump 不选 key.bin
- 模拟卡跑完整流水线（`SimulatedCardTransport`，按真机输出格式回放 `info/cgetblk/csave/chk/staticnested/nested/darkside/rdbl/dump`）：
  1. **全加密 + 明文后门**：chk 全灭 → 第 4 步后门直读 64 块 / 16 扇区，dump 回读块数据正确；
  2. **全加密无漏洞 + 弱 PRNG**：darkside 撬出扇区 0 → nested 链补齐 16/16 → dump；
  3. **半加密无漏洞（普通 nonce）**：chk 4 扇区 → staticnested 如实报 Normal nonce → nested 补 12 个 → dump；
  4. **Gen1a 魔法卡**：第 2 步免密钥直读 16/16，不再跑 dump 命令；
  5. **后门未知 + 半加密**：`nested --tc 4` 反推后门键 → 后门直读 16/16。
- `--screenshot` 渲染 14 张页面 PNG 并打印真实列宽；`CheckButtonBorders` 在 96/144 DPI 下各渲一次按钮，
  逐条边数深色像素确认四边都在（当前模板和老的 1px 描边写法都过，说明这个离屏路径复现不出缩放下的裁边，
  新模板把边画在框内只是更保险）
- 旧客户端密钥目录扫描（只打印数量，不断言）：本机 5 张按 UID 记录的卡、825 个候选密钥、15 个文件

未验证，只做过命令拼装和 UI 自检：真卡上点 GUI 按钮走完 `读卡类型 → 同步当前卡片 → 导出 → 再导入 A/B 密钥`
（探针已经把读卡、挑文件、载入这三步在真卡上跑通了，剩导出/导入的按钮路径没手点）、
`hf mf restore`、`hf 15 *`、`hf mfu *`（含 NDEF 读写/格式化）、`hf felica *`、`hf emrtd *`、`hf seos *`、
`hf fmcos *`、`lf *`、嗅探、固件刷写。这些路径依赖具体卡片/设备状态，需要在真卡上按页面逐步跑一遍再宣称可用。

## 已知现象

- 本次 `hw version` 输出里 `FPGA firmware... chip mismatch`（期望 `XC3S100E`，识别到 `2s300avq100`，且无 `.bin`）。
  程序只如实显示，不做处理；这通常影响 HF 采集/嗅探的位率精度，不影响 `hf 14a` 一类的读写。
- 官方客户端退出码不可靠（串口不存在也返回 0），因此“成功/失败”一律按 stdout 判定，见 `Pm3OutputParser.Classify`。
- capabilities 不一致只在报错行体现：`Capabilities structure version sent by Proxmark3 is not the one expected by this client! (v10 != v11)`，
  `hw version` 正常输出里没有 caps 行。
- 后门能力受固件参数限制，界面上按能力如实降级：
  `hf mf rdsc` 会把打印的 trailer Key B 替换成输入键（`cmdhfmf.c` 的 `CmdHF14AMfRdSc`），所以后门直读只用 `rdbl`；
  `hf mf staticnested` 没有 `-c`，只有后门键当种子时这一步用不了；
  普通 `hf mf nested` 遇到静态 nonce 会退出——所以“后门未知 + 静态 nonce”的卡既不能反推后门键、也不能 nested，
  流水线会明确提示补「附加密钥」或查字典，不会伪造成功。
