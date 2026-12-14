# Движок из своего проекта

Игра живёт в своей папке, вне репозитория движка. До движка она дотягивается через `sdk/`: два файла MSBuild, которые
настраивают проект приложения так же, как настроены примеры движка, и хост, который собирает и запускает его
инструментами движка.

## Где движок

Проект подключает SDK из своих `Directory.Build.props` и `Directory.Build.targets`:

```xml
<!-- Directory.Build.props -->
<Project>
  <Import Project="engine.local.props" Condition="Exists('engine.local.props')" />
  <PropertyGroup>
    <NexusStudioRoot Condition="'$(NexusStudioRoot)' == ''">$(NEXUS_STUDIO_ROOT)</NexusStudioRoot>
    <NexusStudioMinVersion>0.21.0</NexusStudioMinVersion>
  </PropertyGroup>
  <Import Project="$(NexusStudioRoot)sdk/NexusStudio.props" Condition="Exists('$(NexusStudioRoot)sdk/NexusStudio.props')" />
</Project>

<!-- Directory.Build.targets -->
<Project>
  <Target Name="NxNoEngine" BeforeTargets="Restore;Build" Condition="!Exists('$(NexusStudioRoot)sdk/NexusStudio.targets')">
    <Error Text="Nexus Studio not found: set NEXUS_STUDIO_ROOT or engine.local.props" />
  </Target>
  <Import Project="$(NexusStudioRoot)sdk/NexusStudio.targets" Condition="Exists('$(NexusStudioRoot)sdk/NexusStudio.targets')" />
</Project>
```

`engine.local.props` — свой у каждой машины и вне git: `<NexusStudioRoot>C:\путь\к\Nexus Studio\</NexusStudioRoot>`
в `PropertyGroup`. Без него движок берётся из `-p:NexusStudioRoot=` или переменной среды `NEXUS_STUDIO_ROOT`, которую
хост ставит обслуживаемым проектам. `NexusStudioMinVersion` останавливает сборку с понятным сообщением на старом
движке.

## Что SDK даёт проекту

- .NET 11, NativeAOT (`PublishAot`), `OptimizationPreference=Speed`, инвариантная глобализация, системные ключи ресурсов.
- Приложение (по умолчанию): исполняемый файл на десктопе; на Android — `libmain.so`, которую грузит activity движка,
  после `publish -r linux-bionic-arm64` она пакуется в APK (без Gradle). Ссылается на проекты движка (`AppCore.Native`,
  `AppCore.Ui`, `AppCore`, `AppCore.Views`, а с `NxBridge`/`NxAudio` — `AppCore.Bridge`/`AppCore.Audio`), линкует
  нативное ядро из `build/native/<rid>[-audio]`, генерирует код экранов из `Assets/App/app.json`
  ([app-views.md](app-views.md)) и кладёт файлы приложения.
- Консольная программа (`NxConsole=true`): тесты, прогоны без экрана, инструменты. Без ссылок на движок, без экранов и
  APK; на Android — исполняемый файл для `device.run`.

Свойства проекта (все необязательны):

| Свойство | Что |
| --- | --- |
| `NxConsole` | `true` — консольная программа (выше) |
| `NxAppRoot` | папка с `Assets/App`; по умолчанию — папка проекта |
| `NxAudio`, `NxBridge`, `NxHotReload` | модули: звук ([audio.md](audio.md)), мост игры ([host.md](host.md)), горячая перезагрузка |
| `NxAndroidPackage`, `NxAndroidLabel` | пакет APK (по умолчанию `nexusstudio.<проект>`) и подпись |
| `NxApkOut` | куда класть APK; по умолчанию `bin/apk/<пакет>.apk` |
| `NxInternet` | разрешение INTERNET; с мостом включено по умолчанию |
| `NexusStudioMinVersion` | версия движка, ниже которой проект не собирается |

Файлы приложения — элементы `NxAppFile`: по умолчанию вёрстка, стили, темы, JSON и картинки из `$(NxAppRoot)Assets`
(и звуки с `NxAudio`). Проект со своим списком заменяет умолчание; элементы `NxAppExtra` (`Name` — путь внутри APK)
добавляются в цели, которая идёт перед `NxApk`. Манифест APK — из `sdk/android/AndroidManifest.xml`.

`NxConsole` читают targets, поэтому проект ставит его в своём `.csproj`; всё, что от него зависит (ссылки на движок,
исполняемый файл или библиотека на Android), решается там.

## Хост проекта

Хост движка запускает хост проекта: `nexus project.start <папка>`. Он пишет в проект `.nexus/engine.json` (где движок),
и хост проекта выполняет его `nexus.tasks.json` с инструментами движка (.NET, Android SDK и NDK) и заданным
`NEXUS_STUDIO_ROOT`. Команды те же, что у движка ([host.md](host.md)): `task.run`, `apk.install`, `device.run`,
`logcat`, `game.attach`.

`device.run <exe> [аргументы…] [--with <пути>]` кладёт консольную программу, собранную для Android (и файлы или
папки из `--with`), в `/data/local/tmp/nexus/<имя>` на устройстве, запускает её там и возвращает вывод и код выхода.
