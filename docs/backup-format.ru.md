# Формат бэкапа (схема v1)

[English](backup-format.md) | [Русский](backup-format.ru.md)

`cidoo backup` записывает JSON-файл в UTF-8 (свойства в camelCase, с отступами). Это снимок
конфигурации клавиатуры только на чтение; версия схемы — `1`.

| Поле | Содержимое |
|---|---|
| `schemaVersion` | `1` |
| `capturedAt` | Локальное время со смещением UTC (ISO 8601) |
| `toolVersion` | Версия `Cidoo.Core`, создавшая файл |
| `identity` | `vendorId`, `productId`, `hidProductName`, `productInfoRaw`, `productInfoFields[]`, `product`, `firmware`, `buildTimestamp`, `serialNumber`, `mode`, `batteryStatus`, `batteryPercent`, `triMode`, `supportDataHex`, `capabilities[]` |
| `lighting.main`, `lighting.side` | `modesReceived`, `modes[]`, `maxSpeed`, `maxBrightness`, `rawModesPacketHex`, `configReceived`, `config { mode, brightness, speed, foreground {r,g,b}, background {r,g,b}, direction, fullColor, power, timer }`, `rawConfigPacketHex` |
| `lighting.customLight` | `currentLayer`, `rawNumberPacketHex`, `layers[]`: `{ layer, pageCount, complete, colors[{index,r,g,b}], rawPagesHex[] }` для L0 и L1 |
| `keymap.default`, `keymap.fn` | `layer`, `pageCount`, `complete`, `keys[{index,code1,hidCode,code3,code4}]`, `rawPagesHex[]` |
| `keymap.fnEditable` | `received`, `keys[]` (индексы клавиш, редактируемых на слое Fn), `rawPacketHex` |
| `macros[]` | 10 слотов: `slot`, `isAssigned`, `isCopy`, `index`, `type`, `stepLength`, `count`, `pageCount`, `steps[{keyCode,type,state,delay}]`, `rawDataHex` (256-байтный слот), `rawPagesHex[]` |
| `advancedKeys` | `pageCount`, `entries[{index,typeCode}]`, `rawPagesHex[]` |
| `socd` | `received`, `configs[{index,state,model,keyCode1,keyCode2}]`, `power {power,keyCode1,keyCode2}`, `dataPageCount`, `rawDataPagesHex[]`, `rawPowerPacketHex` |
| `axis` | `received`, `pageCount`, `entries[{index,switch}]`, `rawPagesHex[]` |
| `deadBand` | `received`, `pageCount`, `entries[{index,top,bottom}]`, `rawPagesHex[]` |
| `triggers` | `config {triggerUnitRaw,maxTriggerTravelRaw,minTriggerTravelRaw,triggerUnit,minTravel,maxTravel}`, `rawConfigPacketHex`, `keyCount`, `failedCount`, `abortedEarly`, `keys[{index,row,col,mode,travel,interval1,interval2}]` |
| `settings` | `pollRate`, `pollRateHz`, `rawPollRatePacketHex`, `sleepTimer {sleepSeconds,standbySeconds}` (по USB отсутствует), `rawSleepTimerPacketHex`, `locks {lockWin,lockShiftTab,lockAltF4,lockAltTab,superPerformanceMode,supportsSuperPerformance,is6KeyMode}` |
| `transactions[]` | Все пакеты по порядку: `{ "direction": "TX" \| "RX", "hex": "01 00 ..." }`; убирается флагом `--no-trace` |

## Соглашения

- Все значения `*PacketHex` / `rawPagesHex` — точные 63-байтные payload'ы (hex, через пробел,
  report ID `0x01` отрезан), ровно как их вернуло устройство. Это источник истины для будущего
  восстановления: запрос на запись использует ту же раскладку payload'а с байтом подкоманды записи.
- `rawDataHex` слота макроса — плоский 256-байтный буфер слота (payload'ы страниц со смещением
  58 байт).
- Нулевые записи раскладки означают «умолчание прошивки / нет переопределения»; в заводском
  состоянии C80 возвращает все нули. Неиспользуемые слоты макросов — все `0xFF`
  (`isAssigned: false`).
- `sleepTimer` по USB отсутствует, потому что устройство отвечает на `0x14 [1]=0x02` пустым
  пакетом; сырой ответ всё равно сохранён в `rawSleepTimerPacketHex`.
- `--no-triggers` пропускает 132 чтения триггеров по клавишам (`keys` пуст, `keyCount` = 0,
  trigger config всё равно читается). `--no-trace` убирает `transactions` из файла.
- `BackupJson.Deserialize` из `Cidoo.Core.Backup` читает ту же схему обратно в `DeviceBackup`
  (покрыто юнит-тестами).
