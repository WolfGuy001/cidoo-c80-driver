# 架构

[English](architecture.md) | [Русский](architecture.ru.md) | [中文](architecture.zh.md)

状态：**OpenCidoo 0.7.0** —— C# 12 / .NET 8，WPF，纯 Win32 HID。阶段 1–7（Core + Hid + CLI、
完整只读配置备份与恢复、灯光/键位/设置/宏/磁轴写入、带 EN/RU/ZH 本地化的 WPF 桌面应用）均已实现
并在真实 C80 上验证通过；固件 / bootloader 不在范围内。

> **目前支持的设备：** 仅 **CIDOO C80**（USB VID `0x2E3C` / PID `0xC368`）。其他设备将在后续版本
> 中支持。

## 原则

1. **离线且自包含。** 运行时不发起任何网络调用。无浏览器，无厂商服务。
2. **无内核驱动。** 键盘是标准 HID 设备；用户态 HID API 已足够。
3. **传输层无第三方运行时依赖。** 对 `setupapi.dll`、`hid.dll` 和 `kernel32.dll` 的纯 P/Invoke
   代码量很小，已在 C80 上验证，并保持应用供应链干净。
4. **先读后写，在硬件上验证。** 只有数据包布局经实时抓包确认、且结果状态可在键盘上观察到之后，
   才会添加对应的写入功能。
5. **能力门控。** UI 和 API 只暴露 handshake `SupportData` 中声明的功能（必要时辅以按型号的元数据）。

## 项目

```
src/
  OpenCidoo.Core/            net8.0，不依赖 Win32/UI                              [已实现，阶段 1-2]
    Protocol/            Packet、CommandId，以及状态、product info、灯光、键位、
                         custom light、宏、SOCD、轴体、dead band、advanced keys、
                         触发配置 / 逐键数据、poll rate、休眠定时的解析器
    Transport/           IHidTransport（63 字节数据包，不含 report ID）
    Session/             CommandRequest、SessionOptions、DeviceSession（单包 + 分页读取）
    Backup/              ConfigReader、ConfigRestorer、DeviceBackup 模型、BackupJson
    Commands/            LightingService（阶段 3）、KeymapService + SettingsService + StoringWaiter
                         （阶段 4）、MacroService（阶段 5）、MagneticService：触发点、dead band、
                         轴体/开关类型、SOCD、触发测试模式（阶段 6）                             [完成]
    Model/               C80KeyLayout（82 个物理按键 -> 132 个槽位）                         [阶段 7]
  OpenCidoo.Hid/             net8.0-windows                                       [已实现，阶段 1]
    HidDeviceEnumerator  SetupAPI 枚举、usage page/usage 过滤、通过 access=0 读取元数据
    HidDevice            CreateFile + overlapped ReadFile 循环 + overlapped WriteFile
    Native/              P/Invoke 声明
  OpenCidoo.Cli/             net8.0-windows, opencidoo.exe                          [已实现，0.7.0]
    probe | info | dump | backup | restore | light | keys | settings | macros | magnetic
  OpenCidoo.App/             net8.0-windows WPF (MVVM)                            [已实现，0.7.0]
    MainWindow + Views (Device, Lighting, Keys, Key test, Macros, Magnetic, Settings, About)
    ViewModels（每页一个，DeviceService 持有单一串行会话并支持自动重连）
    Services/DeviceService（单一 HID 会话、热插拔监视器、重连 + 页面重载）
    Infrastructure/Localization（EN/RU/ZH 词典，运行时切换语言），
    Infrastructure/ThemeManager、WindowBackdrop（DWM Mica、深色标题栏、圆角）
    Themes/Light.xaml、Themes/Dark.xaml、Themes/Styles.xaml（Fluent 控件、键帽按钮）
    Assets/opencidoo.ico（原创应用图标：蓝色键帽配粉色爱心）
tests/
  OpenCidoo.Core.Tests/      xUnit：实时抓包 golden 数据包、会话、解析器、服务、JSON、
                             恢复、手柄模式、触发事件                                     [171 个测试]
```

### 数据流

