# Хост, команды и мост игры

Хост `nexus` — один процесс на проект. Он держит реестр команд и отдаёт его людям и агентам сразу по всем
транспортам: командная строка, локальный HTTP API, файловый канал efc/1 и MCP. Запущенная игра с мостом добавляет
свои команды в реестр хоста, так что агент управляет игрой так же, как сборкой.

```
nexus (CLI) ─┐                     ┌─ task.run, apk.install, app.start, logcat, device.screen …
HTTP API ────┼─▶ хост (реестр) ────┤
канал efc ───┤                     └─ game.*, ui.*, views.*, app.* ──▶ мост (TCP, loopback) ──▶ игра
MCP (stdio) ─┘
```

## Части

| Часть | Путь | Что |
| --- | --- | --- |
| Команды | `src/AppCore.Commands/` | `CommandSpec`, `CommandCall`, `CommandRegistry`, `CommandResult`, `Batch`, коды выхода; без зависимостей от движка |
| Мост | `src/AppCore.Bridge/` | `GameBridge` (TCP-сервер внутри игры), команды игры, `Png` |
| Хост | `src/Host/` | программа `nexus`: реестр, вызовы, транспорты, игры, команды хоста |

## Коды выхода

Одни на всех транспортах; клиенты ветвятся по коду и по `reason`, не по тексту.

| Код | Значение | | Код | Значение |
| --- | --- | --- | --- | --- |
| 0 | успех | | 7 | отменено |
| 1 | ошибка | | 8 | отказ (нет прав, человек не подтвердил) |
| 2 | неверные аргументы | | 10 | нет сервера (хост не запущен) |
| 3 | нет такой команды | | 11 | цель неоднозначна |
| 4 | упало, или сервер перезапустился | | 12 | нет цели (игра не подключена, игра не отвечает) |
| 5 | время вышло (вызов может ещё идти) | | 13 | сервер молчит |
| 6 | занято | | | |

Коды 10 и 13 — клиентские: отсутствие игры команда сообщает кодом 12 и `reason: "no-game"`.

## Запуск хоста

```
nexus start                 запустить хост проекта в текущей папке (возвращается сразу)
nexus <команда> [арг…]      вызвать команду; не запущенный хост запускается
nexus help [команда]        команды и их аргументы
nexus --json <команда> …    весь результат в JSON
nexus --no-wait <команда>   напечатать id вызова и вернуться; итог — nexus wait <id>
nexus batch <файл.json>     несколько команд одним вызовом (см. «Пакеты»)
nexus mcp                   MCP-сервер на stdio
nexus stop                  остановить хост
nexus guard                 поднимать хост на каждый запрос в канал efc
nexus --version             версия этой сборки
```

Опции перед командой: `--project <папка>` (иначе — папка с `nexus.tasks.json` или `.nexus` выше текущей), `--json`,
`--no-wait`, `--wait <с>`, `--log` (вывод хоста в `.nexus/host.log`). Состояние хост держит в `.nexus/` (в git не
идёт): `host.json` (порт, токен, pid), `artifacts/`, `efc/`, `host.log`.

На Windows `nexus start` выходит из job-объекта запустившего процесса, поэтому исполнитель задач, ждущий своих
детей, хост не ждёт.

Хост работает из своей копии, `.nexus/bin/nexus.exe`: `nexus start` копирует туда сборку, из которой его запустили,
и запоминает её (`.nexus/bin/source.txt`). Поэтому сборка может писать новый `nexus`, пока хост работает.

Задачи: `host.win` (публикует `artifacts/host/nexus.exe`), `host.start`, `host.stop`.

### Обновление работающего хоста

`host.upgrade [--build <задача>] [--from <exe>] [--force]` запускает задачу сборки (например, `host.win`), проверяет,
что новая сборка запускается (`nexus --version`), переименовывает работающий exe в `.old`, кладёт новый на место и
запускает его с `--after <pid>`. Новый хост отмечается (`.nexus/upgrade.json`), ждёт, пока старый ответит на вызов и
выйдет, и тогда занимает порт и канал efc; запросы, пришедшие в это время, ждут в канале. Если новый хост не
отметился за 15 с, его снимают и возвращают старый exe — хост не остаётся лежать. Пока идут другие вызовы, команда
отказывает (код 6), если нет `--force`.

### Страж

Командная строка и MCP сами поднимают лежащий хост; клиент efc не может. За него это делает страж: маленький процесс
(`nexus guard`, один на проект), который, пока хост лежит, держит пульс канала с `state: "busy"` и запускает хост,
как только появится запрос; дальше пульс ведёт хост. Так хост работает, только когда нужен, и возвращается после
остановки или падения.

| Команда | Что |
| --- | --- |
| `guard.install` | копирует сборку хоста в `.nexus/bin/guard/`, на Windows добавляет её в автозапуск пользователя (HKCU Run) и запускает |
| `guard.status` | работает ли, автозапуск |
| `guard.uninstall` | останавливает и убирает из автозапуска (сам хост продолжает работать) |

