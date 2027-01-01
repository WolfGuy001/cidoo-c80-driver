# 官方在线驱动的工作原理

[English](web-driver-research.md) | [Русский](web-driver-research.ru.md) | [中文](web-driver-research.zh.md)

对 `https://cidoo.illumipc.com/`（从 `cidootech.com/blogs/software/cidoo-c80-driver`
链接到的配置器）的分析笔记。

## 加载链路

1. 页面加载 `boot.js`。
2. `boot.js` 获取 `app.js`（约 3 MB），并检查魔术前缀 `57 4D 4A 31`（`WMJ1`）。
3. 文件其余部分与循环使用的 16 字节密钥 `witmod-app-0x5a` 做 XOR 运算。
4. 解密后的 bundle 通过 `eval(..., sourceURL = 'app.js')` 执行。

这种“加密”只是固定密钥的 XOR；没有密钥交换，没有签名校验，设备端也没有任何秘密。

## 混淆

XOR 解密之后，bundle 仍然经过压缩和混淆（obfuscator.io 风格）：

- 字符串字面量存放在一个轮转数组中，以 base64 编码，并经过
  `decodeURIComponent` 处理；解码器是一个小函数（当前 bundle 中为 `b(n)`）；
- 属性访问变成带局部别名的 `obj[alias(0x1234)]` 调用（`const x = b`）。

这只是提高了一点门槛，并不是真正的保护。`tools/research/app-strings.mjs` 可以从解密后的
bundle 中加载解码器，并解析任意字符串索引。

## 传输方式：WebHID

- 设备选择：`navigator.hid.requestDevice({ filters: [...] })`，带有一长串
  `{ vendorId, productId, usagePage: 0xff1b, usage: 0x91 }` 过滤条件，覆盖众多 CIDOO 及其他
  型号，包括 `{ vendorId: 0x2e3c, productId: 0xc368 }`（C80）。
- 打开设备：`device.open()`，然后 `device.sendReport(0x01, packet63)` 和
  `device.addEventListener('inputreport', ...)`。
- 收到的 `reportId === 0x01` 事件会被解析：63 字节负载以命令字节开头。
- 还有一个桥接层（`window.qt` / `QWebChannel`），用于将同一个应用嵌入 Qt 外壳，
  但设备通路仍然是普通的 HID 报告。
- 一个心跳任务会定期发送 `0x01` 数据包，队列/调度器负责处理超时、重试和响应匹配。

设备控制不使用任何 WebSocket/HTTP；云端只负责提供页面。

## bundle 中的协议分层

- **旧层**：`class ahz`（发送）+ `class ahA`（解析响应）——基于事件
  （`deviceStatus`、`lightConfig`、`sideLightConfig`、`customLightColors`、`lightModes`、
  `fnEditable`、`keyData`、`macroData`、`appFunctionTrigger`、`deviceAck`、`sleepTimer` 等）。
- **新层**：一个设备管理器，提供 `execute({ name, packets, matcher, retries, timeout })`；
  一个 `DeviceController`（握手、产品信息、序列号、设置、进入 bootloader、校准等）
  以及一个支持能力/能力缓存（`SupportData`）。
- 命令 ID 定义在 `ahM` 枚举中（见 `docs/protocol.md`）。

## 应用暴露的功能区域

- 灯光：灯效列表、主灯和侧灯配置（模式、亮度、速度、前景色/背景色、方向、全彩、电源、定时器）、
  逐键静态颜色、LED 测试、灯光同步。
- 按键：默认层和 Fn 层的重新映射、Fn 键可编辑性、按键/功能触发事件。
- 宏：基于槽位的宏步骤（键码、类型、状态、延迟）、复制/完成处理。
- 磁轴开关：全键校准、死区、快速触发（RS / RKRT）、SOCD / PRCS 数据、
  行程精度、轴体类型、回报率、手柄模式、DKS / MDS、预设。
- 设置：睡眠/待机定时器、Win/Alt/Ctrl 锁定标志、超级性能模式、6 键模式、
  恢复出厂设置、进入 bootloader、点阵屏（其他型号）。
- 应用中的可搜索字符串提到了“在线”固件更新流程；`0x0B` =
  `ENTER_BOOTLOADER`。配置不需要它，因此视为超出范围。

## 对原生驱动的意义

- 键盘在普通的 HID 集合上监听；任何能打开该设备路径的进程都可以与它通信。
  在 Windows 上就是 `CreateFile` + `WriteFile` / `ReadFile`，不需要内核驱动，
  也不需要管理员权限。
- 本项目已经通过实时探测（原生 P/Invoke，无第三方库）从 C80 收到了有效的
  `0x01`、`0x0D` 和 `0x15` 响应——见 `docs/protocol.md`。
- 唯一真正的风险是向键盘 flash 写入错误数据，而不是访问控制问题。
  这通过先读取再备份、能力门控以及分阶段功能验证来应对。
