# CIDOO C80 HID 协议

[English](protocol.md) | [Русский](protocol.ru.md) | [中文](protocol.zh.md)

根据厂商在线配置工具（`cidoo.illumipc.com`、`app.js`）逆向还原，并在 CIDOO C80
（USB，固件 `V3.22.00`，产品字符串 `QK75EHEARGB`）上通过实机通信验证。

本文所有内容均为**描述性**的：设备使用纯二进制 HID 报告通信。没有任何命令经过
加密、签名或认证。

图例：**[live]** = 在本项目的 C80 上实测观察到；**[js]** = 取自厂商应用的
封包解析/构建代码，尚未在硬件上验证。

---

## 1. 传输

| | |
|---|---|
| 接口 | usage page 为 `0xFF1B`、usage 为 `0x91` 的 HID 集合 |
| USB ID | VID `0x2E3C`，PID `0xC368`（Windows 下为 `MI_02` 接口） |
| 产品字符串 | `CIDOO C80` |
| 报告大小 | InputReportByteLength = 64，OutputReportByteLength = 64，Feature = 0 **[live]** |
| 报告 ID | 两个方向均为 `0x01` |
| 载荷 | 每个报告 63 字节（`0x3F`） |
| 编码 | 原始字节，多字节字段为小端序 |

### 1.1 主机 → 键盘 **[live]**

WebHID：`device.sendReport(0x01, payload63)`。

Win32：用 `WriteFile` 写入 64 字节缓冲区，其中

```
buf[0]    = 0x01   report ID
buf[1]    = command
buf[2..63] = parameters (zero-padded)
```

厂商应用构建一个 63 字节的 `Uint8Array`（`new Uint8Array(0x3f)`），命令位于索引 0；
报告 ID 由 WebHID 单独提供。在 Windows 上，报告 ID 是传给 `WriteFile` 的缓冲区的第一个字节。

### 1.2 键盘 → 主机 **[live]**

Win32：`ReadFile` 返回 64 字节，其中 `buf[0]` 是报告 ID（`0x01`），`buf[1..63]` 是同样的
63 字节数据包。WebHID 会给出 `reportId = 0x01` 以及**不含**报告 ID 的 `data`。

> **差一陷阱：** 下文所有布局均使用**数据包索引**（`packet[0]` = 命令 = Windows 上的
> `buf[1]`）。握手标志 `sd[i]` 对应 `packet[5+i]` = `buf[6+i]`。

每个有效数据包都满足 `packet[0] == command` 且长度为 63；解析器要求至少 5 字节。

---

## 2. 命令集

### 2.1 厂商应用新协议层中的命令 ID **[js]**

| ID | 应用中的名称 | 用途 |
|---|---|---|
| `0x01` | `HANDSHAKE` | 设备状态 + 能力标志。也用作保活。**[live]** |
| `0x02` | `QUERY_SIDE_LIGHT_MODES` | 侧灯灯效列表 |
| `0x07` | `LIGHT_SET` | 读写灯光配置 |
| `0x08` | `SIDE_LIGHT_SET` | 读写侧灯配置 |
| `0x09` | `CUSTOM_STATIC_LIGHT` | 逐键 / 逐区域静态颜色 |
| `0x0A` | `QUERY_LIGHT_MODES` | 主灯灯效列表 |
| `0x0B` | `ENTER_BOOTLOADER` | 固件更新模式 — **请勿使用** |
| `0x0D` | `QUERY_PRODUCT_INFO` | 产品 CSV 字符串 **[live]** |
| `0x14` | （设置 / 睡眠定时器 / 重置） | 旧版命令组：由 `packet[1]` 选择子命令 **[js]** |
| `0x15` | （序列号） | 序列号字符串 **[live]** |
| `0x17` | `ENTER_SYNC_LIGHT` | 同步灯光 |
| `0x18` | （按键重映射） | 读写键位映射页，包括默认层和 Fn 层 **[js]** |
| `0x19` | `MACRO_DATA` | 宏槽位和步骤 **[js]** |
| `0x20` | （按键状态 / 应用功能触发） | 上报按键/功能事件 **[js]** |
| `0x21` | `MAGNETIC_SENSITIVITY` | 磁轴开关系列，`packet[5]` = 子命令 |
| `0x24` | `PRCS_DATA` | PRCS 数据（逐键 RGB 校准 / 配置文件数据） |
| `0x25` | `SWITCH_TYPE_SET` | 轴体类型设置 |
| `0x2A` | `DOT_MATRIX_SCREEN` | 点阵屏（其他型号） |

部分枚举项实际上是 `0x21` 的子命令（例如 `PRESET_QUERY 0x11`、`PRESET_SET 0x12`、
`ADVANCED_KEY_SET 0x22`、`LED_TEST 0x12`，以及 `MAGNETIC_SENSITIVITY` 的子命令 `0x01`、
`0x07/0x08/0x0F`、`0x11`、`0x12`）。各功能的确切映射将在实现时逐一确定。

### 2.2 仅出现在旧版解析器中的命令 **[js]**

| ID | 解析的响应 |
|---|---|
| `0x0E` | Fn 键可编辑性位掩码 |
| `0x14` | 睡眠定时器、设备 ACK、重置 ACK |
| `0x18` | 按键重映射页 |
| `0x19` | 宏数据 |
| `0x20` | 应用功能触发 |
| `0x21` | 子命令响应（行程、进度、预设索引、预设设置结果） |

---

## 3. 数据包布局

### 3.1 设备状态 / 握手 — `0x01` **[live]**

请求：`packet[0] = 0x01`，其余全为 `0x00`。

C80 的实时响应（数据包字节，已去掉报告 ID）：

```
01 00 00 00 11 00 00 00 00 00 00 00 00 00 00 01
00 00 7F 1C 01 01 00 00 00 ...
```

