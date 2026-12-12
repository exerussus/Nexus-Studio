# Стили UI (USS)

UI-ядро читает USS — язык стилей UI Toolkit в Unity, — поэтому экраны, написанные под UI Toolkit, сохраняют свои таблицы стилей. Здесь описано, что поддерживает система стилей и как она вычисляет стили. Поддерживаемое подмножество снято с реальных проектов: см. [ui-subset.md](ui-subset.md).

## Использование

```csharp
UiStyleSheet sheet = UssParser.Parse(File.ReadAllText("Menu.uss"), "Menu.uss");
foreach (UssDiagnostic d in sheet.Diagnostics)
    Console.WriteLine(d);            // 12:5: warning: unknown property 'colour'

var tree = new UiTree();
int root = tree.Create();
tree.AddStyleSheet(root, sheet);     // действует на root и всё под ним
int button = tree.Create();
tree.AppendChild(root, button);
tree.SetTypeName(button, "Button");
tree.AddClass(button, "menu-button");

UiStyle.Update(tree, root);          // пересчитывает только изменившееся
UiLayout.Run(tree, root, width, height, pixelScale);
```

С масштабом пикселей раскладка привязывается к пиксельной сетке устройства, как в UI Toolkit (см. [ui-rendering.md](ui-rendering.md#совпадение-с-ui-toolkit)); `UiTree.PixelAlignLengths = false` оставляет длины без округления.

Лист разбирается один раз в компактную форму: имена становятся числами, значения без `var()` разбираются заранее, шорткаты разворачиваются. Во время работы система стилей сравнивает числа и копирует значения.

## Селекторы

| Форма | Пример |
| --- | --- |
| тип | `Label`, `Button` (точное имя типа) |
| класс | `.title`, `.a.b` |
| имя | `#login` |
| любой | `*` |
| потомок | `.panel .title` |
| прямой потомок | `.panel > .title` |
| псевдоклассы | `:hover`, `:active`, `:inactive`, `:focus`, `:checked`, `:selected` (то же, что `:checked`), `:disabled`, `:enabled`, `:root` |

`:root` — элемент, к которому подключён лист, как в UI Toolkit. Селекторов по атрибутам, `+` и `~` в USS нет: правило с ними пропускается с диагностикой.

## Порядок каскада

От слабого к сильному, как в UI Toolkit:

1. Ярус листа: встроенные, потом тема, потом обычные листы (`UiStyleSheet.Tier`).
2. Специфичность: `#имя`, потом классы и псевдоклассы, потом типы.
3. Место листа в иерархии: лист, подключённый ближе к элементу, сильнее; из листов на одном элементе сильнее добавленный позже; импортированный лист слабее импортирующего.
4. Порядок правил в файле.
5. Инлайн-стиль (`UssParser.ParseInline`, `UiTree.SetInlineStyle`).

`!important` в USS нет: он попадает в диагностику и игнорируется.

## Наследование и начальные значения

Наследуются: `color`, `font-size`, `-unity-font`, `-unity-font-definition`, `-unity-font-style`, `-unity-text-align`, `white-space`, `visibility`, `letter-spacing`, `word-spacing`, `-unity-paragraph-spacing`, `-unity-text-outline-color`, `-unity-text-outline-width`, `text-shadow`. Остальное начинается с начального значения UI Toolkit (например, `color: black`, `font-size: 14px`, `flex-shrink: 1`, `align-items: stretch`, фон растянут на всю площадь). `initial` возвращает свойству это значение.

## Переменные

```css
:root { --c-text: rgb(249, 235, 205); --r-card: 9px; }
.sheet { --c-text: rgb(46, 37, 26); }          /* светлая палитра внутри .sheet */
.label { color: var(--c-text); border-radius: var(--r-card); width: var(--w, 120px); }
```

Пользовательские свойства наследуются и переопределяются в любом правиле. `var()` работает в любом значении, в шорткатах и в других переменных, принимает запасное значение. Объявление, где `var()` не разрешился, отбрасывается. Свои элементы читают переменные через `UiStyle.TryGetFloat`, `UiStyle.TryGetColor` или `UiStyle.GetCustomProperty`.

## Свойства

**Раскладка:** `display`, `position`, `left`, `top`, `right`, `bottom`, `width`, `height`, `min-width`, `min-height`, `max-width`, `max-height`, `flex` (шорткат), `flex-direction`, `flex-wrap`, `flex-grow`, `flex-shrink`, `flex-basis`, `align-items`, `align-self`, `align-content`, `justify-content`, `margin`, `padding`, `border-width` (и по сторонам), `overflow`.

**Блок:** `background-color`, `background-image`, `background-position` (и `-x`, `-y`), `background-repeat`, `background-size`, `-unity-background-scale-mode`, `-unity-background-image-tint-color`, `border-color` (и по сторонам), `border-radius` (и по углам), `opacity`, `-unity-slice-left`, `-unity-slice-top`, `-unity-slice-right`, `-unity-slice-bottom`, `-unity-slice-scale`, `-unity-slice-type`, `-unity-overflow-clip-box`.

**Текст:** `color`, `font-size`, `-unity-font`, `-unity-font-definition`, `-unity-font-style`, `-unity-text-align`, `white-space`, `text-overflow`, `-unity-text-overflow-position`, `letter-spacing`, `word-spacing`, `-unity-paragraph-spacing`, `-unity-text-outline` (и `-color`, `-width`), `text-shadow`, `visibility`.

**Трансформы и переходы:** `translate`, `scale`, `rotate`, `transform-origin`, `transition` (и `-property`, `-duration`, `-delay`, `-timing-function`).

**Значения:** px (число без единиц считается px), `%`, `auto`, `none`; `s`, `ms`; `deg`, `rad`, `grad`, `turn`; цвета `#rgb`, `#rgba`, `#rrggbb`, `#rrggbbaa`, `rgb()`, `rgba()` и имена цветов CSS; `url()` и `resource()`.

Известны, но пока не поддержаны (предупреждение): `aspect-ratio`, `cursor`, `filter`, `box-shadow`, `z-index`, отступы между элементами и сетка, анимации, `-unity-material`, `-unity-text-auto-size` и несколько свойств только для редактора Unity.

## Ограничения

- Не больше четырёх записей в списках переходов на элемент.
- Цели `@import` разрешает `UiAssets` (см. [ui-uxml.md](ui-uxml.md)); лист, разобранный сам по себе, только перечисляет их в `UiStyleSheet.Imports`.
- Стили из кода поверх USS (`style.width = …` в UI Toolkit) и внешний вид встроенных контролов по умолчанию появятся вместе с контролами.

## Обновление

`UiStyle.Update` пересчитывает только грязные элементы. Смена классов, псевдосостояний, типа, имени, листов или родителя помечает элемент и его поддерево. Элемент, у которого изменились наследуемые значения или переменные, передаёт изменение детям. Изменение свойства раскладки сбрасывает раскладку до корня; изменение отрисовки помечает `UiTree.VisualDirty`. Пересчёт стилей не выделяет память.

## Переходы

USS `transition-property`, `transition-duration`, `transition-delay`, `transition-timing-function` и сокращение `transition` работают как в UI Toolkit: когда пересчёт стиля (псевдосостояние, класс, лист) меняет перечисленное свойство показанного элемента, значение плавно идёт от того, что на экране, к новому, а не перескакивает.

- Анимируются: цвета (фон, текст, рамки, тонировка, обводка), `opacity`, `translate`, `scale`, `rotate`, `transform-origin`, размеры и позиции (`width`, `height`, min/max, `left`/`top`/`right`/`bottom`, `flex-grow`/`flex-shrink`/`flex-basis`), `margin`, `padding`, ширина рамок и радиусы, `font-size`, интервалы между буквами, словами и абзацами. Сокращения в `transition-property` (`margin`, `border-color`, `border-radius`...) охватывают свои свойства; `all` — все.
- Остальные свойства переключаются сразу, как и смена единиц (`px` и `%`, `auto`), — как в UI Toolkit. Нет перехода при первом стиле элемента и пока он `display: none`.
- Новая цель посреди перехода — движение от текущего значения; возврат туда, откуда переход начался, укорачивается на пройденную часть (правило разворота CSS).
- Свойства раскладки на каждом шаге перекладывают дерево, остальные только перерисовываются. Наследуемое свойство (цвет, размер шрифта) передаётся детям, которые его наследуют.
- Все 23 функции сглаживания UI Toolkit: `ease`, `ease-in`, `ease-out`, `ease-in-out`, `linear` и семейства `sine`, `cubic`, `circ`, `elastic`, `back`, `bounce`.
- Кадры рисуются, только пока идут переходы; потом цикл снова спит. События `UiTransitionStart`, `UiTransitionEnd`, `UiTransitionCancel` (пишутся, только если их читают). Хост задаёт `UiTree.Time` и вызывает `UiTransitions.Update` после стилей (`UiSurface` делает это сам).
