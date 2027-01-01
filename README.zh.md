# OpenCidoo

[English](README.md) | [Русский](README.ru.md) | [中文](README.zh.md)

适用于 **CIDOO C80** 键盘的离线原生 Windows 应用和命令行工具——用来替代厂商仅支持浏览器的
WebHID 配置网页（`cidoo.illumipc.com`）。

> **状态：** 版本 **0.7.0** —— 协议核心、纯 Win32 HID 传输、CLI、完整配置备份与恢复、灯光 /
> 键位 / 设置 / 宏 / 磁轴写入，以及 WPF 桌面应用（英文、俄文、简体中文本地化）均已实现，并在
> 真实 C80 的 USB 连接上验证通过（171 个单元测试全部通过）。固件 / bootloader 不在范围内。
>
> **目前仅支持 CIDOO C80**（USB VID `0x2E3C` / PID `0xC368`）。其他设备将在后续版本中支持。

键盘是标准 USB HID 设备。其厂商配置器是一个通过 WebHID 与键盘通信的网页，协议就是普通的
二进制报告。设备本身不需要浏览器、云端、内核驱动或任何厂商软件。OpenCidoo 直接在 Windows HID
API 之上重新实现了这套协议。

## 设备

| | |
|---|---|
| 型号 | CIDOO C80 |
| USB VID / PID | `0x2E3C` / `0xC368` |
| 配置接口 | HID 集合，usage page `0xFF1B`，usage `0x91`（vendor-defined） |
| 报告 | 线上 64 字节：report ID `0x01` + 63 字节负载 |
| Product info (`0x0D`) | `W669,34,KB,ML,QK75EHEARGB,V3.22.00` |
| 构建时间 (`0x0D` 第 1 页) | `Aug 20 2026,14:41:39` |
| 能力（handshake `0x01`） | any-key calibration, custom per-key lighting, more-switch, poll rate, dead band, music rhythm, report key settings, SOCD, gamepad mode, rapid trigger (RS / RKRT), calibrated, lockWin |

## 工作原理

- 传输：HID report ID `0x01`，63 字节数据包，首字节为命令（`packet[0]`）。
  详见 [docs/protocol.zh.md](docs/protocol.zh.md)
  ([English](docs/protocol.md), [Русский](docs/protocol.ru.md))。
- 官方网页驱动的分析见
  [docs/web-driver-research.zh.md](docs/web-driver-research.zh.md)
  ([English](docs/web-driver-research.md), [Русский](docs/web-driver-research.ru.md))。
- 设备端没有认证、加密或签名：任何能打开该 HID 集合的进程都可以配置键盘。在 Windows 上就是
  用户态下的 `CreateFile` + `ReadFile` / `WriteFile`，无需内核驱动，也无需管理员权限。

## 技术栈

| 层 | 选择 | 原因 |
|---|---|---|
| 语言 / 运行时 | C# 12, .NET 8 (LTS) | 已安装的 SDK、快速的桌面开发、单一自包含 `.exe` |
| HID 传输 | 通过 P/Invoke 直接调用 Win32（`setupapi.dll`, `hid.dll`, `kernel32.dll`） | 零第三方依赖；已在 C80 上验证；对超时、取消和热插拔有完整控制权 |
| 协议核心 | `OpenCidoo.Core` 类库，不依赖 UI 或 Win32 | 可单元测试的数据包编解码、命令队列、设备会话、备份 / 恢复 |
| 图形界面 | WPF（MVVM，无第三方包） | 随 .NET Windows Desktop 运行时一起提供，无需处理 NuGet / 打包 |
| CLI / 诊断 | `OpenCidoo.Cli` 控制台工具（`opencidoo.exe`） | `probe`, `info`, `dump`, `backup`, `restore`, `light`, `keys`, `settings`, `macros`, `magnetic` |
| 测试 | xUnit | 来自实时抓包的 golden 数据包测试（171 个测试） |

### 界面设计

界面遵循 **Fluent Design**：通过 DWM 实现 Mica 背景、自定义标题栏、左侧导航栏、圆角卡片、
Segoe UI Variable 字体、跟随 Windows 的浅色 / 深色主题（标题栏可切换）、强调色，以及原创
应用图标（蓝色键帽配粉色爱心）。界面支持英文、俄文和简体中文，可在标题栏切换语言，并保存在
`%LOCALAPPDATA%\OpenCidoo\settings.json`。

## 截图

按键盘位调色编辑器：调色板、hex 输入框，以及在键盘布局上画出的爱心（英文，浅色主题）：

![Lighting 页面](docs/images/app-lighting.png)