| 字段 | 偏移 | C80 值 |
|---|---|---|
| command | `packet[0]` | `0x01` |
| 模式（`isModeChange`） | `packet[1]` | `0x00` = USB（按应用枚举，`0x01` 为 BT，`0x02` 为 2.4 GHz） |
| 电池状态 | `packet[8]` | `0x00`（USB 供电） |
| 电池百分比 | `packet[9]` | `0x00`（USB 供电） |
| 三模 | `packet[10]` | `0x00` |
| 支持数据 | `packet[5..22]`（18 字节，`sd[0..17]`） | 见下文 |
| 未知 | `packet[4]` | `0x11` |

`SupportData`（`sd[i] = packet[5+i]`），C80 原始字节：
`00 00 00 00 00 00 00 00 00 01 00 00 7F 1C 01 01 00 00`

| 标志 | 条件 | C80 |
|---|---|---|
| `lockKeyEnable` | `sd[0] == 1` | 否 |
| `isSocd`（旧名 `isPrcs`） | `sd[9] == 1` | **是** |
| `isSupportSuperPerformance` | `sd[0xA] == 1` | 否 |
| `isSuperPerformanceMode` | `sd[0xB] == 1` | 否 |
| `isAnyKeyCalibration` | `sd[0xC] & 0x01` | **是** |
| `isCustomLight` | `sd[0xC] & 0x02` | **是** |
| `isMoreSwitch` | `sd[0xC] & 0x04` | **是** |
| `isPollRate` | `sd[0xC] & 0x08` | **是** |
| `isDeadBand` | `sd[0xC] & 0x10` | **是** |
| `isMusicRhythm` | `sd[0xC] & 0x20` | **是** |
| `isReportKeySettings` | `sd[0xC] & 0x40` | **是** |
| `isAllAnd6KeySwitch` | `sd[0xC] & 0x80` | 否 |
| `isHighPrecision` | `sd[0xD] & 0x01` | 否 |
| `isLightPositionSwitch` | `sd[0xD] & 0x02` | 否 |
| `isGamePad` | `sd[0xD] & 0x04` | **是** |
| `isRS` | `sd[0xD] & 0x08` | **是** |
| `isRKRT` | `sd[0xD] & 0x10` | **是** |
| `isDKSMouse` | `sd[0xD] & 0x20` | 否 |
| `isMDS` | `sd[0xD] & 0x40` | 否 |
| `isTravelPrecision` | `sd[0xD] & 0x80` | 否 |
| `isCalibrated` | `sd[0xE] == 1` | **是** |
| lock flags / performance value | `sd[0xF]`（bit 0 lockWin，bit 1 lockShiftTab，bit 2 lockAltF4，bit 3 lockAltTab） | `0x01`（lockWin） |
| `isMusicRhythmOn` | `sd[0x10] == 1` | 否 |
| `is6KeyMode` | `sd[0x11] & 0x01` | 否 |
| `isStoringData` | `sd[0x11] & 0x02` | 否 |

（旧版应用代码把 `sd[9]` 命名为 `isPrcs`；较新的协议层把同一位称为 `isSocd`。）

### 3.2 产品信息 — `0x0D`（`QueryProductInfo`，分页） **[live]**

请求：`packet[0] = 0x0D`。
响应：`packet[0] = 0x0D`，`page = packet[2] << 8 | packet[3]`，`packet[4] = length`，
`packet[5..5+len)` = UTF-8 字符串（以 NUL/空格填充）。

| 页 | 内容 | C80 值 |
|---|---|---|
| 0 | 产品 CSV | `W669,34,KB,ML,QK75EHEARGB,V3.22.00` |
| 1 | 构建时间戳 | `Aug 20 2026,14:41:39` |

```
infos[0] = W669
infos[1] = 34
infos[2] = KB
infos[3] = ML
infos[4] = QK75EHEARGB   <- product identifier
infos[5] = V3.22.00      <- firmware
```

两页分别以独立数据包到达：先是含上述数据的第 0 页，紧接着是第 1 页
（若主机未立即读取，观察到它会随下一次交换到达）。厂商应用发送 `0x0D` 时带有
`collectPages: true`，等待第 1 页数据包（`matcher: page == 1`，空闲超时 300 ms），
然后使用收集到的第一页作为产品 CSV。我们的会话显式匹配第 0 页并忽略第 1 页数据包；
`ProductInfo.TryParse` 会拒绝除 0 以外的任何页。

### 3.3 序列号 — `0x15` **[live]**

请求：`packet[0] = 0x15`。
响应：`packet[0] = 0x15`，`packet[4] = length`（`0x20`），`packet[5..5+len)` = 文本。
受测的 C80 通过 USB 返回全零（空）序列号。

### 3.4 灯光配置 — `0x07`（主灯）、`0x08`（侧灯） **[js]**

响应：`len = packet[4]`，载荷 = `packet[5..5+len)`（需要 ≥ 12 字节）：

| 载荷索引 | 字段 |
|---|---|
| 0 | 模式（灯效 ID） |
| 1 | 亮度 |
| 2 | 速度 |
| 3..5 | 前景色 RGB |
| 6..8 | 背景色 RGB |
| 9 | 方向（`>= 6` 会被归一化为 `0`） |
| 0xA | fullColor |
| 0xB | power |
| 0xC | timer |

写入数据包使用相同的载荷结构，从 `packet[5]` 开始（启用写入前需通过抓包确认）。

### 3.5 灯效列表 — `0x02`（侧灯）、`0x0A`（主灯） **[js]**

响应：`len = packet[4]`，载荷 = `packet[5..5+len)`。
`payload[0..len-4)` = 灯效 ID 列表；`payload[len-2]` = maxSpeed；
`payload[len-1]` = maxBrightness。