Что делает, страж пишет в `.nexus/guard.log`. Два хоста на один проект не бывает: `.nexus/host.lock` держится всё
время жизни хоста.

## Команды хоста

| Команда | Что |
| --- | --- |
| `ping`, `host.status`, `host.stop`, `host.upgrade` | сам хост |
| `guard.install`, `guard.status`, `guard.uninstall` | страж, поднимающий хост по запросу |
| `task.list`, `task.run <имя>` | задачи `nexus.tasks.json` с окружением тулчейна |
| `project.start <папка>` | запускает хост проекта вне движка (игры на его SDK): с инструментами движка и `NEXUS_STUDIO_ROOT`, см. [sdk.md](sdk.md) |
| `device.list`, `device.use <id>` | Android-устройства; устройство для команд без `--device` (хранится в `.nexus/device.txt`) |
| `device.wake` | включает экран и снимает блокировку без PIN; падает, если разблокировать должен человек (приложение за тёмным экраном стоит на паузе). Некоторые прошивки (MIUI) не дают adb нажимать кнопки — тогда только проверяет |
| `apk.install <apk>`, `app.start <пакет> [--cold]`, `app.stop`, `app.meminfo`, `app.cpu <пакет> [--seconds]`, `logcat [--pkg] [--last]`, `device.screen` | устройство (adb из тулчейна); `app.cpu` — сколько % ядра потратило приложение |
| `device.run <exe> [аргументы…] [--with <пути>]` | кладёт консольную программу, собранную для Android (и файлы или папки `--with`), в `/data/local/tmp/nexus/<имя>`, запускает и возвращает вывод и код выхода |
| `game.list`, `game.launch <exe> [--env K=V] [--wait с]`, `game.attach [pid] [--android <пакет>] [--wait с]`, `game.detach [id] [--all]` | игры с мостом |
| `trash.clean` | чистит корзину канала efc |

Команда, которой нужно «да» человека (флаг `Confirm`), на Windows спрашивает окном; на других системах нужен
`NEXUS_CONFIRM=yes` в окружении хоста. Файлы, которые возвращает команда (снимки), — артефакты: лежат
в `.nexus/artifacts/` 30 минут и отдаются путём.

## Транспорты

**HTTP.** `127.0.0.1`, порт и токен — в `.nexus/host.json`, заголовок `Authorization: Bearer <токен>`.

| Запрос | Что |
| --- | --- |
| `GET /v1/commands` | каталог: имена, описания, аргументы, флаги |
| `POST /v1/call` `{command, args, wait, timeout, from}` | вызов; с `wait` ответ — итог, иначе id |
| `POST /v1/batch` `{batch, onError, …}` | пакет |
| `GET /v1/calls/<id>?wait=<с>` | состояние вызова (`running`, `waiting`, `done`), фаза, прогресс, вопросы и итог |
| `POST /v1/calls/<id>/cancel` | отмена |

**efc/1.** Канал — `.nexus/efc`; `.efc-channels.json` в корне проекта называет его, так что `efc list` его находит.
Возможности: `cancel`, `batch`, `steps`, `artifacts`; артефакты приходят путями проекта. Агент в ВМ с примонтированной
папкой проекта зовёт хост без сети:

```
efc --channel "<проект>/.nexus/efc" call help
efc --channel "<проект>/.nexus/efc" batch samples/AppDemo/flows/gate.batch.json
```

**MCP.** `nexus mcp` говорит JSON-RPC по stdio: `tools/list` отдаёт каждую команду инструментом (точки становятся
`_`, аргументы — схемой входа, `readOnlyHint` — у команд, которые ничего не меняют), `tools/call` отвечает текстом и,
для PNG-артефактов, картинкой. Когда игра подключается или уходит, список меняется и сервер шлёт
`notifications/tools/list_changed`.

## Пакеты

Формат efc: шаги идут по порядку, каждый может читать итоги прежних и проверять свой.

```json
{ "onError": "stop", "batch": [
  { "id": "launch", "command": "game.launch", "args": ["artifacts/appdemo/win-x64-bridge/appdemo.exe"] },
  { "id": "ready",  "command": "game.ready" },
  { "id": "gold",   "command": "ui.text", "args": ["gold"], "expect": { "data": { "text": "Gold: 10" } } },
  { "id": "before", "command": "game.counts" },
  { "id": "again",  "command": "app.restart" },
  { "id": "after",  "command": "game.counts", "expect": { "data": { "textures": "${before.textures}" } } },
  { "id": "quit",   "command": "app.quit", "always": true } ] }
```

