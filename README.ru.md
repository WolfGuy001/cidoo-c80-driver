# cidoo-c80-driver

[English](README.md) | [Русский](README.ru.md)

Нативное офлайн-приложение для Windows для настройки клавиатуры **CIDOO C80** — замена
браузерному WebHID-конфигуратору производителя (`cidoo.illumipc.com`).

> **Статус:** этапы 1–7 готовы — ядро протокола, HID-транспорт на чистом Win32, диагностический CLI,
> полный бэкап конфигурации (только чтение), запись подсветки, раскладки/настроек, макросов,
> магнитных настроек и WPF-приложение (Fluent UI в стиле Wintoys) реализованы и проверены на
> реальной C80 по USB (158 юнит-тестов проходят). Прошивка/bootloader — вне рамок.

Клавиатура — обычное USB HID-устройство. Онлайн-драйвер — это веб-страница, которая общается с
клавиатурой через WebHID, а протокол — простые бинарные отчёты. Устройству не нужны ни браузер, ни
интернет, ни драйвер ядра, ни софт производителя. Проект повторяет этот протокол напрямую поверх
HID API Windows.

## Устройство

| | |
|---|---|
| Модель | CIDOO C80 |
| USB VID / PID | `0x2E3C` / `0xC368` |
| Интерфейс настройки | HID-коллекция, usage page `0xFF1B`, usage `0x91` (vendor-defined) |
| Отчёты | 64 байта на проводе: report ID `0x01` + 63-байтный пакет |
| Product info (`0x0D`) | `W669,34,KB,ML,QK75EHEARGB,V3.22.00` |
| Дата сборки (`0x0D` страница 1) | `Aug 20 2026,14:41:39` |
| Возможности (handshake `0x01`) | any-key calibration, custom per-key lighting, more-switch, poll rate, dead band, music rhythm, report key settings, SOCD, gamepad mode, rapid trigger (RS / RKRT), calibrated, lockWin |

C80 сообщает внутренний product id `QK75EHEARGB` и в handshake заявляет возможности магнитных
переключателей (калибровка любых клавиш, dead band, rapid trigger RS / RKRT, gamepad mode) — поэтому
в фирменном приложении рядом с подсветкой, ремапом и макросами есть и эти настройки.

## Как это работает

- Транспорт: HID report ID `0x01`, 63-байтные пакеты, первый байт — команда (`packet[0]`).
  Подробно: [docs/protocol.ru.md](docs/protocol.ru.md) ([English](docs/protocol.md)).
- Разбор официального веб-драйвера: [docs/web-driver-research.ru.md](docs/web-driver-research.ru.md)
  ([English](docs/web-driver-research.md)).
- На стороне устройства нет ни аутентификации, ни шифрования, ни подписи: настроить клавиатуру
  может любой процесс, который может открыть HID-коллекцию. На Windows это `CreateFile` +
  `ReadFile` / `WriteFile` в пользовательском режиме — без драйвера ядра и без прав администратора.

## Стек

| Уровень | Выбор | Почему |
|---|---|---|
| Язык / среда | C# 12, .NET 8 (LTS) | Установленный SDK, быстрая разработка десктопа, один self-contained `.exe` |
| HID-транспорт | Чистый Win32 (`setupapi.dll`, `hid.dll`, `kernel32.dll`) через P/Invoke | Ноль сторонних зависимостей; проверено на C80; полный контроль над таймаутами, отменой и hot-plug |
| Ядро протокола | Библиотека `Cidoo.Core` без UI и Win32 | Юнит-тестируемые кодеки пакетов, очередь команд, сессия устройства |
| GUI | WPF (MVVM, без тяжёлых фреймворков) | Зрелый, входит в .NET Windows Desktop Runtime, без возни с NuGet и упаковкой |
| CLI / диагностика | Консольный инструмент `Cidoo.Cli` (`cidoo.exe`) | `probe`, `info`, `dump`; используется для захвата и проверки протокола |
| Тесты | xUnit | Golden-тесты пакетов из живых дампов |

### Направление интерфейса

Приложение делается **в стиле Wintoys** — Fluent Design, но не копия его вёрстки и ресурсов:
Mica-фон окна через DWM, собственный заголовок, левая навигационная панель с иконками, скруглённые
карточки-секции, шрифт Segoe UI Variable, светлая/тёмная тема по системе, поддержка акцентного цвета.
Реализация — на WPF с собственными стилями на этапе 7.

