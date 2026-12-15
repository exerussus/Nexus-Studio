# Сборка

Сначала запустите [setup](setup.md): он ставит всё перечисленное ниже в папку пользователя.

## Состав

| Часть | Путь | Чем собирается |
| --- | --- | --- |
| Нативное ядро `nx_core` (SDL3 + sokol_gfx) | `native/` | пресеты CMake |
| C#-привязки | `src/AppCore.Native/` | .NET 11 |
| Прототип | `samples/Prototype/` | .NET 11, NativeAOT |
| Галерея UI | `samples/UiGallery/` | .NET 11, NativeAOT |
| Демо приложения (страницы, попапы, сгенерированный код) | `samples/AppDemo/` | .NET 11, NativeAOT |
| Упаковщик APK | `tools/ApkBuild/` | .NET 11 |
| Инструмент UI-ассетов `nexus-ui` (check, pack, pack-app, kern, gen) | `tools/UiTool/` | .NET 11, NativeAOT |
| Снимки UI `nexus-uishot` (Windows) | `tools/UiShot/` | .NET 11, NativeAOT |
| Команды (реестр, пакеты) | `src/AppCore.Commands/` | .NET 11 |
| Мост игры | `src/AppCore.Bridge/` | .NET 11 |
| Хост проекта `nexus` | `src/Host/` | .NET 11, NativeAOT |
| Модуль звука | `src/AppCore.Audio/`, `native/src/nx_audio.c` | .NET 11; вариант ядра |
| SDK проектов приложений | `sdk/` | props/targets MSBuild |

SDL и sokol CMake скачивает в закреплённых версиях в `build/native/<пресет>/_deps`. Ядро собирает SDL только с видео и событиями. Модуль со своей нативной частью — это вариант ядра со своим пресетом: `win-x64-audio` и `android-arm64-audio` (`NX_AUDIO=ON`: звук SDL, `nx_audio.c`, stb_vorbis) собираются в `build/native/<rid>-audio`; приложение с `-p:NxAudio=true` линкует его (задачи `native.win.audio`, `native.android.audio`). Шейдеры из `native/shaders/*.glsl` компилирует sokol-shdc во время сборки. Сборка CMake пишет `build/native/<пресет>/nx_link.props` — из него сборка .NET узнаёт, что линковать. К sokol применяется `native/patches/sokol-formats.patch` (BC1 sRGB, ASTC 5x5, 6x6 и 8x8: форматы шага импорта текстур; ASTC находится по нативному имени расширения GLES). Патч накладывается на закреплённые исходники при скачивании и заново всякий раз, когда он меняется.

У шага импорта текстур в сборке приложений своя нативная половина — библиотека хоста: `cmake --workflow --preset texenc-win-x64` (или `texenc-linux-x64`) в `native/texenc`, в `build/texenc/<хост>` (задача `native.texenc`); см. [textures.md](textures.md).

## Windows

```
cd native
cmake --workflow --preset win-x64
cd ..
dotnet publish samples/Prototype/Prototype.csproj -c Release -r win-x64 -o artifacts/prototype/win-x64
```

Результат — один исполняемый файл (D3D11, ядро и SDL слинкованы внутрь) и атлас шрифта в `assets/`.

## Android

```
cd native
cmake --workflow --preset android-arm64
cd ..
dotnet publish samples/Prototype/Prototype.csproj -c Release -r linux-bionic-arm64
```

Публикация собирает `libmain.so` (NativeAOT; обычно он не компилирует под другую ОС, а NDK даёт для этого линкер и системные библиотеки) и затем упаковывает `artifacts/prototype/nexus-prototype.apk` через `tools/ApkBuild`: Java-активность SDL, `libSDL3.so`, `libmain.so` и ресурсы, подписанные локальным отладочным ключом (`%LOCALAPPDATA%\NexusStudio\debug.keystore`, создаётся при первой сборке). Gradle не участвует. APK запускает `nexusstudio.app.NxActivity` (`native/android/java`) — активити SDL с выключенным акселерометром, который SDL иначе держит включённым только ради сообщений о повороте устройства.

## Замеры

С `NX_FRAMES=<n>` прототип печатает цифры и выходит; `NX_VSYNC=0` выключает vsync, `NX_CAPTURE=<file.bmp>` сохраняет последний кадр (Windows). В отчёте: время инициализации, время до первого кадра, среднее и p99 время кадра, байты, выделенные после прогрева (ожидается 0).

Галерея UI (`samples/UiGallery`) собирается так же (`gallery.win`, `gallery.android`) и понимает те же переменные `NX_*`, а также `NX_HOVER=x,y` (позиция указателя в пикселях, для снимков стилей наведения); дополнительно выводит время на стили, раскладку и список отрисовки. См. [ui-rendering.md](ui-rendering.md).

Галерея также понимает `NX_SCROLL=y` (прокрутка страницы в единицах раскладки) и `NX_TYPE=text` (текст, набранный в поле) для снимков по сценарию (`gallery.input`). Ввод и контролы: [ui-input.md](ui-input.md).