```
WPF ViewModel / CLI
        │  强类型命令（例如 SetLightConfig）
        ▼
DeviceSession  ──▶  IHidTransport (HidDevice)
  队列，同时仅一个请求      WriteFile: [0x01][cmd][params...]
  响应匹配 + 超时           Read loop:  [0x01][cmd][data...] → packet[63]
  重试策略、心跳            └─▶ 等待者 / PacketObserved / Trace
        ▼
数据包编解码 (OpenCidoo.Core)
```

已实现细节（阶段 1）：

- `DeviceSession` 串行化请求（`SemaphoreSlim`，同时仅一个在途），写入前登记响应等待者，匹配响应
  （默认：相同命令字节；product info：命令 `0x0D` 且第 0 页），按每次尝试超时重试（默认 500 ms，
  重试 2 次），并暴露 `Trace`（所有 TX/RX 数据包）和 `PacketObserved`（所有收到的数据包，包括
  未经请求的）。
- `HidDevice` 以 `FILE_FLAG_OVERLAPPED` 打开集合，使用专用读线程 + overlapped `ReadFile` 并等待
  （I/O 事件、取消），去掉 report ID，补齐到 63 字节，并写出 64 字节报告（`0x01` + 63 字节）。
  关闭时取消挂起的 I/O，并在释放句柄前等待读线程结束。
- `HidDeviceEnumerator` 以 `desiredAccess = 0` 打开集合读取元数据，因此也能列出键盘/鼠标集合；
  只有 `0xFF1B/0x91` 集合以读写方式打开。
- 分页读取（阶段 2）：`DeviceSession.ExecuteCollectAsync` 发送请求并收集匹配的数据包，直到
  "最后一页" 谓词触发，或在最后一个数据包之后设备空闲 `idleTimeoutMs`。响应超时只作用于第一个
  数据包；分页读取仅在一个数据包都没收到时才重试。每次尝试一个 `Timer` 在空闲时结束收集；在共享
  请求门控上始终只有一个请求在途。
- `ConfigReader`（阶段 2）按协议顺序读取完整配置：身份 → 灯光（主/侧列表 + 配置、custom-light
  L0/L1）→ 键位 default/Fn 页 + Fn 可编辑性 → 10 个宏槽位 → advanced keys → SOCD 数据/电源 →
  轴体类型 → dead band → 触发配置 + 132 个逐键触发槽位 → poll rate、休眠定时、锁定标志。功能读取
  受 handshake 能力标志门控（`IsCustomLight`、`IsSocd`、`IsMoreSwitch`、`IsDeadBand`、
  `IsPollRate`）；逐键触发读取在连续 3 次失败且从未成功时中止。
- 备份 JSON（`docs/backup-format.zh.md`）保存解析后的字段、各功能的原始页数据包，以及所有 TX/RX
  数据包的 `transactions` 列表（可禁用）。
- 灯光写入（阶段 3）：`LightingService` 读取配置/模式，写入完整的 `0x07`/`0x08` 配置数据包（与
  厂商应用一样 fire-and-forget），以每页 ACK（`0x09 [1]=layer`）读写 8 个 custom 逐键颜色页（如果
  第一个 ACK 超时则回退为 fire-and-forget），CLI 通过读回校验每次写入。写入逐键颜色会让 C80 自动
  将主灯切换到模式 `10`。
- 键位/设置写入（阶段 4）：`KeymapService` 将一层读作 528 字节镜像（10 页），以每页 ACK
  （`0x18 [1]=0x00/0x02`）写入全部 10 页（回退为 fire-and-forget），随后 `StoringWaiter` 每
  60 ms 轮询 handshake 的 `isStoringData` 位（250 ms 稳定窗口直到观察到一次干净的等待，2000 ms
  超时）。`SettingsService` 写入锁定标志（`0x14`）、休眠定时（USB 上未验证）和 poll rate
  （`0x21` sub `0x09`）；CLI 通过新的 handshake 校验标志，通过读取命令校验 poll rate。
  `C80KeyLayout` 提供 `--key NAME` 所需的物理按键名称和标准 HID usage。
- 宏写入（阶段 5）：`MacroService` 读取槽位（5 页），将 256 字节槽位镜像作为 5 页写入
  （`0x19 [1]=slot`，每页 ACK `0x19 [1]=slot`，可回退为 fire-and-forget），用 `delMacroValue` +
  全零镜像清除。把宏绑定到按键就是一个普通键位槽位（`code1=0x10`，`hidCode` = 物理按键 usage，
  `code3` = 宏槽位），通过 `KeymapService` 写入。