### 3.6 逐键颜色 — `0x09` **[js]**

当 `packet[1]` 为 `0x80`（默认层）或 `0x81`（Fn 层）时为响应：

- `page = packet[2] << 8 | packet[3]`
- `count = packet[4]`，颜色 = `packet[5..5+count)`，每键 3 字节（R、G、B）
- `index = page * 0x12 + i`（0x12 = 每页 18 个按键）
- `layer = packet[1] == 0x80 ? 0 : 1`

否则 `packet[1]` 是确认应答的层号。

### 3.7 Fn 键可编辑性 — `0x0E` **[js]**

响应：`len = packet[4]`；对 `i` 取 `0..len-1`，字节 `b = packet[5+i]`；位 `k`（`0..5`）置位 ⇒
键索引 `k * 0x16 + i` 可由 Fn 编辑（每行 22 个按键）。

### 3.8 睡眠定时器、设置、重置 — `0x14` **[js]**

- `packet[1] == 0x02` → 睡眠定时器：`sleepSeconds = packet[8] << 8 | packet[9]`，
  `standbySeconds = packet[0xA] << 8 | packet[0xB]`。
- `packet[1] == 0x01, packet[5] == 0x01` → 重置确认。
- 否则 → 通用 `deviceAck`：`subCommand = packet[1]`，`resultCode = packet[5]`，
  `lightPosition = packet[6]`。

应用中见到的写入数据包（63 字节）：

| 用途 | 字节 |
|---|---|
| 写入标志 | `[0]=0x14, [4]=0x01, [0xC]=lockWin, [0xD]=lockShiftTab, [0xE]=lockAltF4, [0xF]=lockAltTab, [0x11]=superPerformance, [0x12]=is6Key` |
| 重置键盘 | `[0]=0x14, [4]=0x01, [5]=0x01` |
| 恢复出厂设置 | `[0]=0x14, [1]=0x02` |
| 手柄模式 | `[0]=0x14, [1]=0x03, [4]=0x01, [5]=mode`（0 为键盘，1/2 为手柄固件；只写，当前模式由手柄 PID `0xC366`/`0xC367` 推导） |

### 3.9 按键重映射 — `0x18` **[js]**

当 `packet[1]` 为 `0x80`（默认层）或 `0x82`（Fn 层）时为响应：

- `page = packet[2] << 8 | packet[3]`
- `count = packet[4]`，按键数量 `n = count / 4`
- 按键 `i`：`keyIndex = page * 0x0E + i`（每页 14 个按键），四个字节
  `code1 = packet[5+4i]`、`hidCode = packet[6+4i]`、`code3 = packet[7+4i]`、`code4 = packet[8+4i]`

应用旧协议层中的请求结构：
`[0x18] [layer: 0x80 default | 0x82 Fn] [pageHi] [pageLo] [count] [code1 hidCode code3 code4]...`

### 3.10 宏 — `0x19` **[js]**

当 `packet[1] >= 0x80` 时为响应：

- `page = packet[2] << 8 | packet[3]`，`slot = packet[1] - 0x80`
- `stepBytes = packet[8]`（1..0x3A），每个步骤 4 字节，从 `packet[0xD]` 开始：
  `keyCode`、`flags`（`type = flags & 0x0F`，`state = flags >> 4 & 0x0F`）、
  `delay = 接下来两字节的大端序`
- `isCopy = packet[5] & 0x80`，`index = packet[5] & 0x7F`，`type = packet[6]`，
  `mcCount = packet[9] << 8 | packet[0xA]`

否则 `packet[1]` 是槽位 ID，该数据包表示 `macroWriteFinish`。

### 3.11 按键 / 功能事件 — `0x20` **[js]**

`param1 = packet[5]`，`param2 = packet[6]`，`param3 = packet[7]`，`param4 = packet[8]`，
`keyState = packet[9]`（`1` = 按下）；`functionType = param1 << 8 | param2`。

### 3.12 磁轴子命令 — `0x21` **[js]**

`sub = packet[5]`：

| 子命令 | 含义 | 布局 |
|---|---|---|
| `0x01` | 触发 / 行程数据 | `row = packet[6]`，`col = packet[7]`，`travel = packet[9] << 8 \| packet[8]` |
| `0x07`, `0x08`, `0x0F` | 进度报告（需要 ≥ 0x1D 字节） | `packet[6]` = 状态；`1` = 进度，数值位于 `packet[7..0x1D)` |
| `0x11` | 预设索引 | `index = packet[6]`，`reportKind = packet[7] == 1` |
| `0x12` | 预设设置结果 | `success = packet[6] == 1` |

---

### 3.13 在 C80 上验证过的读取请求（完整配置备份）

以下每次读取都通过我们的 Win32 传输层发送，并在实机 C80 上解码
（USB，固件 `V3.22.00`）。`payload` 始终指 `packet[5..5+packet[4])`。

