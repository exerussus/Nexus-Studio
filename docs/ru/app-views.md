# Экраны приложения: страницы, попапы, фрагменты

`NexusStudio.AppCore.Views` (`src/AppCore.Views`) размещает экраны приложения в дереве UI: страницы (на экране одна), попапы (стек над страницей) и фрагменты (части, показанные в хосте страницы или попапа).

## Описание приложения

Вёрстка находится по соглашению: `Assets/App/Pages|Popups|Fragments/<Type>/<id>.uxml`, где `<Type>` — id в PascalCase (`world_map` → `WorldMap`). В `Assets/App/app.json` — только то, что не выводится:

```json
{
  "pages":     [ "login", { "id": "world_map", "back": "none", "cursor": "lock" }, { "id": "shop", "back": "page:world_map" } ],
  "popups":    [ "settings" ],
  "fragments": [ { "id": "hud", "in": "page:world_map", "host": "hud-slot" } ]
}
```

- **pages** — по порядку; первая — стартовая. `back`: `previous` (по умолчанию: назад по истории), `none` (системная кнопка «назад» на этой странице ничего не делает), `page:<id>`. `cursor`: `keep` (по умолчанию), `lock` (указатель скрыт и удержан в окне: игровое управление), `unlock` (видим и свободен: меню); применяется при показе страницы через `views.Platform` (задайте `surface.Input.Platform`); экран ошибки или критический экран освобождает указатель, пока поднят.
- **popups** — id.
- **fragments** — `in`: `page:<id>` или `popup:<id>`; `host`: `host-id` хоста фрагмента в вёрстке владельца. Без `host` берётся единственный хост владельца.

Id — латинские буквы, цифры, `_` и `-`, уникальны среди всех вью. `AppManifest.Parse` сообщает о проблемах с номерами строк (неизвестный ключ, занятый id, несуществующая цель «назад» или владелец) и не бросает исключений.

Необязательный раздел `ui` говорит, как показывать вёрстку, чтобы экраны, написанные под UI Toolkit, выглядели как там:

```json
"ui": {
  "theme": "Assets/App/UIToolkit/AppTheme.tss",
  "referenceWidth": 1920,
  "colorSpace": "linear",
  "rootType": "UIDocumentRootElement",
  "layers": [ "Game.Views.FullLayer" ], "safeLayers": [ "Game.Views.SafeLayer" ],
  "hostTypes": [ "Game.Views.FragmentHost" ],
  "elements": [ "Game.Ui.Icon=icon", "Game.Ui.Portrait=portrait/portrait__letter" ]
}
```

- **theme** — путь темы (`.tss`) в проекте; без него — встроенная тема движка.
- **referenceWidth** — сколько единиц вёрстки поперёк экрана («scale with screen size, match width» в UI Toolkit).
- **colorSpace** — `gamma` (по умолчанию) или `linear`: смешивать в линейном свете, как рисует Unity-проект в Linear
  color space (полупрозрачные заливки, затемнения и мягкие края выходят как там). Стоит одного полноэкранного прохода
  на каждый нарисованный кадр; если кадр не рисуется — ничего. Устройство без подходящей цели рисует в gamma и пишет
  об этом в лог.