Рассмотренные альтернативы: Rust + egui/Tauri (нет тулчейна Rust, больше работы по UI), C++/Qt
(тяжёлый тулчейн), Python + Qt/hidapi (не нативно, неудобная упаковка), Electron/Tauri с
переиспользованием веб-драйвера (не нативно, всё те же причуды WebHID и обфусцированный бандл).

## Структура репозитория

```
src/
  Cidoo.Core/            net8.0 — кодеки протокола, DeviceSession, сервисы подсветки/клавиш/настроек/макросов/магнитки, бэкап
  Cidoo.Hid/             net8.0-windows — HID-транспорт (SetupAPI + overlapped I/O)
  Cidoo.Cli/             net8.0-windows — cidoo.exe: probe | info | dump | backup | light | keys | settings | macros | magnetic
  Cidoo.App/             net8.0-windows десктопное WPF-приложение (Cidoo.exe)
tests/
  Cidoo.Core.Tests/      xUnit-тесты (golden-пакеты из живых дампов, сессия, JSON бэкапа)
docs/
  protocol.md            восстановленный протокол C80
  backup-format.md       формат JSON-бэкапа (схема v1)
  web-driver-research.md как устроен и загружается официальный онлайн-драйвер
  architecture.md        архитектура, правила безопасности, roadmap
  *.ru.md                русские переводы (ссылки со страниц на английском)
tools/
  research/              утилиты для разбора бандла производителя (только для разработки)
research/                локально: дампы app.js и черновые скрипты (в .gitignore)
```

`research/` не публикуется: там лежит JavaScript-бандл производителя. В репозиторий попадают только
наша документация и код.

## Сборка и запуск

Нужны Windows 10/11 и .NET 8 SDK (или новее).

```powershell
dotnet build Cidoo.sln
dotnet test Cidoo.sln
dotnet run --project src/Cidoo.Cli -- probe
dotnet run --project src/Cidoo.Cli -- info
dotnet run --project src/Cidoo.Cli -- dump
dotnet run --project src/Cidoo.Cli -- backup
dotnet run --project src/Cidoo.Cli -- light get
dotnet run --project src/Cidoo.Cli -- keys get --layer default
dotnet run --project src/Cidoo.Cli -- settings get
dotnet run --project src/Cidoo.Cli -- macros get
dotnet run --project src/Cidoo.Cli -- magnetic get
```

`cidoo info` на подключённой C80:

```
Device       : CIDOO C80 (0x2E3C:0xC368)
Interface    : usagePage=0xFF1B usage=0x0091 reports 64/64
Product      : QK75EHEARGB
Firmware     : V3.22.00
Product raw  : W669,34,KB,ML,QK75EHEARGB,V3.22.00
Serial       : (empty)
Mode         : USB
Battery      : 0% (status 0x00)
Tri-mode     : 0x00
Capabilities : IsSocd, IsAnyKeyCalibration, IsCustomLight, IsMoreSwitch, IsPollRate, IsDeadBand,
               IsMusicRhythm, IsReportKeySettings, IsGamePad, IsRS, IsRKRT, IsCalibrated, LockWin
SupportData  : 00 00 00 00 00 00 00 00 00 01 00 00 7F 1C 01 01 00 00
```

- `probe [--vid 2E3C] [--pid C368] [--all]` — список HID-интерфейсов с пометкой `[config]`.
- `info [--path ...]` — handshake, product info, серийник, расшифрованные возможности.
- `dump [--path ...]` — сырой hex TX/RX этих команд.
- `backup [--out file.json] [--no-triggers] [--no-trace]` — чтение всей конфигурации (только
  чтение) в JSON-бэкап; формат — [docs/backup-format.ru.md](docs/backup-format.ru.md)
  ([English](docs/backup-format.md)).

`cidoo backup` на подключённой C80 (~1.9 с, ~450 сырых пакетов):

```
Backup written: ...\cidoo-c80-backup-20270101-123456.json (264432 bytes, 448 raw packets)
  device     : QK75EHEARGB, firmware V3.22.00, build Aug 20 2026,14:41:39
  lighting   : main 14 mode(s) maxSpeed=4 maxBrightness=4 config=yes; side 0 mode(s) config=yes
  customLight: L0 8 page(s) complete, L1 8 page(s) complete
  keymap     : default 10 page(s) / 132 keys, fn 10 page(s) / 132 keys, fn-editable 1 key(s)
  macros     : 0 assigned of 10 slot(s)
  advanced   : 0 entr(y/ies) over 40 page(s)
  socd       : 0 config(s), power=off
  axis       : 132 key(s) over 3 page(s)
  deadband   : 132 key(s) over 5 page(s)
  triggers   : 132 key(s) read, 0 failed, config=yes
  settings   : poll rate 8000 Hz, sleep timer n/a, locks [win]
```