- 磁轴设置（阶段 6）：`MagneticService` 读写逐键触发（`0x21` [4]=`0x18` 分组，fire-and-forget，
  逐键读回校验；重置 sub `0x06`）、dead band（`0x26`，5 页带 ACK）和轴体类型（`0x25`，3 页带
  ACK）并采用读-改-写，SOCD 数据（`0x24`，2 页带 ACK）与电源开关，手柄模式（`0x14` [1]=`0x03`
  [4]=`0x01` [5]=mode；当前模式由手柄固件 product id 推导：`0xC366` → 1，`0xC367` → 2，否则 0
  —— 只写，不可读）以及触发测试模式（`0x21` [4]=`0x18` [5]=`0x02` 进入，携带 22 个列位掩码；
  `[5]=0x03` 退出；按键移动时键盘推送未经请求的行程事件 `0x21` [5]=`0x01` row/col/travel）。
  分页/ACK 写入沿用厂商模式（100 ms ACK 等待，fire-and-forget 回退）。校准/ADC 和 advanced keys
  尚未暴露。
- 恢复（0.7.0）：`ConfigRestorer` 接收解析后的 `DeviceBackup`，并写回灯光（main/side 配置 + 逐键
  L0/L1）、键位层、宏、SOCD、轴体类型、dead band、全部 132 个触发点以及设置（锁定标志、poll
  rate、手柄模式），并对每个部分做读回校验。可通过 `RestoreOptions` 跳过部分
  （`--no-lighting ... --no-triggers`）；写入仍经过常规服务，绝不触碰 bootloader。
  命令：`opencidoo restore --in`。
- 桌面应用（阶段 7，0.7.0 扩展）：WPF MVVM，无第三方包。`DeviceService` 持有单一 HID 会话，串行化
  所有页面操作，并每秒运行一次监视器，检测键盘断开，在重新插拔或修改 poll rate 引起的短暂 USB
  重新枚举后自动重连；设备恢复后当前页面重新加载数据。各页面 ViewModel 在激活时加载数据，并通过
  与 CLI 相同的 Core 服务执行写入。`WindowBackdrop` 设置 DWM 圆角、深色标题栏属性和 Windows 11
  Mica 背景（`DWMWA_SYSTEMBACKDROP_TYPE = 2`，`DwmExtendFrameIntoClientArea(-1)`，WPF 透明背景，
  `WindowChrome GlassFrameThickness=-1`）；在较旧的 Windows 上回退为纯色主题背景。主题是两个
  `ResourceDictionary` 文件（`Light.xaml` / `Dark.xaml`），运行时切换；控件（按钮、开关、滑块、
  文本框、下拉框、导航列表、键帽按钮、调色板色块）在 `Styles.xaml` 中定义样式。可视化键盘在
  640 x 264 画布上使用 `C80KeyLayout` 的布局矩形，供 Lighting 逐键编辑器、Keys 页面和 Key test
  页面共用。`Localization` 保存 EN/RU/ZH 词典；在标题栏切换语言会无需重启地重建当前页面，并保存
  到 `%LOCALAPPDATA%\OpenCidoo\settings.json`。应用接受可选启动参数：
  `OpenCidoo.exe [page] [light|dark] [en|ru|zh]`。关闭窗口时会等待设备正常关闭（包括退出触发测试
  模式）后才真正关闭窗口。

## 安全规则

- 连接时：handshake `0x01`、product info `0x0D`、序列号 `0x15`；缓存能力。在用户要求或应用为
  显示而加载配置之前不进行任何写入。
- 在一次会话的首次写入前，提供/执行原始备份转储。
- 构造任何功能写入前检查能力；不支持的功能隐藏/禁用。
- `ENTER_BOOTLOADER`（`0x0B`）、固件更新和恢复出厂设置绝不隐式触发；在其余部分验证完毕前，
  bootloader/固件不在范围内。
- 对每个 TX/RX 数据包进行结构化日志（hex）以便诊断；无遥测，无网络。

## 界面方向（阶段 7）

界面遵循 Fluent Design（Mica、导航栏、卡片、浅色/深色、Segoe UI Variable、系统强调色）——
原创布局与原创应用图标，而非复制其他应用的布局或资源：