| 功能 | 请求 | 响应 / 解码 | C80 值 |
|---|---|---|---|
| 主灯灯效列表 | `0x0A`, `[1]=0x00` | 单个数据包；列表 = `payload[0..len-4)`，`maxSpeed = payload[len-2]`，`maxBrightness = payload[len-1]` | 14 种模式 `[2,1,3,9,4,0,14,15,6,7,11,12,16,8]`，速度 4，亮度 4 |
| 侧灯灯效列表 | `0x02`, `[1]=0x00` | 相同布局 | 0 种模式，速度 4，亮度 4 |
| 主灯配置 | `0x07`, `[1]=0x01` | 单个数据包，`len=12`，载荷字段同 3.4 | 模式 2，亮度 1，速度 0，前景 `FF00FF`，背景 `000000`，方向 4，fullColor 0，power 0，timer 0 |
| 侧灯配置 | `0x08`, `[1]=0x01` | 相同布局 | 模式 2，亮度 4，速度 3，前景 `FF0000`，背景 `000000`，方向 0，fullColor 1，power 0，timer 0 |
| 自定义灯光当前层 | `0x09`, `[1]=0x20` | `packet[1]` = 层；空载荷 | 层 0 |
| 自定义灯光逐键颜色 | `0x09`, `[1]=0x80`（L0）或 `0x81`（L1） | 8 页（`page = packet[2..3]`）：第 0..6 页携带 54 字节（18 键），第 7 页携带 18 字节（6 键）；RGB 三元组位于 `packet[5..]`；`index = page*18 + i` | 每层 132 键（L0：8 个非零，L1：34 个非零） |
| 键位映射层 | `0x18`, `[1]=0x80`（默认）或 `0x82`（Fn） | 10 页（`page = packet[2..3]`）：第 0..8 页携带 56 字节（14 键），第 9 页携带 24 字节（6 键）；每键 4 字节位于 `packet[5+4i]`；`index = page*14 + i` | 每层 132 个槽位，**全为零** — 见下文注释 |
| Fn 键可编辑性 | `0x0E` | `len = packet[4] = 22` 列；字节 `packet[5+col]`，位 0..5 = 行；`index = row*22 + col` | `[121]` |
| 睡眠定时器 | `0x14`, `[1]=0x02` | 当 `packet[1] == 0x02` 时有效：`sleep = packet[8..9]` 大端，`standby = packet[10..11]` 大端 | USB 返回空数据包（`packet[1]=0`）：不适用 |
| 回报率 | `0x21`, `[4]=0x01`, `[5]=0x09` | `packet[6]` = 速率代码 | `8` → 8000 Hz（映射 1/2/4/8 → 1000/2000/4000/8000 Hz） |
| 宏槽位 | `0x19`, `[1]=0x80+slot`（0..9） | 5 页（0..4），每页 58 字节，最后一页 24 字节；在第 4 页或 `count == 0` 时停止；256 字节槽位模型，见注释 | 10 个槽位，全为 `0xFF` = 未使用 |
| 高级按键 | `0x22`, `[1]=0x80` | 40 页（0..39），`count = 40`；`packet[5]` = 类型（0 = 空，1..6 = 已使用） | 40 页，无条目 |
| SOCD 数据 | `0x24`, `[1]=0x01` | 2 页（0..1），40 字节 = 10 个条目 × 4（state、model、key1、key2）；`index = page*10 + i`；跳过 state 0 和 `07 FF FF FF` | 0 个配置 |
| SOCD 开关 | `0x24`, `[1]=0x02` | `len=6`；`payload[0]` = 开关，`payload[4..5]` = 键码 | 关闭，键码 `FA E5` |
| 轴体类型（轴） | `0x25`, `[1]=0x02` | 3 页（0..2）；`count = packet[4]`，数值位于 `packet[5..]`；`index = page*58 + i` | 132 键，全为 `0x13` |
| 死区 | `0x26`, `[1]=0x00` | 5 页（0..4）；每页 29 个条目 × 2 字节（top、bottom）；`index = page*29 + i`（< 132） | 132 键，全为零 |
| 触发配置 | `0x21`, `[4]=0x18`, `[5]=0x04` | `unitRaw = packet[7]`（0 → 10）；`maxRaw = packet[9]<<8 \| packet[6]`；`minRaw = packet[10]`；unit = `unitRaw / 100`（当 `isHighPrecision` 时为 `/1000`） | 单位 0.01 mm，最小 0.10 mm，最大 3.40 mm（unitRaw 1，maxRaw 340，minRaw 10） |
| 逐键触发 | `0x21`, `[4]=0x18`, `[5]=0x05`, `[6]=row`, `[7]=col` | `mode = packet[6]`，`travel = packet[11]<<8 \| packet[7]`，`interval1 = packet[13]<<8 \| packet[9]`，`interval2 = packet[14]<<8 \| packet[10]`；row/col 回显于 `packet[15..16]` | 6 × 22 = 132 个槽位，每个槽位均为 `mode 0 / travel 170 / intervals 1,1` |
| 预设索引查询 | `0x21`, `[5]=0x11`，不期望响应 | 主动上报的 `presetIndex` 事件：`packet[6]` = 索引，`packet[7]==1` = 报告类型 | USB 下 500 ms 内未收到数据包；不用于备份 |

**键位映射全零。** C80 在出厂状态下对两个键位映射层都返回全零。厂商应用将这些响应与
按产品区分的布局文件（`config/keys/<product>.json`）合并：设备条目与固件默认值不同的按键
为覆盖项，其余均为默认值。因此零表示“固件默认 / 无覆盖”。我们的备份按原样保存原始页字节
和解析出的槽位；未来的恢复功能会原封不动地写回这些字节。

**宏槽位模型（较新的应用层，256 字节）。** 各页以 58 字节的页偏移拼装进一个 256 字节的
缓冲区。头部：`[0] = index | (isCopy ? 0x80 : 0)`，`[1] = type`，`[3] = stepLen`，
`[4..5] = count`（大端）。`stepLen` 在 4..248 之外表示该槽位未使用（空的 C80 上全为
`0xFF`）。每个步骤 4 字节，从缓冲区偏移 8 开始：`keyCode`、`flags`
（`type = flags & 0x0F`，`state = flags >> 4`）、`delay`（大端）。存在两种页布局，由第 1 页
自动检测：*flat*（载荷直接按 `page*58 - 8` 在步骤空间内拼接）和 *page*（每页重复 8 字节
头部；从索引 8 起的载荷字节写入 `page*50`）。

**耗时。** 在 C80 上通过 USB 完整读取上述所有功能（包括全部 132 个触发槽位）约需
1.9 秒，产生约 450 个原始数据包。

