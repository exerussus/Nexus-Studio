# Установка

Nexus Studio ставит свои инструменты сам. В системные папки ничего не пишется, права администратора не нужны (кроме MSVC на Windows — его setup только проверяет).

## Два способа запуска

- **Установщик** — `NexusSetup` со страницы Releases репозитория. Один файл, .NET ему не нужен. Без аргументов открывает мастер: платформы → лицензии → план → установка.
- **В репозитории** — `setup.cmd` / `setup.ps1` (Windows) или `./setup.sh`. Скрипт ставит .NET, если его нет, собирает инструмент установки и запускает его. Без аргументов открывается тот же мастер.

## Команды

| Команда | Что делает |
| --- | --- |
| `install` | проверяет, показывает план, ставит недостающее |
| `check` | показывает, что есть и чего нет; ничего не меняет |
| `licenses` | перечисляет лицензии устанавливаемых инструментов |
| `env` | заново пишет `.nexus/toolchain.props` и `.nexus/toolchain.env.json` |

Параметры: `--platform windows,android,web|all`, `--yes` (без вопроса перед загрузкой), `--accept-licenses` (принять лицензию Android SDK без вопроса — только если вы её прочли), `--json` (для `check`).

Коды выхода: 0 — готово, 1 — ошибка, 2 — неверные аргументы, 3 — чего-то не хватает, 4 — нужен человек (лицензия или ручной шаг).

## Что ставится

Список — в [`toolchain.json`](../../toolchain.json):

| Инструмент | Платформы |
| --- | --- |
| .NET SDK 11 | все |
| MSVC (только проверка) | Windows |
| workload `android` для .NET | Android |
| JDK 21 (Eclipse Temurin) | Android |
| пакеты Android SDK (версии выбирает workload) | Android |
| Android NDK r28c | Android |
| CMake 4.5 | Windows, Android, Web |
| Ninja | Android, Web |
| sokol-shdc (компилятор шейдеров) | Windows, Android, Web |

## Куда

| Что | Windows | Linux | macOS |
| --- | --- | --- | --- |
| инструменты | `%LOCALAPPDATA%\NexusStudio\toolchains` | `~/.local/share/NexusStudio/toolchains` | `~/Library/Application Support/NexusStudio/toolchains` |
| загрузки | `...\NexusStudio\cache` | так же | так же |

Папку инструментов можно сменить переменной `NEXUS_TOOLCHAINS`.

## Лицензии

Android SDK распространяется Google по [Android Software Development Kit License Agreement](https://developer.android.com/studio/terms). Мастер показывает её полный текст и ставит пакеты Android только после согласия. Без согласия всё остальное всё равно ставится.

## Настройки сборки

Внутри проекта setup пишет `.nexus/toolchain.props` (пути к SDK, JDK и NDK; его подключает `Directory.Build.props`) и `.nexus/toolchain.env.json` (окружение для инструментов, которые запускают сборку). Оба файла локальные и в git не попадают.

## Если загрузка оборвалась

Запустите setup ещё раз: загрузка продолжится с места остановки, каждый файл сверяется с опубликованной контрольной суммой, готовые шаги пропускаются.