`${шаг.путь}` читает `data` прежнего шага (а также `exitCode`, `output`, `ok`); значение ровно из одной ссылки
сохраняет тип. `expect` понимает `exit`, `output`, `notOutput`, `data`. `always` выполняется и после ошибки или
отмены. `onError` и `timeout` работают пошагово. В итоге — `items[]` со `status` (`ok`, `failed`, `skipped`,
`cancelled`) и `exitCode` у каждого шага.

## Свои команды

```csharp
registry.Add(new CommandSpec
{
    Name = "math.add",
    Summary = "Adds numbers",
    Args = new[] { CommandArg.Pos("a", "first"), CommandArg.Pos("b", "second"), CommandArg.Flag("--round", "round the sum") },
    Flags = CommandFlags.ReadOnly,
    Handler = c =>
    {
        double sum = c.Number("a") + c.Number("b");
        c.Data["sum"] = c.Flag("--round") ? Math.Round(sum) : sum;
        c.Out.Append(sum).Append('\n');
    },
});
```

- Имя — слова в нижнем регистре через точку: `ui.click`, `app.restart`.
- Аргументы — позиционные (`Pos`, необязательный — с `required: false`), опции (`Opt`, с `ArgKind`) и флаги;
  `Rest` забирает остаток строки. Реестр проверяет их до обработчика (код 2).
- `Out` — текст для человека; `Data` — итог для программы; `Artifacts` — файлы.
- `Fail(код, ошибка, reason)` завершает вызов ошибкой; исключение становится кодом 4.
- Флаги: `ReadOnly` (ничего не меняет), `Long`, `Confirm` (сначала спросить человека), `Idempotent`.
- Команда, которой надо чего-то дождаться (кадра, перезапуска), ставит продолжение: `c.Continue(call => готово)`;
  реестр опрашивает его, пока оно не вернёт `true`. В игре — раз за обновление, игра при этом идёт.

## Мост игры

Игра, собранная с `-p:NxBridge=true` (define `NX_BRIDGE`), открывает TCP-сервер на `127.0.0.1` (порт
`NX_BRIDGE_PORT` или свободный; `NX_BRIDGE=0` выключает), пишет в лог строку `NXBRIDGE {"app","pid","port","token"}`
и на десктопе кладёт `%LOCALAPPDATA%/NexusStudio/games/<pid>.json`. Запрос — одна строка JSON
`{token, command, args, timeout}`; вызов выполняется на главном потоке игры между обновлениями.

```csharp
GameBridge.Start("appdemo");            // до цикла
GameBridge.Target.Surface = surface;   // на что смотрят команды
GameBridge.Target.Views = views;
GameBridge.Target.Boot = boot;
// в OnUpdate:
GameBridge.Update(); wake = Math.Min(wake, GameBridge.NextWake);
// в OnFrame, после отправки кадра:
GameBridge.AfterFrame();
GameBridge.Stop();                      // после цикла
```

Без define ничего от моста в сборку не попадает (демо: 3,82 МБ без него, 4,68 МБ с ним). На Android сборка с мостом
добавляет в манифест разрешение `INTERNET`; хост находит игру по её строке в logcat и пробрасывает локальный порт
через `adb forward`.

Команды игры:

| Команда | Что |
| --- | --- |
| `game.status`, `game.ready [--timeout с]` | состояние игры; дождаться, пока ничего не грузится, не перезапускается и не переключает страницы |
| `game.logs [--last N] [--since строка] [--grep текст] [--errors]` | лог игры (хранятся последние 2000 строк; `data.next` — строка, с которой продолжать) |
| `game.counts` | читатели событий, текстуры, поверхности, управляемая память, перезапуски: для проверки утечек вокруг перезапуска |
| `ui.tree [--from имя] [--depth N] [--all]`, `ui.find <запрос>`, `ui.inspect <имя>` | дерево элементов |
| `ui.text <имя>`, `ui.click <имя>`, `ui.type <имя> <текст…> [--clear]`, `ui.set <имя> [--text] [--add-class] [--remove-class] [--style]` | читать элементы и действовать на них |
| `ui.shot` | PNG следующего кадра |
| `views.state`, `views.page <id> [--screen]`, `views.popup <id>`, `views.back`, `views.error <текст>` | навигация |
| `app.restart [--reason]`, `app.quit` | перезапуск в том же процессе (ждёт загрузки), выход |

Клик нажимает и отпускает указатель в середине элемента и ждёт два обновления, так что к ответу обработчики уже
отработали. Хост добавляет к каждой из этих команд `--game <id>`, когда подключено несколько игр.

## Гейт демо

`samples/AppDemo/flows/gate.batch.json` (Windows) и `gate.android.batch.json` (телефон) запускают демо, входят в мир,
берут бонус, читают золото, снимают экран, перезапускают и сравнивают счётчики до и после, проверяют, что в логе
нет ошибок. Задачи `gate.cli` и `gate.cli.android` гоняют их через `nexus batch`; через efc —
`efc --channel <проект>/.nexus/efc batch samples/AppDemo/flows/gate.batch.json`.