- **rootType** — имя типа корневого элемента, для тем, которые его выбирают.
- **layers**, **safeLayers** — типы элементов-слоёв на весь экран и внутри безопасной зоны.
- **hostTypes** — типы хостов фрагментов другого рантайма (как `RegisterHostType`).
- **elements** — заглушки своих элементов ([ui-uxml.md](ui-uxml.md#свои-элементы-проекта)).

`UiSettings.MakeRegistry()` делает реестр элементов по ним; раннер приложения ([app-runner.md](app-runner.md))
применяет весь раздел.

Хост фрагмента в вёрстке:

```xml
<ui:UXML xmlns:ui="UnityEngine.UIElements" xmlns:v="NexusStudio.AppCore.Views">
    <v:FragmentHost host-id="hud-slot" />
</ui:UXML>
```

Вёрстка, написанная под другой рантайм, может оставить свой тип хоста: `views.RegisterHostType("Other.Namespace.FragmentHost")`.

## Таблица вью

```csharp
var manifest = AppManifest.Parse(text);
var views = new AppViews(manifest, tree, root, assets);
Views.Connect(views); // сгенерировано, см. ниже
views.Start();        // стартовая страница, в историю ничего не идёт
```

Вью получают плотные слоты: сначала страницы, затем попапы, затем фрагменты. `PageId`, `PopupId` и `FragmentId` оборачивают слот, поэтому попап нельзя передать туда, где ждут страницу. Слоты живут, пока живёт процесс; чтобы сохранить вью, храните его строковый id (`IdOf`, `TryFindPage`, `TryFindPopup`, `TryFindFragment`).

Всё о вью — массивы по слоту: `Ids`, `Kind`, `LayoutPath`, `RootOf` (корневой элемент, -1 пока не построен), `Shown`, `Hooks`, `BackAction` и `BackTarget` (страницы), `Owner`, `HostName` и `Host` (фрагменты).

Под `root` таблица создаёт три слоя во весь размер, снизу вверх: `PagesLayer`, `PopupsLayer`, `ScreensLayer`. Слои и корни вью не ловят указатель, поэтому клик по пустому месту доходит до того, что ниже.

`AppViews` читает клики из потока событий; `Dispose()` прекращает это, когда таблица больше не нужна.

## Страницы и история

| Вызов | Делает |
| --- | --- |
| `Start()` | показывает стартовую страницу (первую в `app.json`); в историю ничего не идёт |
| `SwitchToPage(page, withScreen)` | переходит на страницу: покинутая идёт в историю, открытые попапы закрываются |
| `SwitchToPrevPage(withScreen)` | назад на последнюю страницу истории; запись снимается, покинутая страница в историю не кладётся (A→B→C, назад, назад = A) |
| `Back(systemKey)` | «назад»: закрывается верхний попап; иначе — настройка `back` страницы: `page:<id>` — туда, `previous` — назад по истории, `none` — системная кнопка ничего не делает (возвращает false: приложение может выйти) |

История хранит последние `HistoryCapacity` (8) страниц; старейшая запись выпадает. `History` показывает её, от старых к новым.

С `withScreen: true` переход закрывает экран загрузки. Он поднимается сразу; первый `Update` после того, как хост нарисовал дерево (хост сбрасывает `UiTree.Changed`, когда рисует), строит страницу и переключает; затем экран держится не меньше `LoadingMinSeconds` (0.4 с). Пока `IsChangingPage`, запрос перехода ждёт и выполняется в конце под тем же экраном (побеждает последний); `Back` игнорируется.

`Update(now)` выполняет эти шаги и действия кликов. Вызывайте раз за обновление, после собственных обработчиков кликов приложения, и будите цикл в `NextWake`:

```csharp
public void OnUpdate(in AppTime time)
{
    // сначала собственные обработчики UiClick
    views.Update(time.Now);
    if (!double.IsPositiveInfinity(views.NextWake))
        AppFrame.WakeAt(views.NextWake);
}
```

## Попапы и фрагменты

| Вызов | Делает |
| --- | --- |
| `OpenPopup(popup)` | открывает поверх открытых; верхний ещё раз — ничего; один из нижних в стеке — отказ |
| `CloseTopPopup()` | закрывает верхний попап |
| `ShowFragment(fragment)` | показывает в его хосте вместо показанного там фрагмента; при нужде строит владельца, не показывая его |
| `HideFragment(fragment)` | скрывает |
| `Prewarm(slot)` | строит вёрстку сейчас, скрытой |

Вёрстка строится при первом показе вью (или прогреве). Непоказанное вью остаётся в дереве свёрнутым (`UiTree.SetCollapsed`: display: none, что бы ни говорили стили — не раскладывается, не рисуется, не ловит указатель) со своими элементами, стилями и состоянием. Повторный показ меняет один флаг: без выделений памяти, без пересчёта стилей поддерева. Постройка выделяет память; переключения после неё — нет.

Фрагмент видим, пока он показан и видим его владелец. `IsVisible(slot)` скажет.

## Действия в вёрстке

Навигация без кода пишется классами в вёрстке:

| Класс | Действие |
| --- | --- |
| `to-<id страницы>__navigation` | `SwitchToPage` |
| `open-<id попапа>__navigation` | `OpenPopup` |
| `to-back-page__navigation` | `Back()` |
| `signal-button` | событие `AppSignal`: `Id` — имя элемента (интернированное), `View` — слот вью |

`<v:SignalButton name="buy" text="Купить" />` (`xmlns:v="NexusStudio.AppCore.Views"`) — кнопка с сигнальным классом. Приложение читает сигналы:

```csharp
foreach (ref readonly AppSignal s in Events<AppSignal>.Read(signals))
    if (s.Id == Signals.Buy) ...   // Signals генерируется: по id на каждую сигнальную кнопку в вёрстке
```

Классы находятся один раз, при постройке вёрстки. Клик выполняет действие ближайшего элемента с ним (кнопка, карточка, любой элемент). Контрол внутри такого элемента оставляет клик себе: клик идёт ближайшему кликабельному элементу. «Назад» на элементе, который не кнопка, — это **затемнение**: срабатывает только на клик по самому элементу, никогда — по панели внутри:

```xml
<ns:FullLayer>
    <ui:VisualElement class="dimmer to-back-page__navigation" />
</ns:FullLayer>
<ns:SafeLayer>
    <ui:VisualElement class="panel"> ... </ui:VisualElement>
</ns:SafeLayer>
```

Действие выполняется в `Update`, после собственных обработчиков того же клика.

## Скрины

Три экрана поверх вью, снизу вверх: загрузка, ошибка, критический. Каждый — `Assets/App/Screens/Loading|Error|Critical/<вид>.uxml`, если он есть у приложения, иначе простой встроенный. Элементы находятся по имени; любого может не быть:

| Скрин | Имена | Вызовы |
| --- | --- | --- |
| загрузка | `status`, `progress` | `SetLoadingStatus(text)`, `SetLoadingProgress(0..1)` (`progress` занимает эту долю ширины родителя; меньше 0 — нет прогресса), `ShowLoadingScreen()`, `HideLoadingScreen()` |
| ошибка | `message`, `close` | `ShowError(text)`, `HideError()`; «close» или «назад» убирает её и шлёт `AppScreenEvent(ErrorClosed)` |
| критический | `title`, `message`, `details`, `reboot`, `quit` | `ShowCritical(message, details, canReboot, title)`, `HideCritical()`; «назад» ничего не делает; «reboot» и «quit» шлют `AppScreenEvent(Reboot / Quit)` — решает приложение |

Скрин строится при первом показе и дальше держится свёрнутым. Пока поднят, ловит указатель. `IsLoadingVisible`, `IsErrorVisible`, `IsCriticalVisible` — какие подняты.

## Загрузка приложения

`AppBoot` выполняет шаги старта приложения под экраном загрузки, затем показывает стартовую страницу:

```csharp
static BootStepResult Connect(ref BootContext c)
{
    c.Status = "Подключение…";
    c.Progress = ...;                       // 0..1, доля этого шага
    return done ? BootStepResult.Done : BootStepResult.Running;
}

var boot = new AppBoot(views);
boot.Add("Чтение настроек", &Settings);
boot.Add("Подключение", &Connect);
boot.Start();
// на каждом обновлении:
boot.Update(time.Now);
AppFrame.WakeAt(boot.NextWake);
```

Шаг — указатель на функцию, опрашиваемый раз за обновление, пока не вернёт `Done` (без потоков и async: долгая работа делится самим шагом или идёт в другом месте и опрашивается). Первый шаг выполняется после того, как экран загрузки нарисован; экран показывает прогресс всей загрузки и статус шага (или его имя). `Failed` — или исключение — поднимает критический экран с `BootContext.Error` и `Details`.

## Перезапуск

`AppRestart.Request(reason, message)` просит приложение начать заново с самого начала в том же процессе; из любого потока, запросы сливаются (побеждает первая причина). Приложение забирает его в начале обновления и пересобирает себя:

```csharp
if (AppRestart.TryTake(out RestartInfo info))
{
    Teardown();   // в обратном порядке: свои системы, читатели, AppLoop.RemoveSurface, AppImages.Dispose, views.Dispose; AppFrame.ResetTimers()
    Setup();      // как при первом старте, включая загрузку
}
```

Переживают перезапуск только `AppCarryOver<T>` (одно значение на выбор приложения: задаётся до разборки, забирается после) и `AppRestart.Last`. Забытое при разборке видно в проверке утечек: `EventReaders.Total`, `Nx.TextureLive()` и `AppLoop.SurfaceCount` должны вернуться к значениям первого старта (демо приложения пишет это после каждого перезапуска). `Views.Connect` сбрасывает сгенерированные элементы `E` всех вью.

## Сгенерированный код и поставляемый UI

`nexus-ui gen <project> <out.cs> [namespace]` читает `Assets/App/app.json` и вёрстку и пишет код вью. Проект получает его на каждой сборке, импортировав файл целей:

```xml
<Import Project="path/to/src/AppCore.Views/build/AppViews.targets" />
```

Генератор запускается перед компилятором, когда изменились `app.json` или вёрстка (`obj/.../NexusApp.g.cs`); `NxAppNamespace` задаёт пространство имён (по умолчанию `RootNamespace` проекта). Для каждого вью, где `<Type>` — его id в PascalCase:

```csharp
public static partial class WorldPage            // LoginPage, SettingsPopup, HudFragment, ...
{
    public static PageId Id => new(1);           // его слот
    public static Elements E;                    // E.Greeting, E.Add, ... — по int на именованный элемент, -1 пока не построен
    static partial void OnInit(AppViews views);  // пишите там, где нужно
    static partial void OnShow(AppViews views);
    static partial void OnHide(AppViews views);
}
```

и `Views` со всеми id (`Views.World`, `Views.Settings`, ...) и `Views.Connect(views)`, который проверяет, что таблица совпадает со сгенерированным кодом, и ставит хуки. `E` привязывается прямо перед `OnInit` (и снова при перестройке вью). Приложение пишет только нужные части:

```csharp
public static partial class WorldPage
{
    static partial void OnInit(AppViews views) => views.ShowFragment(HudFragment.Id);
    static partial void OnShow(AppViews views) => views.Tree.SetText(E.Greeting, "Привет");
}
```

`Signals` содержит id каждой сигнальной кнопки, найденной в вёрстке вью и скринов.

`nexus-ui pack-app <project> <out.uipack>` компилирует UI, который поставляет приложение, — вёрстку его вью и скринов, всё, что она использует, и темы проекта (`.tss`) — в один пакет; цель `NxPackAppUi` того же файла запускает его (в `obj/`). Приложение, которое публикует пакет как `app.uipack`, грузит его через `AppFiles.LoadUi(dir, out bytes)`: в рантайме ничего не разбирается. Без файла `LoadUi` читает текст (разработка, горячая перезагрузка).

Генератор останавливает сборку, если имя дважды встречается в одном вью, два имени дают одно поле, вёрстки нет или она не компилируется.

## Хуки вручную

Без генератора код вью — набор статических функций:

```csharp
views.SetHooks(id, new ViewHooks { OnInit = &OnInit, OnShow = &OnShow, OnHide = &OnHide });
```

Хуки — указатели на функции: без делегатов и виртуальных вызовов. Любой можно опустить. `OnShow` и `OnHide` срабатывают при каждой смене видимости, включая фрагменты: скрытие страницы сначала скрывает её фрагменты; показ сначала показывает страницу. При смене страниц старая скрывается до показа новой.

## Горячая перезагрузка

Во время разработки `AppHotReload` следит за `Assets/` папки проекта: сохранённая таблица стилей компилируется заново на месте, и все элементы перестилизуются; сохранённая вёрстка перестраивает вью, построенные из неё (или использующие её как шаблон). Перестроенное вью снова проходит `OnHide`, `OnInit` и `OnShow` и сохраняет, показано ли оно, своё место среди попапов и свои фрагменты.

```csharp
var assets = new UiAssets(new DirectoryAssetSource(projectDir)); // исходники, не копия рядом с exe
var reload = new AppHotReload(projectDir, assets, views, AppFrame.WakeFromAnyThread);
// на каждом обновлении:
reload.Apply(time.Now);
AppFrame.WakeAt(reload.NextWake);
```

Наблюдатель работает в своём потоке и только будит цикл; работа делается в `Apply`, когда папка затихла на 0.1 с. Создавайте его только в сборках для разработки: приложение, которое на него не ссылается, его не несёт. Индексы элементов, сохранённые самим приложением, после перестройки устаревают; сгенерированный `E` привязывается снова.

Проблемы, найденные в работе (нет вёрстки, нет хоста, неизвестные типы элементов в вёрстке), идут в `Problems`; вызов возвращает false, и ничего не меняется.

## Управление командами

Приложение, собранное с мостом игры (`-p:NxBridge=true`), отдаёт хосту свои вью: `views.state`, `views.page`,
`views.popup`, `views.back`, `views.error`, команды элементов `ui.*` и `app.restart`. `GameBridge.Target.Views`
(и `Boot`, `Surface`) ставится после постройки вью и снова после перезапуска. См. [host.md](host.md#мост-игры).

## Следить за вью

`Events<AppViewEvent>` сообщает, что появилось или ушло: показана страница, открыт или закрыт попап, показан экран
ошибки или критический (`AppViewAction`, со слотом вью, `-1` для экранов). Модули следят за приложением через него,
а вью о них не знают; так модуль звука играет звуки интерфейса ([audio.md](audio.md)).
