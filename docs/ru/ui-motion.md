# Анимации

`UiMotion` (`src/AppCore.Ui/Motion`) меняет значения во времени — сдвиг, масштаб, поворот или прозрачность элемента
либо любое значение в коде приложения — то, что в Unity-проекте делает LitMotion. Одна таблица структур на процесс:
создание, ход и завершение анимаций не выделяют память, когда таблица уже выросла. Цикл приложения двигает анимации
после обновления приложения и до стилей и отрисовки, рисует кадры, пока хоть одна идёт, и ничего не делает, когда их нет.

```csharp
UiMotionHandle move = UiMotion.Create(new Vector2(0, -70), Vector2.Zero, 0.4f)
    .WithEase(UiEase.OutBounce).WithClock(tableClock).BindToTranslate(tree, piece);
UiMotion.Create(0f, 1f, 0.15f).WithDelay(0.3f).BindToOpacity(tree, mark);
UiMotion.Shake(Vector2.Zero, new Vector2(6, 2), 0.3f).BindToTranslate(tree, piece);
UiMotion.Punch(Vector2.One, new Vector2(0.6f, 0.6f), 0.3f).BindToScale(tree, chip);
UiMotion.Create(1f, 1.12f, 0.6f).WithEase(UiEase.InOutSine).WithLoops(-1, UiLoop.Yoyo).BindToScale(tree, token);
UiMotion.Create(scale, target, 0.25f).WithEase(UiEase.OutCubic).Bind(viewport, ZoomKey);  // IUiMotionListener
UiMotion.Create(0f, 1f, 2f).WithOnComplete(hider).Run();                                   // таймер
if (move.IsActive) move.Cancel();   // или Complete(): сразу в конец
```

- **Построение**: `Create(from, to, seconds)` для float или `Vector2`; `Punch` (затухающее колебание вокруг начала) и
  `Shake` (затухающие случайные смещения). `WithEase`, `WithDelay`, `WithLoops(count, Restart | Yoyo)` (-1 — пока не
  отменят), `WithClock`, `WithOnComplete(listener, key)`.
- **Цели**: `BindToTranslate` / `BindToScale` (x, y), `BindToRotate` / `BindToOpacity` (x) пишут через закрепления
  элемента (ниже); `Bind(listener, key)` отдаёт каждое значение `IUiMotionListener` — один объект ведёт много анимаций,
  различая их по ключу; `Run()` — без цели.
- **Кривые**: Linear, In/Out/InOut для Quad, Cubic, Sine, Back, Bounce; In/Out Elastic.
- **Часы**: `UiMotion.NewClock()`, `SetClockSpeed`, `SetClockPaused` — анимации одних часов вместе ускоряются,
  замедляются или стоят (скорость анимаций стола); часы 0 — реальное время.
- Анимация, чей элемент уничтожен, заканчивается; `UiMotion.CancelAll()` вызывается при перезапуске приложения.
  У приостановленного приложения анимации ждут.

## Закрепления

Числовой стиль кода элемента для свойств, что меняются каждый кадр, — `style.translate`, `style.scale`,
`style.rotate` и `style.opacity` из UI Toolkit: `t.SetTranslate(e, x, y)`, `SetScale`, `SetRotate`, `SetOpacity`.
Закреплённое значение идёт прямо в вычисленный стиль — без текста USS, без пересчёта стилей и раскладки — и держится
поверх таблиц стилей до `t.Unpin(e, UiPin.Translate | …)`.

`t.SetBackgroundImage(e, path)` так же закрепляет фоновую картинку (`style.backgroundImage` из кода): путь в проекте или
имя, данное `AppImages.Add` (содержимое не из файлов приложения, например арт пака); `null` закрепляет отсутствие
картинки; повторная установка того же пути ничего не делает.