- 通过 `DwmSetWindowAttribute` 实现 Mica 背景（`DWMWA_SYSTEMBACKDROP_TYPE`、
  `DWMWA_USE_IMMERSIVE_DARK_MODE`、圆角），自定义标题栏延伸到客户区。
- 左侧导航栏带图标（Device、Lighting、Keys、Key test、Macros、Magnetic、Settings、About）；
  页面标题 + 圆角卡片分区、开关行和滑块采用 Fluent 风格。
- Segoe UI Variable；浅色/深色主题跟随 Windows；系统强调色。
- 原创应用图标（`Assets/opencidoo.ico`）：圆角渐变底板，带浅蓝色键帽和粉色爱心。
- 界面本地化为英文、俄文和简体中文；标题栏中有语言切换器。
- 所有自定义样式都放在 `OpenCidoo.App/Themes` 下的 WPF 资源字典中；不依赖 WinUI/Windows App
  SDK。

## 验证计划

| 阶段 | 交付物 | 验证方式 | 状态 |
|---|---|---|---|
| 0 | 研究文档、解码工具、实时探测 | 从 C80 读取 handshake + product info | 完成 |
| 1 | `OpenCidoo.Hid` + `OpenCidoo.Core` 会话 + CLI `info`/`dump` | CLI 在 C80 上复现 `docs/protocol.zh.md`；26 个单元测试 | **完成** |
| 2 | 读取完整配置（灯光、键位、宏、设置）到备份 | 备份往返一致；手动修改后的变化能被捕获 | **完成** — `opencidoo backup`，1.9 s，448 个数据包，75 个测试 |
| 3 | 灯光写入（灯效、逐键） | 从 CLI 修改灯光，在设备上观察，重新插拔后仍保留 | **完成（读回）** — `opencidoo light set`、`opencidoo light perkey set`；83 个测试；原始状态已恢复。重插拔持久化待人工确认 |
| 4 | 键位 / Fn / 设置写入 | 重新映射一个按键，按下，验证；从备份恢复 | **完成（读回）** — `opencidoo keys set/clear`、`opencidoo settings set`；槽位 A→B（default）和 S→C（Fn），lockWin 1→0→1，poll rate 8→4→8；原始状态已恢复；127 个测试 |
| 5 | 宏 | 在硬件上录制并播放宏 | **完成（读回）** — `opencidoo macros set/bind/clear`；写入并读回含 2 个步骤的槽位 0，绑定到按键槽位 68，之后解除绑定并清除；142 个测试。物理按键回放留待人工检查 |
| 6 | 磁轴设置（dead band、rapid trigger、SOCD、校准、poll rate、手柄） | 读-改-写往返 + 可观察效果 | **完成（读回）** — `opencidoo magnetic trigger/deadband/axis/socd ...`；按键 68 触发 170→200→170 + reset，按键 68 dead band 5/7 + reset，axis 0x14 被规范化为 0x07 后恢复 0x13，SOCD 配置 + power 开/关；最终状态与测试前备份一致；158 个测试。校准/ADC 和 advanced keys 未暴露 |
| 7 | WPF 应用 | 在 C80 上手动使用；断网可用 | **完成** — Fluent UI（Mica、导航栏、卡片、浅色/深色、原创图标），页面 Device/Lighting/Keys/Macros/Magnetic/Settings/About；每个页面都在真实 C80 上启动并做视觉检查（浅色 + 深色）；CLI/Core 写入已验证；应用写入走同一套带读回校验的服务 |
| 8 | 0.7.0 完善 | 恢复、自动重连、本地化、按键测试、手柄模式 | **完成** — `ConfigRestorer` + `opencidoo restore --in` 在爱心备份上实测通过（每个部分读回，46 键爱心图案恢复）；Key test 页面 + 触发测试开/关在 C80 上实测；手柄模式数据包已记录（C80 上只观察到模式 0）；EN/RU/ZH 语言切换；应用在 USB 重新枚举后自动重连；171 个测试 |

## 待定事项

- 是否发布便携式自包含单文件构建（`dotnet publish -r win-x64 --self-contained`）——建议用于
  release。
- 更广泛的设备支持（其他 CIDOO / Witmod 型号）——目前仅支持 CIDOO C80。
- 界面中的 advanced keys（`0x22`）和校准/ADC 子命令——已记录，尚未暴露。