| Русский | 中文（深色主题） |
|---|---|
| ![Подсветка](docs/images/app-lighting-ru.png) | ![灯光](docs/images/app-lighting-zh.png) |

深色主题下的设置页（锁定标志、回报率、休眠定时、手柄模式、语言切换）：

![深色主题下的设置页](docs/images/app-settings-dark.png)

实时按键测试（"прозвонка"）——按下按键时磁轴行程值从键盘实时推送，不修改任何配置：

![Key test 页面](docs/images/app-keytest.png)

## 仓库结构

```
src/
  OpenCidoo.Core/        net8.0 — 协议编解码、DeviceSession、Lighting/Keymap/Settings/Macro/Magnetic
                         服务、ConfigReader、ConfigRestorer、备份 JSON
  OpenCidoo.Hid/         net8.0-windows — Win32 HID 传输（SetupAPI + overlapped I/O）
  OpenCidoo.Cli/         net8.0-windows — opencidoo.exe: probe | info | dump | backup | restore |
                         light | keys | settings | macros | magnetic
  OpenCidoo.App/         net8.0-windows WPF 桌面应用（OpenCidoo.exe，Fluent UI，EN/RU/ZH）
tests/
  OpenCidoo.Core.Tests/  xUnit 测试（实时抓包 golden 数据包、会话、解析器、服务、备份、恢复）
docs/
  protocol.zh.md         CIDOO C80 HID 协议（逆向整理）
  backup-format.zh.md    备份 JSON 格式（schema v1）
  web-driver-research.zh.md 官方在线驱动的构建与加载方式
  architecture.zh.md     架构、安全规则、路线图
  *.md, *.ru.md          英文原文与俄文译本（中文页面链接于此）
tools/
  research/              检查厂商打包文件的辅助工具（仅开发用，不随产品发布）
research/                仅本地：厂商 app.js 导出和临时脚本（已加入 .gitignore）
```

`research/` 不会公开：其中包含厂商的 JavaScript 打包文件。仓库只包含我们自己的文档和代码。

## 构建与运行

需要 Windows 10/11 和 .NET 8 SDK（或更新版本）。

```powershell
dotnet build OpenCidoo.sln
dotnet test OpenCidoo.sln
dotnet run --project src/OpenCidoo.Cli -- probe
dotnet run --project src/OpenCidoo.Cli -- info
dotnet run --project src/OpenCidoo.Cli -- backup
dotnet run --project src/OpenCidoo.Cli -- restore --in backup.json
dotnet run --project src/OpenCidoo.App
```

编译出的 CLI 可执行文件为 `opencidoo.exe`；应用为 `OpenCidoo.exe`，接受可选参数：
`OpenCidoo.exe [page] [light|dark] [en|ru|zh]`，其中 `page` 为 `device`, `lighting`, `keys`,
`macros`, `magnetic`, `keytest`, `settings`, `about` 之一。

### CLI 速查

- `opencidoo probe [--vid 2E3C] [--pid C368] [--all]` — 列出 HID 接口，并标记 `[config]`。
- `opencidoo info` — handshake、product info、序列号、解码后的能力。
- `opencidoo dump` — 上述命令的原始 TX/RX hex。
- `opencidoo backup [--out file.json] [--no-triggers] [--no-trace]` — 将完整配置读入 JSON 备份；
  格式见 [docs/backup-format.zh.md](docs/backup-format.zh.md)。
- `opencidoo restore --in file.json [--no-lighting] [--no-keymap] [--no-macros] [--no-triggers]` —
  将备份写回（灯光、键位、宏、SOCD、轴体类型、dead band、触发点、设置），并对每个部分做读回校验。
- `opencidoo light get | set <main|side> ... | perkey get|set ...` — 灯效配置与逐键颜色
  (`0x07`/`0x08`/`0x09`)。
- `opencidoo keys get | set | clear ...` — 键位层（`0x18`，default 和 Fn，等待存储）。
- `opencidoo settings get | set ...` — 锁定标志、回报率、休眠定时。
- `opencidoo macros get | set | bind | clear ...` — 宏槽位（`0x19`）。
- `opencidoo magnetic get | trigger ... | deadband ... | axis ... | socd ...` — 磁轴设置
  （`0x21`, `0x24`, `0x25`, `0x26`）。

每次写入都会报告键盘是否确认（`ACK`），并通过读回数值来校验结果。示例：

