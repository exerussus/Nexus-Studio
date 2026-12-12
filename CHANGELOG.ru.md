# Changelog

Все заметные изменения движка. Версии — `major.minor.patch`: minor — новый функционал, patch — исправления.
English version: [CHANGELOG.md](CHANGELOG.md).

## [0.3.0] — 2026-12-12

### Добавлено
- Нативное ядро `nx_core` (`native/`): SDL3 3.4.22 — окно, ввод и IME, sokol_gfx — отрисовка (D3D11 на Windows, GLES3 на Android). Сборка через пресеты CMake: `cmake --workflow --preset win-x64` / `android-arm64`.
- Шейдеры пишутся один раз и компилируются sokol-shdc в HLSL и GLSL ES: инстансные UI-квады (скруглённые прямоугольники, MSDF-глифы) и освещённый меш.
- `src/AppCore.Native`: C#-привязки ядра (`LibraryImport`, блиттабельные структуры, буфер команд кадра); линкуются статически, каждый вызов прямой.
- `samples/Prototype`: кнопка, MSDF-текст латиницей и кириллицей (Noto Sans, OFL), поле ввода с IME, вращающийся освещённый куб, время кадра и аллокации в кадре на экране. Режим замеров через `NX_FRAMES`, `NX_VSYNC`, `NX_CAPTURE`.
- Сборка под Android с Windows: NativeAOT `libmain.so` (linux-bionic-arm64), слинкованный NDK, и `tools/ApkBuild` — упаковщик APK на инструментах SDK (javac, d8, aapt2, zipalign, apksigner), без Gradle.
- Setup ставит CMake 4.5, Ninja 1.13, sokol-shdc и (по желанию) msdf-atlas-gen, закреплённые по sha256.
- Руководство по сборке (`docs/en/building.md`, `docs/ru/building.md`).

### Изменено
- Платформы `engine` в setup больше нет: инструменты нативного ядра приходят вместе с Windows, Android и Web.

## [0.2.0] — 2026-12-11

### Добавлено
- Установка окружения: `toolchain.json` описывает, что нужно каждой платформе; `setup install` скачивает и ставит недостающее в папку пользователя, без прав администратора.
- Самостоятельный установщик `nexus-setup` (NativeAOT, около 6 МБ): консольный мастер с выбором платформ, экранами лицензий (лицензия Android SDK показывается целиком и требует согласия), планом и прогрессом. Работает без установленного .NET и ставит .NET сам.
- Скрипты запуска `setup.ps1`, `setup.sh`, `setup.cmd` для работы в репозитории.
- Загрузки с продолжением после обрыва и проверкой контрольных сумм (sha256/sha512).
- `.nexus/toolchain.props` (подключается в `Directory.Build.props`) и `.nexus/toolchain.env.json`, их пишет setup.
- Сборка установщика для Windows, Linux и macOS в CI с публикацией в релизах.
- Руководство по установке (`docs/en/setup.md`, `docs/ru/setup.md`).

## [0.1.0] — 2026-12-11

### Добавлено
- Каркас репозитория: структура папок, README на английском и русском, лицензия MIT.
- Общие настройки сборки (`Directory.Build.props`): .NET 11, предупреждения как ошибки, совместимость с AOT и тримминг.
- Спецификация подмножества UXML и USS для UI-ядра (`docs/en/ui-subset.md`, `docs/ru/ui-subset.md`).