Замечания: C80 возвращает нули для клавиш раскладки на заводских значениях (хранятся только
переопределения); неиспользуемые слоты макросов — все `0xFF`; бэкап хранит и разобранные поля, и
сырые пакеты страниц, чтобы будущее восстановление записало обратно ровно то, что было прочитано.

`cidoo light` — чтение/запись подсветки (каждая запись проверяется чтением обратно):

```
cidoo light get
cidoo light set main --brightness 4 --speed 1 --fg FF8800 --bg 000000 --direction 0
cidoo light perkey get --layer 0|1 [--all]
cidoo light perkey set --layer 0 --index 12 --color FF0000 [--index 13 --color 00FF00 ...]
cidoo light perkey set --layer 0 --fill 202020
```

- `light set <main|side>` — чтение-изменение-запись: меняются только переданные поля; CLI печатает
  старый конфиг, отправленный и прочитанный обратно (код выхода 1 при расхождении).
- `light perkey set` — чтение-изменение-запись всех 8 страниц цветов (132 клавиши): устройство
  подтверждает (ACK) каждую страницу; если ACK не поддерживается, остальные страницы уходят без
  ожидания ответа.
- Запись цветов по клавишам автоматически переключает основную подсветку C80 в режим `10` (custom
  per-key); конфиг боковой подсветки не меняется. Чтобы вернуться к прежнему эффекту, выполни
  `light set main --mode <прежний режим>` (например, `2`).

`cidoo keys` — слои раскладки (каждая запись — чтение-изменение-запись всего 528-байтного слоя,
10 страниц с ACK, ожидание флага сохранения, затем проверка чтением обратно):

```
cidoo keys get [--layer default|fn] [--all]
cidoo keys set --layer default --index 68 --key B          # слот 68 (A) теперь выдаёт B
cidoo keys set --layer fn --index 69 --key C               # слой Fn, слот 69 (S) -> C
cidoo keys set --layer default --index 0 --code1 0 --hid 0x04 --code3 0 --code4 0
cidoo keys clear --layer default --index 68                # назад к умолчанию прошивки (нули)
```

- `--key NAME` принимает имена клавиш C80 (`A`..`Z`, `0`..`9`, `Esc`, `F1`..`F12`, `Space`, `Enter`,
  `Backspace`, стрелки, модификаторы, знаки препинания; см. `C80KeyLayout.Keys`). `--index 0..131` —
  слот матрицы устройства. Стандартные HID-клавиши пишут `code1=0x00, hid=HID usage`; фирменные коды
  можно записать через `--code1/--hid/--code3/--code4`.
- Нулевой слот — умолчание прошивки; ненулевые слоты — переопределения, которые хранит устройство.
  C80 подтверждает каждую страницу; флаг сохранения (`isStoringData`) опрашивается каждые 60 мс (на
  проверенном экземпляре он не поднимался, поэтому каждая запись ждёт окно 250 мс; `--no-storing-wait`
  пропускает ожидание).

`cidoo settings` — флаги блокировок, poll rate, таймер сна:

```
cidoo settings get
cidoo settings set --lock-win 0            # проверка по новому handshake, затем: --lock-win 1
cidoo settings set --poll-rate 4           # 1/2/4/8 кГц, проверяется чтением обратно
cidoo settings set --sleep-seconds 300 --standby-seconds 60
```

- Флаги блокировок (`--lock-win`, `--lock-shift-tab`, `--lock-alt-f4`, `--lock-alt-tab`, `--six-key`,
  `--super-performance`) пишутся через `0x14` и проверяются повторным чтением SupportData из
  handshake. `--super-performance` на C80 не поддерживается.
- Запись таймера сна использует фирменную раскладку (`0x14 [1]=0x01`), но C80 не отдаёт таймер сна
  по USB, поэтому CLI помечает её как непроверенную на этом транспорте.
- Смена poll rate заставляет клавиатуру на мгновение переподключиться в USB; новый запуск CLI сразу
  после этого может её не найти (повтори через ~0.5 с).

`cidoo macros` — слоты макросов (0x19):