### 3.14 在 C80 上验证过的灯光写入

**灯效配置 — `0x07`（主灯）/ `0x08`（侧灯），发后即忘。**

```
[0]    = 0x07 main | 0x08 side
[1]    = 0x00
[2..3] = 0x00
[4]    = 0x0E (14 payload bytes)
[5]    = mode
[6]    = brightness
[7]    = speed
[8..10]  = foreground RGB
[11..13] = background RGB
[14]   = direction
[15]   = fullColor
[16]   = power
[17]   = timer
```

厂商应用读取当前配置，合并更改，写入整个数据包，并且不等待响应。实测：通过
`opencidoo light set main` 修改 `brightness`/`speed` 后，仅 80 ms 后立即读回即完全一致；
恢复原始配置的行为相同。

**自定义逐键颜色 — `0x09`，8 页带 ACK。**

```
[0]    = 0x09
[1]    = layer index: 0 for L0, 1 for L1   (write uses 0/1; read uses 0x80/0x81)
[2..3] = page (big-endian, 0..7)
[4]    = byte count: 54 for pages 0..6, 18 for page 7
[5..]  = RGB triples (132 keys = 396 bytes total)
```

- ACK：设备对每一页都以一个 `0x09`、`packet[1] = 层索引`、空载荷的数据包应答。厂商的
  `writePacketWithAck` 对每页最多等待 100 ms 的 ACK；如果首个 ACK 超时，则其余页以
  发后即忘方式发送（并停止等待该命令族）。
- 实测：C80 对每一页都进行了确认，全部 8 页被接受，且读回的颜色与写入一致。

**模式切换副作用（实测观察到）。** 写入自定义逐键颜色会自动将主灯切换到模式 `10` ——
即厂商应用因 `isCustomLight` 置位而追加到主灯列表中的自定义逐键模式。在受测设备上，
处于模式 10 时主灯配置读回为 `brightness=4, speed=3, fg=FF0000, bg=000000, direction=0, fullColor=1, power=0, timer=0`；
侧灯配置不变。将主灯配置写回之前的模式（`2`，亮度 1，速度 0，前景 `FF00FF`，方向 4，
fullColor 0）可恢复原始状态；L0 和 L1 的颜色独立于当前模式存储。

**持久化。** 灯光写入与厂商应用发送的数据包相同（应用在写入后不轮询 `isStoringData`
标志）。每次写入后的读回均已验证；物理重新插拔后的持久性尚未经过机器验证。

### 3.15 在 C80 上验证过的键位映射和设置写入

**键位映射层写入 — `0x18`，10 页带 ACK + 等待存储。**

```
[0]    = 0x18
[1]    = write layer: 0x00 default, 0x02 Fn   (read uses 0x80/0x82 instead!)
[2..3] = page (big-endian, 0..9)
[4]    = byte count: 56 for pages 0..8, 24 for page 9
[5..]  = 14 keys x 4 bytes (code1, hidCode, code3, code4) for this page
```

- 完整一层为 528 字节（132 个槽位 × 4）。全零槽位表示“固件默认”；非零槽位为覆盖项。
  厂商应用根据其布局默认值 + 用户更改重建整层并发送全部 10 页；而我们的 CLI 直接在
  原始 528 字节镜像上做读-改-写。
- ACK：设备对每页以 `0x18 [1]=0x00`（空载荷）应答。厂商匹配器接受
  `packet[1] == 0x00 || packet[1] == written layer`；首页 ACK 等待时间为 100 ms，若
  超时则其余页以发后即忘方式发送（`forceStrict` + 按层缓存的键）。
- 等待存储（厂商 `_waitStoringDone`）：发送完各页后，发送握手 `0x01`（超时 300 ms，
  0 次重试）并读取 `isStoringData` = `packet[0x16] & 0x02`，每 60 ms 轮询一次。若该标志
  置位，则等待其清零或 2000 ms 过去。若在之前的等待中从未见过该标志置位，则等待
  250 ms 的稳定窗口（干净轮询）；经过一次干净等待后，稳定窗口降为 0 ms。
- 实测：默认层和 Fn 层均写入成功，C80 确认了每一页，存储标志从未置位（首次轮询即干净，
  约 250–280 ms 稳定，5 次探测），读回与整个 528 字节层一致。设置单个槽位
  （`slot 68 = HID 0x05`）再清零回零，两者均验证通过。

**键码。** 标准 HID 键盘按键为 `code1 = 0x00`，`hidCode` = USB HID usage
（0x04..0xE7；例如 A = 0x04，B = 0x05，Esc = 0x29），`code3 = code4 = 0x00`。应用中见到的
厂商专用 `code1` 值：`0x01` Fn，`0x10` 宏（`code3` = 宏索引），`0x12` 特殊键
（线上 `hidCode`/`code3` 互换），`0x13` 最多 3 键组合，`0x17` 高级按键，`0x18`/`0x19`
手柄按键。

