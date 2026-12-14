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

- .NET 11, NativeAOT (`PublishAot`), `OptimizationPreference=Speed`, инвариантная глобализация, системные ключи ресурсов,
  разрешён unsafe-код (код экранов и хуки раннера — указатели на функции).
- Приложение (по умолчанию): исполняемый файл на десктопе; на Android — `libmain.so`, которую грузит activity движка,
  после `publish -r linux-bionic-arm64` она пакуется в APK (без Gradle). Ссылается на проекты движка (`AppCore.Native`,
  `AppCore.Ui`, `AppCore`, `AppCore.Views`, `AppCore.App` ([app-runner.md](app-runner.md)), а с `NxBridge`/`NxAudio` —
  `AppCore.Bridge`/`AppCore.Audio`), линкует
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
| `NxAppFiles` | `referenced` (по умолчанию) или `all`: какие файлы поставлять (ниже) |
| `NxFontCharset` | символы атласов шрифтов; по умолчанию `sdk/fonts/charset.txt` |
| `NxTextures`, `NxTexturePlatform`, `NxTexEncLib` | шаг импорта текстур: включён (`true`, по умолчанию), его платформа (из идентификатора среды), его нативная библиотека ([textures.md](textures.md)) |
| `NexusStudioMinVersion` | версия движка, ниже которой проект не собирается |

## Файлы приложения

С `NxAppFiles=referenced` (по умолчанию) приложение поставляет то, чем пользуется: `nexus-ui files <проект> <список>`
идёт от `app.json` — вёрстка его вью и скринов, стили и темы, до которых она дотягивается (`ui.theme` из `app.json`
или все `.tss`), картинки из их `url()`, а с `NxAudio` — `sounds.json` и его клипы — и останавливает сборку на
отсутствующем файле. `NxAppFiles=all` вместо этого кладёт всю вёрстку, стили, темы, JSON и картинки из
`$(NxAppRoot)Assets` (и звуки с `NxAudio`).

Элементы `NxAppFile` добавляют файлы, которые код грузит сам (любой путь под `$(NxAppRoot)`; с `all` проект со своим
списком заменяет набор по умолчанию). Элементы `NxAppExtra` (`Name` — путь внутри APK) добавляются в цели, которая идёт
перед `NxApk`. Всё поставляемое сохраняет путь под `$(NxAppRoot)`: рядом с исполняемым файлом на десктопе, ассетом APK
на Android. Картинки из `Assets` по пути проходят шаг импорта текстур: уменьшаются, получают мипмапы, домножаются на
альфу и сжимаются для платформы по правилам из `Assets/App/textures.json` ([textures.md](textures.md)). Манифест APK — из `sdk/android/AndroidManifest.xml`; библиотека приложения публикуется как
`lib<сборка>.so` и попадает в APK как `libmain.so`.

## Шрифты

Шрифты, на которые указывают стили (`url()` файла `.ttf` или `.otf`), при сборке становятся атласами MSDF:
`nexus-ui fonts <проект> <список> <папка>` делает MTSDF PNG и метрики с кернингом для каждого шрифта (msdf-atlas-gen из
инструментов движка) по символам `NxFontCharset` (диапазоны вида `[0x20, 0x7E], 0x2116`) и `fonts.json` со списком;
шрифт по умолчанию — первый, который называет тема. Раннер грузит их при старте ([app-runner.md](app-runner.md#шрифты));
приложение без шрифтов получает встроенный запасной.

`NxConsole` читают targets, поэтому проект ставит его в своём `.csproj`; всё, что от него зависит (ссылки на движок,
исполняемый файл или библиотека на Android), решается там.

## Хост проекта

Хост движка запускает хост проекта: `nexus project.start <папка>`. Он пишет в проект `.nexus/engine.json` (где движок),
и хост проекта выполняет его `nexus.tasks.json` с инструментами движка (.NET, Android SDK и NDK) и заданным
`NEXUS_STUDIO_ROOT`. Команды те же, что у движка ([host.md](host.md)): `task.run`, `apk.install`, `device.run`,
`logcat`, `game.attach`.

`device.run <exe> [аргументы…] [--with <пути>]` кладёт консольную программу, собранную для Android (и файлы или
папки из `--with`), в `/data/local/tmp/nexus/<имя>` на устройстве, запускает её там и возвращает вывод и код выхода.
