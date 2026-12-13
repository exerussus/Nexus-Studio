# Сборка

Сначала запустите [setup](setup.md): он ставит всё перечисленное ниже в папку пользователя.

## Состав

| Часть | Путь | Чем собирается |
| --- | --- | --- |
| Нативное ядро `nx_core` (SDL3 + sokol_gfx) | `native/` | пресеты CMake |
| C#-привязки | `src/AppCore.Native/` | .NET 11 |
| Прототип | `samples/Prototype/` | .NET 11, NativeAOT |
| Галерея UI | `samples/UiGallery/` | .NET 11, NativeAOT |
| Упаковщик APK | `tools/ApkBuild/` | .NET 11 |
| Инструмент UI-ассетов `nexus-ui` (check, pack, kern) | `tools/UiTool/` | .NET 11, NativeAOT |
| Снимки UI `nexus-uishot` (Windows) | `tools/UiShot/` | .NET 11, NativeAOT |

SDL и sokol CMake скачивает в закреплённых версиях в `build/native/<пресет>/_deps`. Шейдеры из `native/shaders/*.glsl` компилирует sokol-shdc во время сборки. Сборка CMake пишет `build/native/<пресет>/nx_link.props` — из него сборка .NET узнаёт, что линковать.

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

## Шрифты

Атлас шрифта прототипа генерирует msdf-atlas-gen (задача `font.atlas`), затем `nexus-ui kern` добавляет в его JSON кернинг шрифта из GPOS (задача `font.kern`). См. [ui-rendering.md](ui-rendering.md#шрифты).

## Сравнение с UI Toolkit

`nexus-uishot` (собирает задача `uishot.win`) рисует экраны из папки проекта вне окна и пишет прямоугольник и стиль каждого элемента в JSON; `uishot.ref` запускает его с локальным файлом аргументов `artifacts/uishot/ref.rsp`. См. [ui-rendering.md](ui-rendering.md#совпадение-с-ui-toolkit).