**按键布局（用于 UI 名称/位置）。** 设备只返回槽位数据；厂商应用会将其与按产品的布局
JSON 合并（`config/keys/<product>.json`，例如站点提供的 `QK75EHEARGB.json`）。该文件描述
了 6 x 22 矩阵上的 82 个物理按键：例如 Esc = 0，F1 = 2，Del = 14，旋钮 = 15，
`` `~ `` = 22，Back = 36，Tab = 44，A = 68，Enter = 80，L-Shift = 88，Z = 90，Space = 116，L-Win =
111，Fn = 121（按 `0x0E`，它是唯一可由 Fn 编辑的按键），方向键 = 123–125。`OpenCidoo.Core.Model.C80KeyLayout`
内嵌了会发出标准 HID usage 的 80 个按键。

**锁定标志 — `0x14` 子命令 `0x01`，发后即忘。**

```
[0] = 0x14, [4] = 0x01
[0x0C] = lockWin        [0x0D] = lockShiftTab
[0x0E] = lockAltF4      [0x0F] = lockAltTab
[0x11] = superPerformance   [0x12] = is6Key
```

- 实测：通过 `opencidoo settings set --lock-win` 将 `lockWin` 切换 1 → 0 → 1 并重新读取
  握手，立即显示新值（并能切回）。C80 不支持 `superPerformance`
  （`isSupportSuperPerformance = false`）；`is6Key` 的启用条件是 `isAllAnd6KeySwitch`。

**睡眠定时器 — `0x14` 子命令 `0x01` 写 / `0x02` 读，发后即忘。**

```
write: [0] = 0x14, [1] = 0x01, [8..9] = sleep seconds BE, [10..11] = standby seconds BE
read : [0] = 0x14, [1] = 0x02  -> valid only if response [1] == 0x02
```

通过 USB，C80 以空数据包（`packet[1] = 0`）应答读取，因此写入无法实机验证（厂商应用
仅在 `triMode` 为 1 或 2 时读取睡眠定时器）。数据包布局取自厂商应用；在有线 USB 下请将
该写入视为未验证。

**回报率 — `0x21` 子命令 `0x09` 写，发后即忘。**

```
write: [0] = 0x21, [5] = 0x09, [6] = 0x01, [7] = rate code (1/2/4/8)
read : [0] = 0x21, [4] = 0x01, [5] = 0x09  -> rate code at packet[6]
```

- 实测：8 (8000 Hz) → 4 (4000 Hz) → 读回 4000 Hz → 8 → 读回 8000 Hz。
- 更改回报率后，键盘会短暂从 USB 枚举中消失（重新枚举）；已打开的设备句柄仍能读出新的
  值，但写入后立即启动的新进程可能暂时找不到设备。

### 3.16 在 C80 上验证过的宏写入

**槽位写入 — `0x19`，5 页，发后即忘，可选 `macroWriteFinish` ACK。**

```
[0]    = 0x19
[1]    = slot (0..9)              (read uses 0x80 + slot)
[2..3] = page (big-endian, 0..4)
[4]    = byte count: 58 for pages 0..3, 24 for page 4
[5..]  = slot bytes of that page  (256 bytes total)
```

槽位镜像（256 字节，见 3.13）：`[0] = index | (isCopy ? 0x80 : 0)`，`[1] = type`，
`[3] = steps * 4`（最大 248 -> 62 步），`[4..5] = count`（大端；厂商使用 `count || 1`），
步骤从偏移 8 开始，每步 4 字节：`keyCode`（该步按键的 HID usage）、`flags`
（`state << 4 | type`；state 1 = 按下，0 = 抬起；type 0 = 键盘按键）、`delay`（大端 16 位）。

- ACK：设备对一页以 `0x19` 应答，其第二个字节为槽位号（厂商的 `macroWriteFinish` 事件，
  `packet[1] < 0x80`）。厂商应用对每页最多等待 100 ms；首次超时后不再等待其余页。
- 清除：厂商的 `delMacroValue` = `0x19 [1]=0x03 [4]=macro index`，随后用全零的 256 字节
  镜像重写该槽位。头部为零（步长为 0）被视为未使用的槽位；出厂为空的槽位读回全为 `0xFF`。
- 延迟说明：写入时，厂商应用将步骤 `i` 的延迟字段填为步骤 `i + 1` 的延迟
  （`steps[i+1].delay`），因此其编辑器在一次写入/读取往返中会将延迟错移一步。我们的实现
  按给定值保存每一步的延迟（往返一致）；固件中延迟字段的确切含义（步骤之后还是之前的
  延迟）未经过机器验证。
- 实测：C80 确认了槽位 0 的每一页（`device ack: yes`），步骤
  `B down delay 30, B up delay 10` 读回完全一致（`index=0 type=0 steps=2 count=1 stepLen=8 isCopy=false`）；
  `macros clear` 写入了 `delMacroValue` + 全零槽位，槽位读回为未使用。

**将宏绑定到按键。** 宏键绑定就是一个普通的键位映射槽位，`code1 = 0x10`，
`hidCode` = 被替换物理按键的 HID usage（例如 A = 0x04），`code3` = 宏索引（槽位号），
`code4 = 0x00`。它通过常规的 10 页 `0x18` 层写入（ACK + 等待存储）写入。实测：将槽位 0
绑定到键槽 68（A）写入了 `code1=0x10 hid=0x04 code3=0x00`，读回在两个层上都匹配；
`keys clear` 将槽位恢复为空。已绑定宏的物理执行（按下按键）留待手动验证。

### 3.17 在 C80 上验证过的磁轴设置写入

**逐键触发 — `0x21` [4]=`0x18`。**

```
read one key : [5]=0x05, [6]=row, [7]=col   (response: [6]=mode, [7]=travel lo, [9]=interval1 lo,
                [10]=interval2 lo, [11]=travel hi, [13]=interval1 hi, [14]=interval2 hi,
                [15..16]=row/col echo)
reset all    : [5]=0x06 (fire-and-forget)
write group  : [5..35] = 31-byte payload:
    [5]      = mode
    [6..27]  = 22 column bitmasks (bit 0..5 = row; key index = row*22 + col)
    [28..29] = travel lo (twice)      [32..33] = travel hi (twice)
    [30]     = interval1 lo           [34]     = interval1 hi
    [31]     = interval2 lo           [35]     = interval2 hi
