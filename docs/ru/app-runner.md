# Запуск приложения

`NexusStudio.AppCore.App` (`src/AppCore.App`) ведёт приложение с экранами от старта до выхода: окно и цикл
([app-loop.md](app-loop.md)), шрифты, интерфейс из `Assets/App/app.json` ([app-views.md](app-views.md)), загрузку,
перезапуск в том же процессе и модули. Приложение отдаёт ему `AppSpec` и свой код — статические функции.

## Минимальное приложение

```csharp
internal static unsafe class MyApp
{
    public static int Main()
    {
        AppSpec spec = AppSpec.Default("mygame");
        spec.Title = "My game";
        (spec.Width, spec.Height) = (1600, 900);
        spec.Hooks = new AppHooks { Setup = &Setup, Click = &Click };
        spec.Modules = new[] { AudioModule.Create() };   // по желанию: -p:NxAudio=true
        return AppRunner.Run(spec);
    }

    private static void Setup() { /* экраны построены: привязать, заполнить, подписаться */ }
    private static void Click(int element) { /* нажатый элемент AppRunner.Tree */ }
}
```

`AppSpec` (всё, кроме `Name`, необязательно; `AppSpec.Default(name)` заполняет значения по умолчанию):

| Поле | Что |
| --- | --- |
| `Name`, `Title` | имя приложения (логи, папка данных) и заголовок окна |
| `Width`, `Height`, `Mode`, `Vsync` | окно и режим кадров (по умолчанию `OnDemand`; `NX_VSYNC=0` выключает vsync; `NX_WINDOW=WxH` задаёт размер окна на прогон — например, проверить портрет на десктопе) |
| `Dir` | папка файлов приложения; по умолчанию — папка исполняемого файла |
| `HotReloadDir` | папка проекта, откуда читать экраны и за которой следить (с `HotReloadModule`) |
| `ReferenceWidth`, `Theme`, `RootType`, `HostTypes`, `Registry` | замещают раздел `ui` в `app.json` |
| `TreeCapacity` | начальная ёмкость дерева UI (растёт при нужде) |
| `Hooks`, `Modules` | код приложения и модули |
| `TickRate`, `TickCatchUp` | шагов в секунду у хука `Tick` (0 — нет) и сколько он догоняет после задержки (0 — 4) |

## Хуки

Все — указатели на функции, любой можно не задавать. Запуск: `Setup` → (`Tick`… → `Update` → экраны → `LateUpdate` →
`Frame`)… → `Teardown`; перезапуск: `Restart` → `Teardown` → `Setup` в том же процессе. Обновление рисует кадр, только
если на экране что-то изменилось: пробуждения, которые просят `LateUpdate`, модули, экраны и тики, — это обновления
(`AppFrame.TickAt`). Код, который рисует мимо дерева (во `Frame`), просит свои кадры через `AppFrame.Request()` или
`AppFrame.WakeAt`.

| Хук | Когда |
| --- | --- |
| `Setup` / `Teardown` | экраны построены / сейчас будут разрушены |
| `Restart(in RestartInfo)` | запрошен перезапуск, до разрушения |
| `Click(int)`, `Signal(in AppSignal)`, `Value(in UiValueChanged)` | нажат элемент, сигнальная кнопка, изменилось значение контрола |
| `Tick(double)` | фиксированный шаг `TickRate`, получает его длину в секундах: ноль или несколько раз за обновление, до `Update` (`FixedUpdate` в Unity) |
| `Update(in AppTime)` | каждое обновление, до экранов |
| `LateUpdate(in AppTime) → double` | после экранов; возвращает, когда обновиться снова (`double.PositiveInfinity` — только по вводу) |
| `Frame(ref FrameContext)` | после отрисовки UI, до вывода кадра |
| `BackAtStart → bool` | системное «назад» на стартовой странице без попапов: true оставляет приложение; без хука (или false) — выход |

События для хуков раннер читает сам; другие (`UiSubmit`, `UiFocusChanged`, …) приложение читает своими читателями,
заведёнными в `Setup`.

Состояние, доступное приложению: `AppRunner.Tree`, `Root`, `Views`, `Surface`, `Boot`, `Images`, `Fonts`, `Assets`,
`Manifest`, `Dir`, `Spec`, `Ticks`; `AppRunner.Quit()`.

### Фиксированные тики

Логика игры, которой нужен ровный темп (симуляция, сетевой клиент, бот), идёт в `Tick` с заданным `TickRate`, а не в
пробуждение каждый кадр. Каждое обновление получает тики, которые к этому моменту наступили (`FixedStep`); после
задержки (долгий кадр, отладчик) догоняется не больше `TickCatchUp` из них, остальные отбрасываются, а не
проигрываются разом (`AppRunner.Ticks.Dropped`). В фоне тики останавливаются, а по возвращении начинаются заново:
время отсутствия не проигрывается. Тики не стоят кадров: стол, чей бот думает 30 раз в секунду, а фишки стоят, не
рисует ничего, а пока фишка движется, движение рисуется с частотой дисплея. `FixedStep` можно использовать и отдельно.

## Модули

`AppModule` — набор статических функций, которые раннер вызывает вокруг кода приложения: `Start` (один раз, до первого
`Setup`), `Setup` / `Teardown` (каждый запуск, после / до приложения), `Update → double` (следующее обновление),
`AfterFrame`, `Stop` (один раз, при выходе). Модули движка:

- `HotReloadModule.Create()` — перезагрузка стилей и вёрстки из `HotReloadDir` (десктоп, `NxHotReload`). Раз это модуль,
  приложение без него не тащит за собой слежение за файлами.
- `AudioModule.Create()` — звуки из `sounds.json` ([audio.md](audio.md)).
- `BridgeModule.Create(name)` — мост игры ([host.md](host.md#мост-игры)).

## Шрифты

Если рядом с приложением лежит `fonts.json` (его делает SDK из шрифтов, которые используют экраны, см.
[sdk.md](sdk.md#шрифты)), раннер загружает набор шрифтов до интерфейса: `AppFiles.LoadFonts(dir, problems)`. Без него —
встроенный запасной шрифт.

## Перезапуск

`AppScreenEvent` `Reboot` перезапускает приложение, `Quit` — завершает. После перезапуска раннер сравнивает читателей
событий, текстуры, поверхности и управляемую память с первым запуском и пишет в лог, что осталось лишним.

## Цветовое пространство

Раннер ставит цветовое пространство из `ui.colorSpace` в `app.json` ([app-views.md](app-views.md)) до загрузки первой
картинки: `Nx.SetColorSpace(Nx.ColorSpaceLinear)` делает цветные текстуры, загруженные после этого, sRGB-текстурами,
переводит цвета интерфейса в линейный свет и рисует кадр в свою цель, которая выводится на экран с кодированием в sRGB.
Атласы шрифтов — данные, их это не касается.

## Папка данных и режим окна

- `NxUtil.DataDir(org, app)` — папка для данных приложения (настройки, сохранения), доступная на запись: данные
  пользователя на десктопе, файлы приложения на Android.
- `Nx.SetWindowMode(mode, w, h)` — окно (`Nx.WindowWindowed`, с размером), полный экран (`WindowFullscreen`) или окно
  без рамки на весь экран (`WindowBorderless`); на Android ничего не делает.
- `NxUtil.IsAndroid` — true на Android (`OperatingSystem.IsAndroid()` в сборке linux-bionic даёт false).