```
cidoo macros get [--slot 0..9]
cidoo macros set --slot 0 --steps "B:down:30,B:up:10"
cidoo macros bind --slot 0 --layer default --index 68      # слот клавиши 68 (A) запускает макрос 0
cidoo macros clear --slot 0
```

- `--steps` — список через запятую `KEY:down|up[:delay[:type]]`: KEY — имя клавиши C80 или сырой
  HID usage (`0xNN`), delay (0..65535 мс) пишется в 16-битное поле задержки этого шага, type —
  0..15 (по умолчанию 0 = клавиатура). До 62 шагов на макрос.
- `macros set` пишет весь 256-байтный образ слота 5 страницами (`[1]` = номер слота, `[4]` = 58/24
  байт); C80 подтверждает каждую страницу пакетом `0x19 [1]=slot`, CLI проверяет чтением обратно.
- `macros bind` пишет слот раскладки (`code1=0x10`, `hidCode` = HID usage физической клавиши,
  `code3` = слот макроса) обычной 10-страничной записью с ACK, ожиданием сохранения и чтением
  обратно. `macros clear` шлёт `delMacroValue` (`0x19 [1]=0x03 [4]=slot`) и перезаписывает слот
  нулями; привязки клавиш автоматически не снимаются — используй `keys clear`.
- Замечание: фирменный редактор при записи кладёт в delay шага `i` задержку шага `i+1`; этот CLI
  пишет delay каждого шага как задано (чтение возвращает то же самое). Смысл поля задержки в
  прошивке и физическое воспроизведение привязанного макроса проверены только чтением обратно, а не
  автоматическим нажатием клавиш.

`cidoo magnetic` — магнитные настройки (триггеры, dead band, типы переключателей, SOCD):

```
cidoo magnetic get
cidoo magnetic trigger get [--index 68] [--all]
cidoo magnetic trigger set --index 68 --mode 0 --travel 200 --interval1 1 --interval2 1
cidoo magnetic trigger reset
cidoo magnetic deadband get [--nonzero]
cidoo magnetic deadband set --index 68 --top 5 --bottom 7
cidoo magnetic deadband reset
cidoo magnetic axis get
cidoo magnetic axis set --index 68 --switch 0x13
cidoo magnetic socd get
cidoo magnetic socd power on|off
cidoo magnetic socd set-config --index 0 --state 1 --model 0 --key1 A --key2 B
cidoo magnetic socd clear-configs
```

- Значения триггеров — сырые 16-битные единицы из trigger config (`0.01 мм` на C80; travel 170 =
  1.70 мм, диапазон 0.10–3.40 мм). `trigger set` группирует указанные клавиши и шлёт один пакет на
  вариант, затем проверяет чтение обратно по каждой клавише; `trigger reset` шлёт
  `0x21 [4]=0x18 [5]=0x06`.
- `deadband set` — чтение-изменение-запись 264-байтного образа (5 страниц, ACK, проверка чтением);
  `axis set` — чтение-изменение-запись 132-байтного образа типов переключателей (3 страницы, ACK).
  Замечание: C80 нормализует неизвестные коды типов при записи (`0x14` прочитался как `0x07`;
  заводское значение — `0x13`), и CLI сообщает о таком расхождении.
- `socd` читает/пишет две 40-байтные страницы данных (`state, model, keyCode1, keyCode2` на запись)
  и бит питания; для key1/key2 принимаются имена клавиш или сырые HID usage.
- Пока не выведены в CLI: подкоманды калибровки/ADC/trigger-теста, advanced keys (`0x22`), gamepad mode.

## Десктопное приложение

`src/Cidoo.App` — WPF-приложение в стиле Wintoys / Fluent Design (не копия): Mica-фон через DWM,
собственный заголовок, левая навигационная панель, скруглённые карточки, Segoe UI Variable,
светлая/тёмная тема по Windows (переключатель в заголовке), акцентный цвет. Работает с клавиатурой
через те же сервисы `Cidoo.Core`, что и CLI, поэтому каждая запись подтверждается ACK, при
необходимости ждёт сохранения во флеш и проверяется чтением обратно.

![Страница Lighting в светлой теме](docs/images/app-lighting.png)

![Страница Settings в тёмной теме](docs/images/app-settings-dark.png)

```powershell
dotnet run --project src/Cidoo.App
# или собранный exe:
src\Cidoo.App\bin\Debug\net8.0-windows\Cidoo.exe [device|lighting|keys|macros|magnetic|settings|about] [light|dark]
```

