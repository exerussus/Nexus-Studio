# Документы UI (UXML)

UI-ядро загружает UXML — документы вёрстки UI Toolkit в Unity. Документ один раз компилируется в таблицу (`UxmlAsset`); клонирование в дерево элементов читает эту таблицу, поэтому экраны открываются без разбора текста. Стили описаны в [ui-styles.md](ui-styles.md).

## Использование

```csharp
var assets = new UiAssets(new DirectoryAssetSource(projectFolder)); // при разработке
var registry = UiElementRegistry.CreateDefault();
registry.Register("Game.Ui.Gauge", MyGauge.Create);                // свой элемент проекта

UxmlAsset menu = assets.LoadUxml("Assets/Ui/Menu.uxml")!;
foreach (UssDiagnostic d in menu.Diagnostics) Console.WriteLine(d);

var warnings = new List<string>();
Uxml.CloneTree(tree, root, menu, assets, registry, warnings);
int play = tree.FindByName(root, "play");
UiStyle.Update(tree, root);
```

`CloneTree` работает как в UI Toolkit: элементы верхнего уровня документа становятся детьми цели, а его `<Style>` верхнего уровня подключаются к цели.

## Что может быть в документе

- **Элементы** по типу: `VisualElement`, `Label`, `Button`, `TextElement`, `Image`, `TemplateContainer` и контролы `TextField`, `IntegerField`, `FloatField`, `Toggle`, `Slider`, `SliderInt`, `ScrollView`. Встроенные элементы получают те же классы, что в UI Toolkit (`unity-button`, `unity-label`...). Контролы создаются с корнем и классами; внутренние части (поле ввода, подпись, полосы прокрутки) появятся на шаге контролов.
- **Атрибуты**, которые читает движок: `name`, `class`, `style` (инлайн-стиль), `picking-mode`, `text`. Остальные атрибуты сохраняются для фабрики элемента.
- **`<Style src="...">`** на верхнем уровне или внутри элемента: лист действует на этот элемент и всё под ним.
- **`<Template name="..." src="..."/>`** и **`<Instance template="..."/>`**: экземпляр — `TemplateContainer` с копией шаблона внутри; его `class`, `name`, `style` и `picking-mode` относятся к контейнеру.
- Комментарии XML, сущности (`&amp;`, `&#x41;`...), объявление XML.

`src` принимает формы, которые пишет UI Toolkit: `project://database/Assets/...?...#...`, `/Assets/...` или путь относительно документа. `unity-theme://default` — встроенная тема.

## Построение кодом

Экраны, которых нет в вёрстке, строит код через `UiBuild`, как это делает код UI Toolkit: `Box`, `Label`, `Button`,
`ScrollView(…, out content)`, `TextField`, `Toggle` создают элемент с классами под родителем; `Find` / `FindAll` /
`FindType` ищут по классу или типу (включая сам корень), `Clear` очищает элемент, `Add` переносит элемент внутрь (в
содержимое прокрутки). Стили применяются так же, как к элементам из вёрстки.

`element.style` из UI Toolkit — это стиль кода: `t.SetStyle(e, "width", "120px")` или `t.SetCodeStyle(e, css)` (список
объявлений целиком), прочитать — `CodeStyleOf`. Он идёт после встроенного стиля вёрстки, как в UI Toolkit, и одинаковый
текст компилируется один раз. `t.SetShown(e, shown)` — это `style.display`: показывает или скрывает элемент, что бы ни
говорили его классы. `UiControls.SetFieldLabel(t, field, text)` добавляет, меняет или убирает подпись поля.

## Свои элементы проекта

Свой элемент регистрируется под полным именем типа — пространство имён из `xmlns` плюс имя элемента (`xmlns:my="Game.Ui"` и `<my:Gauge>` дают `Game.Ui.Gauge`). Фабрика создаёт элемент и сообщает, куда идут дети:

```csharp
static void Create(UiTree t, in UxmlElementInfo info, out int element, out int content)
{
    element = content = t.Create();
    t.AddClass(element, "gauge");
    float value = info.GetFloat("value");
    // ...
}
```

Незарегистрированный тип создаётся обычным элементом с этим именем типа (селекторы по типу продолжают работать) и один раз попадает в предупреждения.

Чтобы разложить экраны чужого кода без его контролов, регистрируйте заглушки: `registry.RegisterStandIn("Game.Ui.Icon=icon")` создаёт обычный элемент с классом `icon` и выключенным попаданием; `"Game.Ui.Portrait=portrait/portrait__letter"` ещё и добавляет пустую дочернюю надпись с классом `portrait__letter`. `UiElementRegistry.StandIn(classes, labelClass)` возвращает ту же фабрику.

## Пакеты

Сборка везёт пакет вместо текстовых файлов: скомпилированные листы и документы в одном бинарном файле. Чтение пакета копирует таблицы и сопоставляет имена; ничего не разбирается.

```csharp
using (var f = File.Create("ui.uipack")) UiPack.Write(f, assets.Sheets, assets.Documents);
var shipped = new UiAssets();             // без источника: всё берётся из пакета
using (var f = File.OpenRead("ui.uipack")) UiPack.Read(f, shipped);
```

Для проекта это делает утилита `nexus-ui` (`tools/UiTool`):

```
nexus-ui check <project> [--verbose]          скомпилировать все .uxml, .uss и .tss в Assets, показать проблемы
nexus-ui pack <project> <out> [entry.uxml...]  скомпилировать точки входа и всё, что они используют (всё, если не указаны), в пакет
```

Код выхода 0 — ошибок нет, 1 — ошибки в ассетах, 2 — неверные аргументы.

## Ограничения

- `<AttributeOverrides>` попадает в диагностику и игнорируется.
- Привязка данных и выражения `{...}` новых версий UI Toolkit не поддерживаются.