```

每个共享相同 `(mode, travel, interval1, interval2)` 的按键组发送一个发后即忘的数据包。
数值是触发配置中的原始 16 位单位（C80 上为 `0.01 mm`：行程 170 = 1.70 mm）。实测：
按键 68（A）行程 170 → 200 写入并读回 200（摘要 `131 x 170`，`1 x 200`），再恢复为 170；
`reset` 将全部 132 键恢复为 `mode 0 / travel 170 / interval1 1 / interval2 1`。

**死区 — `0x26` [1]=`0x01`，5 页共 264 字节（132 键 × top、bottom）。**

- 页格式：`[0]=0x26, [1]=0x01, [2..3]=page, [4]=count (58, 58, 58, 58, 32), [5..]=data`；
  键 i 位于字节 `2i`（top）和 `2i+1`（bottom）。ACK：每页 `0x26 [1]=0x01`（厂商每页最多
  等待 ≤100 ms，之后发后即忘）；重置写入同样的全零镜像。
- 实测：键 68 `top=5 bottom=7` → 每页均被 ACK，读回与整个 264 字节镜像一致；
  全零镜像重置 → 读回全零。

**轴体类型（轴） — `0x25` [1]=`0x01`，3 页共 132 字节（每键一个轴体代码）。**

- 页格式：`[0]=0x25, [1]=0x01, [2..3]=page, [4]=count (58, 58, 16), [5..]=switch bytes`；
  ACK `0x25 [1]=0x01`。读请求为 `0x25 [1]=0x02`。
- 实测：写入键 68 = `0x14` 被接受（ACK 是），但读回为 `0x07` —— 固件会对轴体代码进行
  归一化/校验，因此读回镜像与写入不同。恢复 `0x13` 后读回 `0x13` 并匹配（本机出厂值：
  全部 132 键均为 `0x13`）。CLI 会报告任何此类不匹配。

**SOCD — `0x24`。**

```
data read  : [1]=0x01 -> 2 pages; entry i (page = index/10, slot = index%10) at [5+slot*4]:
             state, model, keyCode1, keyCode2