Режим предпросмотра показывает вместо галереи один экран другого проекта, чтобы посмотреть и замерить его на устройстве. Подготовьте папку с деревом `Assets/` проекта (UXML, USS, TSS, картинки) и `preview.rsp` с аргументами `nexus-uishot`, по одному на строку (`--theme`, `--ref-width`, `--element`, `--layer`, `--safe-layer`, `name=Assets/screen.uxml`; показывается первый экран, `NX_PREVIEW_SCREEN=name` выбирает другой). С `--bench` галерея проводит замер по сценарию и пишет в лог строку `NXBENCH` на каждую фазу (60 кадров в секунду, кадр в секунду, простой). На Windows запустите галерею с `NX_PREVIEW=<папка>` (задача `preview.measure` берёт `artifacts/preview`); для Android публикуйте с `-p:NxPreview=<папка>` (относительно `samples/UiGallery`), получится `artifacts/uigallery/nexus-uigallery-preview.apk` (задача `preview.android`).

## Демо приложения

`samples/AppDemo` — приложение из страниц, попапа, фрагмента и экрана загрузки ([app-views.md](app-views.md)); код его вью генерируется из `Assets/App/app.json` и вёрстки на каждой сборке (`src/AppCore.Views/build/AppViews.targets`). Задачи: `appdemo.win`, `appdemo.android`.

Публикация кладёт скомпилированный UI (`app.uipack`, его делает `nexus-ui pack-app`) вместо текста `.uxml`/`.uss`/`.tss`; `-p:NxAppPack=false` — текст. Демо загружается под экраном загрузки (`NX_BOOT_FAIL=1` роняет загрузку: критический экран, задача `appdemo.critical`), в нём сигнальные кнопки и экран ошибки, а из попапа настроек — перезапуск в том же процессе; после перезапуска оно пишет, осталось ли что-то лишнее.

Сценарий (flow) проходит по экранам и замеряет их: шаг на строку — `wait <с>`, `page <id> [screen]`, `popup <id>`, `back`, `error <текст>`, `restart`, `repeat <n>`, `shot <file.bmp>` (Windows), `dump`, `quit` (см. `samples/AppDemo/Flow.cs`). Каждый шаг пишет строку `NXAPP`: самое долгое обновление (где строятся и переключаются вью), кадры, время стадий UI и выделенные байты. На Windows `NX_FLOW=<файл>` задаёт сценарий (`appdemo.tour` гоняет `samples/AppDemo/flows/tour.txt` и сохраняет снимки); на Android он упаковывается в APK через `-p:NxFlow=<файл>` (`appdemo.android.measure`). `NX_SECONDS=<с>` — выход через это время.

Так же можно гонять экраны другого проекта: папка с его деревом `Assets/` (с `Assets/App/app.json`), `app.rsp` (`--theme`, `--ref-width`, `--element`, `--layer`, `--safe-layer`, `--host-type`, по одному на строку) и `flow.txt`. На Windows — `NX_APP=<папка>` (задача `appdemo.external.win` берёт `artifacts/appgate`); для Android `-p:NxApp=<папка>` собирает `artifacts/appdemo/nexus-appdemo-external.apk` (`appdemo.external`).

С `-p:NxBridge=true` демо несёт мост игры: задачи `appdemo.win.bridge` (`artifacts/appdemo/win-x64-bridge`) и `appdemo.android.bridge` (`nexus-appdemo-bridge.apk`). Тогда хост управляет им командами ([host.md](host.md)); `gate.cli` и `gate.cli.android` гоняют пакеты гейта.

С `-p:NxAudio=true` в демо есть звук ([audio.md](audio.md)): `appdemo.win.audio` (с мостом, `artifacts/appdemo/win-x64-audio`), `appdemo.android.audio` (`nexus-appdemo-audio.apk`), `appdemo.android.audio.bridge`; пакеты `samples/AppDemo/flows/audio.batch.json` и `audio.android.batch.json` проверяют его через хост. Звуки демо синтезирует `make-sounds.py`.

Горячая перезагрузка: `appdemo.win.dev` собирает с `-p:NxHotReload=true`; запущенное с `NX_HOTRELOAD=samples/AppDemo`, демо читает экраны из исходников и показывает сохранённые правки на ходу (`appdemo.reload`).

## Хост

`host.win` публикует `artifacts/host/nexus.exe`; `host.start` запускает его для проекта, `host.stop` останавливает. Что он отдаёт и как его звать: [host.md](host.md).

## Свой проект

Примеры — проекты приложений на `sdk/NexusStudio.props` и `sdk/NexusStudio.targets`; игра в своей папке подключает те же два файла, а `project.start` даёт ей хост с инструментами движка. Подробно: [sdk.md](sdk.md).

## Шрифты

Атлас шрифта прототипа генерирует msdf-atlas-gen (задача `font.atlas`), затем `nexus-ui kern` добавляет в его JSON кернинг шрифта из GPOS (задача `font.kern`). См. [ui-rendering.md](ui-rendering.md#шрифты).

## Сравнение с UI Toolkit

`nexus-uishot` (собирает задача `uishot.win`) рисует экраны из папки проекта вне окна и пишет прямоугольник и стиль каждого элемента в JSON; `uishot.ref` запускает его с локальным файлом аргументов `artifacts/uishot/ref.rsp`. См. [ui-rendering.md](ui-rendering.md#совпадение-с-ui-toolkit).
