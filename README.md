# Project Kern

2D-клиент для [Project Kern](https://github.com/MinesReborn) — реворк клиента
давно почившей MMORPG Сергея Мячина.

## Быстрый старт

```bash
git clone --recurse-submodules https://github.com/MinesReborn/Fodislop.git
```

Для уже скачанного checkout инициализируй сетевой подмодуль:

```bash
git submodule update --init --recursive
```

Открой проект через **Unity Hub** с версией из
[`ProjectVersion.txt`](ProjectSettings/ProjectVersion.txt), сейчас
**6000.7.0b4 (beta)**. Unity разрешает зависимости из
[`Packages/manifest.json`](Packages/manifest.json); сетевые `file:`-пакеты
требуют предварительно загруженного подмодуля.

Открой `Assets/Scenes/Bootstrap.unity` и жми **Play**. Runtime-путь:
`Bootstrap` → `MainMenu` → `MainGame`; вход и онбординг (`MenuGate`) — слой
меню, отдельной Gateway-сцены нет. В Build Settings production-сцены идут в
порядке `Bootstrap` (0), `MainMenu` (1), `MainGame` (2).

Подключение: транспорт выбирается по `ClientConfig.Connection`; дефолты —
`test.mines3.firetype.ru:9090`, HTTP API `5460`
(`ClientConfigurationDefaults`). Для Windows/macOS pre-build callback
`ProductionServerEndpointValidator` отклоняет не-Development сборку, если
compile-time endpoint пустой, loopback или с недопустимым портом.

## Технологии

**Unity 6** (6000.7.0b4), **URP 2D 17.7.0**, C# 12, UI Toolkit, FMOD Studio,
UniTask, VContainer, Input System. Сеть: пакеты `darkar25.kern.*` из подмодуля
[`MinesServerNetworking`](https://github.com/MinesReborn/MinesServerNetworking)
(`Packages/MinesServerNetworking`).

## Документация

| Документ | Содержимое |
|---|---|
| [AI_CONTEXT.md](AI_CONTEXT.md) | правила работы с проектом для ИИ |
| [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) | сцены, DI, жизненный цикл, сеть, asmdef |
| [docs/UI_SYSTEM.md](docs/UI_SYSTEM.md) | UI Toolkit, токены, серверные окна |
| [docs/ASSETS_AND_CACHE.md](docs/ASSETS_AND_CACHE.md) | манифест мира, кэш, иконки, FMOD-банки |
| [docs/WORLD_AND_RENDERING.md](docs/WORLD_AND_RENDERING.md) | чанки, туман, террейн, свет, сущности, карта |

## Проверки и CI

Standalone-инструменты требуют .NET 10. Локальный набор проверок:

```bash
bash scripts/run-ci.sh
```

Состав и ограничения — [`tools/README.md`](tools/README.md). Каждый push в
`main` и каждый PR автоматически прогоняет [`unity-ci.yml`](.github/workflows/unity-ci.yml):
Tests (editmode) и Build (StandaloneWindows64). `architecture-lint.yml` и
`unity-image.yml` — ручные `workflow_dispatch`. GPU-прогон и PlayMode в CI
не выполняются.

## Лицензия

[MIT](LICENSE)