```
opencidoo light set main --brightness 4 --speed 1 --fg FF8800
opencidoo light perkey set --layer 0 --index 68 --color FF2D55
opencidoo keys set --layer default --index 68 --key B
opencidoo macros set --slot 0 --steps "B:down:30,B:up:10"
opencidoo macros bind --slot 0 --layer default --index 68
opencidoo magnetic trigger set --index 68 --mode 0 --travel 200 --interval1 1 --interval2 1
opencidoo magnetic deadband set --index 68 --top 5 --bottom 7
opencidoo magnetic socd power on
```

## 桌面应用

`src/OpenCidoo.App` 是 Fluent Design 风格的 WPF 应用（见 `docs/architecture.zh.md`）。它通过与
CLI 相同的 `OpenCidoo.Core` 服务与键盘通信，因此每次写入都有 ACK、必要时等待 flash 保存，并通过
读回数值校验。

- **Device** — 产品、固件、构建时间、序列号、连接模式、电池、能力标签、原始 SupportData；
  **Refresh**、**Save backup…**（JSON，与 `opencidoo backup` 同一格式）和 **Restore from
  backup…**（需确认，恢复所有部分并校验）。
- **Lighting** — 主 / 侧灯效配置（通道、灯效、亮度、速度、方向、前后景色、定时、full colour、
  power），带读回校验；逐键调色编辑器：75% 键盘布局、调色板、hex 输入、填充 / 清除以及层写入
  （L0/L1）。
- **Keys** — 可视化的 default/Fn 键位层：点击按键，分配标准 HID 键或恢复默认；非默认绑定会高亮
  并带标记（宏绑定显示 `M<slot>`）。
- **Macros** — 10 个槽位，步骤编辑器（按键、按下 / 抬起、延迟），保存 / 清除，绑定到 default
  或 Fn 层的某个按键。
- **Magnetic** — 逐键触发设置（单个槽位或全部 132 个）、dead band、轴体类型、SOCD power/配置。
- **Key test（按键测试 / прозвонка）** — 实时磁轴行程测试：进入固件的触发测试模式，在键盘画布上
  显示每个按键的行程（可选锁定最大值）。停止或离开页面会把键盘恢复为正常输入；不修改任何配置。
- **Settings** — 锁定标志、回报率、休眠定时（仅供参考）、手柄模式；在固件允许处做读回校验。
- **About** — 版本、支持的设备（目前仅 CIDOO C80）及免责声明。

其他行为：

- **自动重连** — 后台监视器每秒检查 HID 会话，在重新插拔线缆或修改回报率导致的短暂 USB
  重新枚举后自动重连；键盘恢复后当前页面会重新加载数据。
- **语言** — 标题栏中的英文、俄文和中文；切换后当前页面会以新语言重建，无需重启应用。

## 本地化

- 界面：英文（默认）、俄文、简体中文。
- 文档：每个页面都有 `.ru.md` 和 `.zh.md` 译本，通过语言切换链接互链。
- CLI 输出保持英文。

## 已知限制

- 目前仅支持 CIDOO C80（USB）；其他设备将在后续版本中支持。
- 蓝牙 / 2.4 GHz 模式和休眠定时写入尚未验证（C80 只在无线模式下报告休眠定时）。
- 手柄模式 1/2 对应手柄固件 PID（`0xC366` / `0xC367`）；在 C80 上只观察到模式 0，非零模式在此
  硬件上未验证。
- 轴体类型代码由固件校验（例如 `0x14` 读回为 `0x07`）；界面会报告此类不一致。出厂值为 `0x13`。
- Advanced keys (`0x22`) 和校准 / ADC 子命令已记录在 `docs/protocol.zh.md`，但尚未在界面中提供；
  实时行程检查由按键测试页面覆盖。
- 固件更新 / bootloader (`0x0B`) 不在范围内。这是唯一有变砖风险的操作。
- 宏延迟字段的语义（步骤前 / 后）以及绑定宏的物理回放仅通过读回校验，未经自动化按键测试。

## 安全原则

- 写入前先从键盘读取全部内容；保留初始状态的原始备份。
- 一次只发一条命令，按响应命令字节匹配，带超时和有限重试（厂商驱动使用同一模型：队列、
  600 ms 过期窗口、5 ms 写入间隔、心跳 `0x01`）。
- 正常运行中绝不发送 `ENTER_BOOTLOADER` / 固件命令。
- 每种数据包布局在用于写入前都先在 C80 的实时抓包中验证。

## 免责声明

非官方、社区制作的项目，与 CIDOO / Witmod 无关联，也未获其认可。协议信息来自对公开提供的网页
配置器的分析，以及对我们自有设备 HID 流量的观察，仅用于互操作性。不重新分发厂商代码。

## 许可证

MIT —— 见 [LICENSE](LICENSE)。