- **Device** — продукт, прошивка, дата сборки, серийник, режим подключения, батарея, чипы
  возможностей, сырой SupportData; Refresh и **Save backup…** (JSON, тот же формат, что `cidoo backup`).
- **Lighting** — конфиг основной/боковой подсветки (канал, эффект, яркость, скорость, направление,
  цвета фона/переднего плана, таймер, full colour, power) с чтением обратно; редактор цветов по
  клавишам с визуальной раскладкой 75%, палитрой, hex-полем, заливкой/очисткой и записью слоя (L0/L1).
- **Keys** — визуальная раскладка слоёв default/Fn: клик по клавише, назначение стандартной
  HID-клавиши или сброс к умолчанию; изменённые привязки подсвечиваются и помечаются
  (`M<слот>` для макросов).
- **Macros** — 10 слотов, редактор шагов (клавиша, нажатие/отпускание, задержка), сохранение/очистка,
  привязка к клавише слоя default или Fn.
- **Magnetic** — триггеры по клавишам (один слот или все 132), dead band, типы переключателей, SOCD.
- **Settings** — флаги блокировок, poll rate, таймер сна (справочно); проверка чтением обратно.
- **About** — версия и дисклеймер.

Ограничения приложения сейчас: текст интерфейса только на английском; восстановление из JSON-бэкапа,
advanced keys, калибровка/ADC и gamepad mode в UI пока не выведены (чтение в Core/CLI работает; см.
roadmap).

## Roadmap

- [x] **1. Ядро + CLI**: перечисление HID, очередь сессии с матчингом/ретраями, handshake,
  product info, серийник, сырой дамп пакетов.
- [x] **2. Чтение и бэкап**: полное чтение конфигурации (подсветка, раскладка, макросы, advanced
  keys, SOCD, типы переключателей, dead band, trigger-настройки, poll rate) в JSON-бэкап с сырыми
  пакетами.
- [x] **3. Подсветка**: конфиг эффектов (`0x07`/`0x08`) и per-key RGB (`0x09`), чтение обратно
  проверено на C80.
- [x] **4. Клавиши и настройки**: ремап (`0x18`, слои default и Fn с ожиданием флага сохранения),
  флаги блокировок (`0x14`), poll rate (`0x21` sub `0x09`), запись таймера сна (не проверена по
  USB) — проверено чтением обратно на C80.
- [x] **5. Макросы**: чтение/запись слотов макросов (`0x19`, 5 страниц с ACK), привязка к клавишам
  через раскладку `code1=0x10`, очистка через `delMacroValue` + нулевой образ — проверено чтением
  обратно на C80.
- [x] **6. Магнитные настройки**: триггеры по клавишам (`0x21` [4]=`0x18`), dead band (`0x26`),
  SOCD (`0x24`), типы переключателей (`0x25`) — записаны и проверены чтением обратно на C80.
  Калибровка/ADC, advanced keys и gamepad mode пока не выведены.
- [x] **7. WPF-приложение**: Fluent UI в стиле Wintoys (Mica, навигационная панель, карточки,
  светлая/тёмная тема), статус устройства + экспорт бэкапа, редактор подсветки с per-key полотном,
  редактор раскладки, редактор макросов, магнитные настройки, настройки — собрано и проверено на
  живой C80.
- [ ] **8. Прошивка / bootloader (`0x0B`)**: вне рамок. Единственная операция с риском «кирпича» —
  сознательно не реализуется.
- Идеи на потом: восстановление из JSON-бэкапа, UI для калибровки/ADC, advanced keys, gamepad mode,
  русская локализация интерфейса.

## Принципы безопасности

- Сначала читаем всё с клавиатуры, потом пишем; храним сырой бэкап исходного состояния.
- Одна команда за раз, матчинг по байту команды ответа, таймаут и ограниченные ретраи (в фирменном
  драйвере та же модель: очередь, stale window 600 мс, пауза 5 мс между записями, heartbeat `0x01`).
- Никогда не отправляем `ENTER_BOOTLOADER` и команды прошивки в обычной работе.
- Каждая раскладка пакетов проверяется на живом захвате с C80, прежде чем использоваться для записи.

## Дисклеймер

Неофициальный проект сообщества. Не связан с CIDOO / Witmod и не одобрен ими. Информация о протоколе
получена анализом публично отдаваемого веб-конфигуратора и наблюдением за HID-трафиком на нашем
собственном устройстве — для совместимости. Код производителя не распространяется.

## Лицензия

MIT — см. [LICENSE](LICENSE).
