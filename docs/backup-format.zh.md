# 备份格式（schema v1）

[English](backup-format.md) | [Русский](backup-format.ru.md) | [中文](backup-format.zh.md)

`opencidoo backup` 会写出一个 UTF-8 JSON 文件（camelCase 属性，带缩进美化）。它是键盘配置的只读
快照；schema 版本为 `1`。

| 字段 | 内容 |
|---|---|
| `schemaVersion` | `1` |
| `capturedAt` | 带 UTC 偏移的本地时间（ISO 8601） |
| `toolVersion` | 生成该文件的 `OpenCidoo.Core` 版本 |
| `identity` | `vendorId`、`productId`、`hidProductName`、`productInfoRaw`、`productInfoFields[]`、`product`、`firmware`、`buildTimestamp`、`serialNumber`、`mode`、`batteryStatus`、`batteryPercent`、`triMode`、`supportDataHex`、`capabilities[]` |
| `lighting.main`, `lighting.side` | `modesReceived`、`modes[]`、`maxSpeed`、`maxBrightness`、`rawModesPacketHex`、`configReceived`、`config { mode, brightness, speed, foreground {r,g,b}, background {r,g,b}, direction, fullColor, power, timer }`、`rawConfigPacketHex` |
| `lighting.customLight` | `currentLayer`、`rawNumberPacketHex`、`layers[]`：L0 和 L1 的 `{ layer, pageCount, complete, colors[{index,r,g,b}], rawPagesHex[] }` |
| `keymap.default`, `keymap.fn` | `layer`、`pageCount`、`complete`、`keys[{index,code1,hidCode,code3,code4}]`、`rawPagesHex[]` |
| `keymap.fnEditable` | `received`、`keys[]`（可在 Fn 层编辑的按键索引）、`rawPacketHex` |
| `macros[]` | 10 个槽位：`slot`、`isAssigned`、`isCopy`、`index`、`type`、`stepLength`、`count`、`pageCount`、`steps[{keyCode,type,state,delay}]`、`rawDataHex`（256 字节槽位）、`rawPagesHex[]` |
| `advancedKeys` | `pageCount`、`entries[{index,typeCode}]`、`rawPagesHex[]` |
| `socd` | `received`、`configs[{index,state,model,keyCode1,keyCode2}]`、`power {power,keyCode1,keyCode2}`、`dataPageCount`、`rawDataPagesHex[]`、`rawPowerPacketHex` |
| `axis` | `received`、`pageCount`、`entries[{index,switch}]`、`rawPagesHex[]` |
| `deadBand` | `received`、`pageCount`、`entries[{index,top,bottom}]`、`rawPagesHex[]` |
| `triggers` | `config {triggerUnitRaw,maxTriggerTravelRaw,minTriggerTravelRaw,triggerUnit,minTravel,maxTravel}`、`rawConfigPacketHex`、`keyCount`、`failedCount`、`abortedEarly`、`keys[{index,row,col,mode,travel,interval1,interval2}]` |
| `settings` | `pollRate`、`pollRateHz`、`rawPollRatePacketHex`、`sleepTimer {sleepSeconds,standbySeconds}`（USB 连接时省略）、`rawSleepTimerPacketHex`、`locks {lockWin,lockShiftTab,lockAltF4,lockAltTab,superPerformanceMode,supportsSuperPerformance,is6KeyMode}`、`gamePadMode`（由产品 ID 推导：`0xC366` → 1，`0xC367` → 2，其他为 0；在设备上只写不可读） |
| `transactions[]` | 按顺序记录每个数据包：`{ "direction": "TX" \| "RX", "hex": "01 00 ..." }`；使用 `--no-trace` 时省略 |

## 约定

- 所有 `*PacketHex` / `rawPagesHex` 值都是精确的 63 字节负载（十六进制，以空格分隔，已去掉
  报告 ID `0x01`），与设备返回的内容完全一致。它们是未来恢复操作的事实依据：写请求会复用相同的
  负载布局，只是改用写入子命令字节。
- 宏槽位中的 `rawDataHex` 是扁平的 256 字节槽位缓冲区（各分页负载位于 58 字节偏移处）。
- 键位映射条目全为零表示“固件默认 / 无覆盖”；出厂状态下 C80 返回全零。未使用的宏槽位
  全为 `0xFF`（`isAssigned: false`）。
- USB 连接时省略 `sleepTimer`，因为设备对 `0x14 [1]=0x02` 返回的是空数据包；
  原始响应仍保留在 `rawSleepTimerPacketHex` 中。
- `--no-triggers` 会跳过 132 次逐键触发读取（`keys` 为空，`keyCount` 为 0，
  但触发配置仍会被读取）。`--no-trace` 会从文件中去掉 `transactions`。
- `OpenCidoo.Core.Backup` 中的 `BackupJson.Deserialize` 可按相同的 schema 将文件读回 `DeviceBackup`
  （已有单元测试覆盖）。

## 从备份恢复

`opencidoo restore --in file.json`（以及桌面应用 Device 页上的 **Restore from backup…** 按钮）
会用 `BackupJson.Deserialize` 解析文件，并交给 `ConfigRestorer`。
以下部分会被写入：

| 部分 | 写入内容 | 校验方式 |
|---|---|---|
| `lighting` | 主灯和侧灯配置（`0x07`/`0x08`）、L0 和 L1 层的逐键颜色（`0x09`） | 回读配置和颜色分页 |
| `keymap` | 默认层和 Fn 层（`0x18`），各 10 页 | 回读各层 |
| `macros` | 全部 10 个槽位（`0x19`） | 回读各槽位 |
| `socd` | SOCD 配置和电源设置（`0x24`） | 回读 |
| `axis` | 轴体类型（`0x25`） | 回读（固件可能会规范化某个代码，例如 `0x14` → `0x07`） |
| `deadband` | 死区（`0x26`） | 回读 |
| `triggers` | 全部 132 个触发行程槽位（`0x21` [4]=`0x18`） | 逐个按键回读 |
| `settings` | 锁定标志（`0x14`）、回报率（`0x21` 子命令 `0x09`）、手柄模式（`0x14` [1]=`0x03` [4]=`0x01`） | 标志通过握手校验，回报率通过回读校验；手柄模式不可读（按已发送值报告） |

- 可以跳过某些部分：CLI 中使用 `--no-lighting`、`--no-keymap`、`--no-macros`、
  `--no-triggers`；API 中的 `RestoreOptions` 还提供 `RestoreSocd`、`RestoreAxis`、
  `RestoreDeadBand` 和 `RestoreSettings`。
- 写入通过常规服务（`LightingService`、`KeymapService` 等）进行，因此每个部分都会收到 ACK，
  并在适用时等待 flash 操作完成。
- 恢复操作永远不会触碰 bootloader / 固件（`0x0B`）。
- `gamePadMode` 是固件在读取时不报告的唯一设置字段；它通过写入来恢复，
  无法通过回读来校验。