data write : [1]=0x00, [2..3]=page, [4]=0x28, 10 entries x 4 bytes; ACK 0x24 [1]=0x00
power read : [1]=0x02 -> payload[0] = power, payload[4..5] = key codes
power write: [1]=0x03, [4]=0x01, [5]=power (fire-and-forget)
```

- 实测：配置 #0 `state=1 model=0 key1=0x04 (A) key2=0x05 (B)` → 2 页均被 ACK，读回一致；
  `clear-configs`（全零页）→ 读回 0 个配置；开机 `on` → 读回开；关机 `off` → 读回关。
  最终设备状态与测试前备份一致。

**0.7.0 中已实现（触发测试模式、手柄模式）。** 触发测试开启数据包
`0x21 [4]=0x18 [5]=0x02` 在 `[6..27]` 携带 22 个列位掩码（位 = 行），用于选择要监视的
物理按键；退出测试为 `0x21 [4]=0x18 [5]=0x03`。测试激活期间，键盘会持续上报未经请求的
行程事件 `0x21`，`packet[5]=0x01`，行在 `[6]`，列在 `[7]`，行程为 `[8..9]` 小端
（`index = row * 22 + col`）。手柄模式写入 `0x14 [1]=0x03 [4]=0x01 [5]=mode` 也已暴露；
它在 C80 上是只写的（模式改为由 USB 产品 ID 推导）。`.NET`：`TriggerPackets.CreateTestOpenPacket/CreateTestClosePacket`，
`TriggerParser.TryParseTriggerEvent`，`SettingsPackets.CreateGamePadModeWritePacket`。

**未实现（仅记录）。** 校准 / ADC 子命令
（`0x21 [4]=0x18 [5]=0x07..0x10`）和高级按键写入（`0x22`）尚未暴露；校准
有硬件副作用，在需要之前刻意不实现。

### 3.18 在 C80 上验证过的触发测试事件、手柄模式和恢复（0.7.0）

- 触发测试（“按键测试” / “прозвонка” 页面）：`0x21 [4]=0x18 [5]=0x02` 带 22 个列位掩码
  （`[6..27]`，位 = 行）进入测试模式；随后键盘为按下的按键持续上报 `0x21 [5]=0x01` 行程事件
  （行 `[6]`，列 `[7]`，行程小端 `[8..9]`）。`0x21 [4]=0x18 [5]=0x03` 退出该模式
  并立即恢复正常打字。测试不会更改任何配置。
- 手柄模式：发送 `0x14 [1]=0x03 [4]=0x01 [5]=0` 并得到确认；C80 只报告模式 0
  （产品 `QK75EHEARGB`），非零模式在此硬件上未验证，对应
  手柄 PID `0xC366`/`0xC367`。该设置为只写（不可读回）。
- 恢复：`opencidoo restore --in backup.json` 写入了所有部分（主灯/侧灯 + 逐键
  L0/L1、键位映射默认/Fn、10 个宏、SOCD、轴体类型、死区、132 个触发、锁定标志、
  回报率、手柄模式），并通过读回逐项验证。基于 46 键心形图案备份的实机测试：每个部分均报告 `verified`，单键层读回 46 个按键。

---

## 4. 命令调度（厂商驱动的做法） **[js]**

应用将每次交换封装在单队列调度器中（`execute({ name, packets, matcher, expectResponse, timeout, retries, maxTimeoutRetries })`）：

- `matcher` 选择响应，默认按“与请求相同的第一字节（命令）”匹配。
- 默认 `staleWindow` = 600 ms，`writeDelay` = 5 ms，`retryBackoff` = 4。
- 超时时，相同数据包会被重新发送，最多 `maxTimeoutRetries` 次。
- `expectResponse: false` 的命令（例如许多写入）为发后即忘。
- 保活：每隔 `heartbeatMs`，应用发送一个 63 字节的数据包 `[0x01, 0, 0, ...]` 且不等待响应，
  并重新检查设备状态。
- 应用对某些操作使用 `writePacketWithAck` 校验，并在闪存写入后使用 `storingWait` /
  `isStoringData` 握手。

我们的实现复现了这种队列模型，并带有显式超时、取消和日志记录。

---

## 5. 待解决问题（在实现过程中确定）

- 高级按键写入（`0x22`）和校准 / ADC 子命令（`0x21 [4]=0x18 [5]=0x07..0x10`）：
  载荷已从厂商应用获知，但尚未在 CLI 中实现。
- 轴体类型代码表：C80 将写入的 `0x14` 归一化为 `0x07`；完整映射及每种轴体类型对触发的
  影响尚未记录（出厂值为 `0x13`）。
- 宏延迟字段的语义（步骤之前还是之后的延迟）以及已绑定宏的物理执行，仅通过读回验证，
  未通过自动化测试中按键验证。
- 高级按键 / 宏 / 特殊键绑定代码（`0x12`、`0x13`、`0x17`、`0x18`、`0x19`）仅根据应用
  记录；标准 HID 按键和宏绑定（`0x10`）已写入硬件。
- 灯光和键位映射写入在没有显式等待存储的情况下能否经受物理重新插拔
  （厂商应用仅在键位映射写入后轮询存储标志）。在受测 C80 上从未观察到存储标志置位。
- 通过 USB 的睡眠定时器写入未验证（C80 有线时不报告睡眠定时器）；
  需在蓝牙 / 2.4 GHz 模式下验证。
- 厂商专用键码（`0x01` Fn、`0x10` 宏、`0x12` 特殊、`0x13` 组合、`0x17` 高级、
  `0x18`/`0x19` 手柄）仅根据应用记录；目前只有标准 HID 按键（`code1 = 0x00`）
  写入过硬件。
- 命令在蓝牙 / 2.4 GHz 模式下是否不同（握手 `mode` 字节 `0x01` / `0x02`）；
  睡眠定时器和预设索引查询预计在该模式下可用（未测试——受测设备为有线 USB）。
- 握手响应中 `packet[4] = 0x11` 的含义。
- 校准和 ADC 的完整 `0x21` 子命令映射（`0x02`/`0x03` 触发测试开/关以及事件格式已明确，
  见 3.17）。
- 默认键位映射/布局元数据的来源（厂商布局 JSON 并不存储在设备上）——
  UI 按键名称/位置需要它。
- Bootloader / 固件更新流程（`0x0B`）——仅为完整性记录，未实现。

## 6. 验证日志

| 日期 | 固件 | 检查内容 |
|---|---|---|
| 2027-01-01 | `V3.22.00` | USB 枚举、握手 `0x01`、产品信息 `0x0D`（第 0 页和第 1 页）、序列号 `0x15` — 通过 `opencidoo info` / `opencidoo dump`（原生 Win32 HID，无第三方库） |
| 2027-01-01 | `V3.22.00` | 完整的只读配置备份（`opencidoo backup`，1.9 s，约 450 个数据包）：灯光列表和配置（主灯 + 侧灯）、自定义灯光 L0/L1（各 8 页）、键位映射默认/Fn（各 10 页）、Fn 可编辑性、10 个宏槽位、高级按键、SOCD 数据/开关、轴体类型、死区、触发配置、132 个逐键触发槽位、回报率 — 全部在 JSON 中完成解码与往返验证 |
| 2027-01-01 | `V3.22.00` | 灯光写入：主灯配置（`0x07`）通过 `opencidoo light set main`，逐键颜色（`0x09`，L0，8 页均 ACK）通过 `opencidoo light perkey set`；每次写入后读回一致；逐键写入自动将主灯切换到模式 10；原始状态（配置 + L0 颜色）已恢复并验证；侧灯配置未受影响 |
| 2027-01-01 | `V3.22.00` | 键位映射和设置写入：默认层槽位 68（A）→ B 和 Fn 层槽位 69（S）→ C，通过 `opencidoo keys set`（每层 10 页均 ACK，轮询存储标志，读回一致），两者均清回为空；lockWin 切换 1 → 0 → 1 并通过握手验证；回报率 8 → 4 → 8 并通过读回验证；原始状态已恢复 |
| 2027-01-01 | `V3.22.00` | 宏写入：槽位 0 含步骤 `B down delay 30, B up delay 10`，通过 `opencidoo macros set`（5 页均 ACK，读回一致），通过 `opencidoo macros bind` 绑定到默认键槽 68（A）（键位映射读回 `code1=0x10 hid=0x04 code3=0x00`），用 `opencidoo keys clear` 解除绑定，用 `opencidoo macros clear` 清除宏槽位（delMacroValue + 全零镜像，读回为未分配）；原始状态已恢复 |
| 2027-01-01 | `V3.22.00` | 磁轴设置：触发键 68 行程 170 → 200 → 170（每步读回验证）以及 `trigger reset`（全部 132 键恢复默认）；死区键 68 top=5 bottom=7 → 读回匹配 264 字节镜像 → 清零重置；轴设置键 68 0x14 被固件归一化为 0x07，恢复 0x13；SOCD 配置 #0 写入/读回、清除、开关开/关读回；最终状态与测试前备份一致 |
| 2027-01-01 | `V3.22.00` | 0.7.0：触发测试模式 `0x21 [4]=0x18 [5]=0x02/0x03` 开/关实测，解析主动上报的 `0x21 [5]=0x01` 行程事件；手柄模式 `0x14 [1]=0x03 [4]=0x01 [5]=0` 已确认（只写）；对 46 键心形备份执行 `opencidoo restore --in`，通过读回验证了每个部分（灯光、键位映射、宏、SOCD、轴、死区、132 个触发、设置） |
