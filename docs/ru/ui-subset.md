# Подмножество UXML и USS для UI-ядра AppCore

Снято 11.12.2026 с пилотного проекта на UI Toolkit: 27 uxml, 21 uss, 6003 строки, 1086 правил, 106 разных свойств.
Это минимальный объём, который UI-ядро должно поддержать первым: экраны, написанные под UI Toolkit, переезжают без переписывания.

## Селекторы

- Класс `.a`, тип `Label`, потомок `.a .b` (298), прямой потомок `.a > .b` (14). `#id` практически не используется.
- Псевдоклассы: `:hover` (55), `:active` (10), `:disabled` (8), `:focus` (4), `:checked` (1), `:root` (1).
- @-правил нет.

## Значения

- Единицы: в основном `px` (1507), плюс `s` для переходов и `deg` для поворота. Проценты редки, но встречаются (`max-width: 90%`), поэтому поддерживаются.
- Функции: `rgb` (378), `rgba` (92), `var` (244), `url` (16).
- Пользовательские переменные: ~35 штук (`--c-*` палитра, `--r-*` радиусы, `--ring-*`, `--star-*`, `--icon-stroke`, `--mobile-nav`).

## Свойства по группам

**Раскладка (flex):** width, height, min/max-width, min/max-height, flex-direction (row 107, column 19), flex-grow, flex-shrink, flex-basis, flex-wrap (wrap), align-items (center, stretch, flex-start, flex-end), align-self, justify-content (center, space-between, flex-start, flex-end), margin и padding (общие и по сторонам), position (absolute 53, relative 1), left/top/right/bottom, display (none, flex), overflow (hidden).

**Фон и рамка:** background-color, border-color и border-width (общие и по сторонам), border-radius (общий и top-left/top-right), opacity, background-image (url), background-size, background-position-x/y, background-repeat, -unity-background-scale-mode (scale-and-crop, scale-to-fit), -unity-background-image-tint-color, 9-slice: -unity-slice-left/right/top/bottom.

**Текст:** color, font-size, -unity-font-style (bold, italic, normal), -unity-text-align (middle-left, middle-center, middle-right), white-space (normal, nowrap), text-overflow (ellipsis), -unity-text-outline-width/color, text-shadow (1 раз).

**Трансформы:** scale, translate, rotate, transform-origin.

**Переходы:** transition-property, transition-duration, transition-timing-function.

## Элементы UXML

| Элемент | Кол-во |
| --- | --- |
| VisualElement | 260 |
| Label | 120 |
| Button | 105 |
| ScrollView | 23 |
| TextField | 12 (в т.ч. password, max-length) |
| Toggle | 9 |
| IntegerField / FloatField | 5 / 2 |
| SliderInt | 1 |
| Template / Instance | 2 / 2 |
| Style (подключение uss) | 109 |
| ac:FullLayer / ac:SafeLayer / ac:FragmentHost | 24 / 24 / 2 |
| пользовательские элементы проекта (иконка, портрет, полоса прогресса) | 53 |

Атрибуты: class, name, text, picking-mode, src, style (inline, 3 раза), label, value, max-length, password, low-value/high-value, mode, horizontal/vertical-scroller-visibility, touch-scroll-type, mouse-wheel-scroll-size, template, host-id, icon.

## Выводы для UI-ядра

- Раскладка — flexbox и абсолютное позиционирование, в пикселях и изредка в процентах; grid нет. Движок следует Yoga — раскладке UI Toolkit.
- Каскад: классы, теги, потомки, пять псевдоклассов, переменные. Специфичность и наследование цвета и шрифта обязательны.
- Отрисовка: прямоугольники со скруглением и рамками по сторонам, картинки с режимами масштаба и 9-slice, текст с обводкой и многоточием.
- Анимация: переходы по свойствам и трансформы.
- Контролы: кнопка, поле ввода (с паролем), переключатель, числовые поля, слайдер, прокрутка с тачем и колесом.
- Пользовательские элементы проектов подключаются через тот же механизм, что и встроенные: ядро должно давать API для своих элементов.

Как система стилей реализует это подмножество: [ui-styles.md](ui-styles.md).
