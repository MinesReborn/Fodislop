# Kern standalone tools

Инструменты здесь собираются отдельно от Unity-проекта и не являются
runtime-кодом игры. Все standalone-проекты в `tools/` используют `net10.0`
и лежат в каталоге своей категории. Исключения два: `release/Kern.Release`
на `net9.0` (его запускают и на машине с одним SDK 9) и `launcher/Kern.Launcher`
на `net48` — это не инструмент, а лаунчер, который игрок запускает вместо игры.

## Структура

- `architecture/` — правила и инвентарь архитектуры: `Kern.ArchitectureLinter`,
  `Kern.ArchitectureLinter.Tests`, `Kern.RepositoryTaxonomy`.
- `tests/` — standalone-тесты и проверки: `Kern.DisplayTests`,
  `Kern.FrameHarness.Tests`, `Kern.LightingTests`, `Kern.TerrainCrystalTests`,
  `Kern.TerrainRasterTests`, `Kern.TerrainTests`,
  `Kern.WorldLightingExchangeTests`.
- `harness/` — измерительные обвязки и бенчмарки: `Kern.CrystalPixelHarness`,
  `Kern.FrameHarness`, `Kern.TerrainBench`.
- `generators/` — генераторы ассетов: `Kern.CellPalette`, `Kern.DesignSystem`,
  `Kern.SidebarIconsGenerator`, `Kern.UIAssets`.
- `release/` — подписанный релиз клиента: `Kern.Release`.
- `launcher/` — лаунчер самообновляемой установки: `Kern.Launcher`.
- `lib/` — общие внешние сборки для standalone-проектов.

## Архитектура и качество

- `architecture/Kern.ArchitectureLinter` — статические правила asmdef, DI,
  сцен, UI и rendering-контрактов.
- `architecture/Kern.RepositoryTaxonomy` — инвентарь переносов и проверка
  GUID/метаданных/каталогов.
- `architecture/Kern.ArchitectureLinter.Tests` — сценарии правил линтера.

### Локальный набор и GitHub Actions

`bash scripts/run-ci.sh` запускает тесты ArchitectureLinter, source-only lint,
DisplayTests, TerrainTests, WorldLightingExchangeTests и FrameHarness.Tests;
затем собирает DesignSystem и GenerateCrystalFixtures с warnings as errors и
запускает lighting transport, crystal и raster harnesses. Это standalone-проверки,
а не запуск Unity или измерение GPU production-пути.

В `.github/workflows/architecture-lint.yml` остался один ручной workflow
(`workflow_dispatch`), job `unified-ci` отключён через `if: false`.
Автоматических проверок push/PR, nightly soak и сборок игроков сейчас нет.

`SettingsProbe` находится внутри
`architecture/Kern.ArchitectureLinter/SettingsProbe`, правило
`KERN-SETTINGS-PROBE`. Его код включается только при заданном `UnityManagedPath`
и define `KERN_SETTINGS_PROBE`. Текущий csproj автоматически ищет Unity 6000.6.0f1,
хотя версия проекта уже 6000.7.0b4; каталога отдельного `Kern.SettingsProbe` нет.
Без define правило возвращает пустой результат, не выполняя reflection-проверки.
Успешный source-only lint не подтверждает валидацию настроек этим probe.

## Генераторы ассетов

- `generators/Kern.UIAssets` — wrapper с режимами `all`, `menu` и
  `sidebar-icons`. Сейчас его `Kern.MenuAssetsGenerator` dependency отсутствует
  (`tools/generators/Kern.MenuAssetsGenerator/Kern.MenuAssetsGenerator.csproj`);
  при этом поиск корня требует этот файл для любого режима. Поэтому все режимы
  wrapper завершаются ошибкой до запуска генератора. Не считать приведённые ниже
  команды рабочими в текущем checkout.
- `generators/Kern.DesignSystem` — анализ и генерация данных дизайн-системы.
- `generators/Kern.SidebarIconsGenerator` — генерация иконок боковой панели.
- `generators/Kern.CellPalette` — обновление цветов клеток в конфигурации мира.

Команды `Kern.DesignSystem compare-components` и `check-fit` требуют карту
`visual/kern-ui/component-map.json`. В текущем checkout её нет, поэтому эти
команды не пересобирают отчёты component drift/layout fit; исторические отчёты
удалены вместе со старой документацией.

```sh
dotnet run --project tools/generators/Kern.UIAssets/Kern.UIAssets.csproj -- all
dotnet run --project tools/generators/Kern.UIAssets/Kern.UIAssets.csproj -- menu
dotnet run --project tools/generators/Kern.UIAssets/Kern.UIAssets.csproj -- sidebar-icons
```

`Kern.SidebarIconsGenerator` как отдельный проект в дереве присутствует, но
wrapper не обходит отсутствующую menu dependency даже в режиме `sidebar-icons`.

## Релизы клиента

`release/Kern.Release` (сборка `kern-release`) собирает из Windows-сборки два
артефакта: подписанный архив обновления, который сервер раздаёт клиенту для
самообновления, и полную установку для новых игроков. Формат манифеста берётся
из `Packages/MinesServerNetworking` (`MinesServer.Data`), поэтому архив
проверяет один и тот же код в инструменте, на сервере при импорте и в клиенте.
Раскладка установки описана в [`../docs/ARCHITECTURE.md`](../docs/ARCHITECTURE.md), §8.

```sh
dotnet publish tools/launcher/Kern.Launcher/Kern.Launcher.csproj -c Release -f net48 -o Build/Windows
dotnet run -c Release --project tools/release/Kern.Release -- keygen --out <каталог вне репозитория>
dotnet run -c Release --project tools/release/Kern.Release -- pack --build Build/Windows --key kern-release-private.json
dotnet run -c Release --project tools/release/Kern.Release -- layout --build Build/Windows --root <каталог установки> --out dist
dotnet run -c Release --project tools/release/Kern.Release -- verify --archive kern-client-9-win-x64.zip --key kern-release-public.json
```

- `keygen` — пара RSA 3072. Существующий ключ не перезаписывается. Закрытый
  ключ не входит в репозиторий, открытый идёт в `ClientReleasePublicKey`
  сервера и в `Kern.Update.ReleaseSigningKey` клиента.
- `pack` — архив обновления `kern-client-<версия>-<платформа>.zip`:
  `manifest.json`, `manifest.sig` и `files/…` — каталог версии, каким его
  разложит клиент в `versions/<версия>/`. Версия по умолчанию — константа
  `ClientVersion` клиента, `--expected-version` сверяет её с номером тега.
  Данные игрока (`Config/`, `AssetCache/`, `*.map`…) и `.pdb` в архив не
  попадают.
- `layout` — установка для новой игры: `versions/<версия>/` с файлами сборки,
  `Kern.Launcher.exe` в корне и `current` = `<версия>`; с `--out` — ещё и архив
  `kern-install-<версия>-<платформа>.zip`. Нужен лаунчер в сборке (первая
  команда выше). Каталог версии уже существует — ошибка: версии не меняются
  на месте.
- `verify` — подпись, состав и хеши архива обновления.
- `.github/workflows/release.yml` — по тегу `v*` собирает Windows-клиент и
  лаунчер и вкладывает оба архива в GitHub Release; закрытый ключ приходит из
  секрета `KERN_RELEASE_PRIVATE_JSON`. На сервер архив обновления импортирует
  вкладка «Клиент» админ-консоли.

`launcher/Kern.Launcher` — тонкий лаунчер на net48 (встроен в Windows 10/11,
один `Kern.Launcher.exe` весом около 20 КБ): читает `current`, ждёт выхода
старого клиента (`--wait <pid>`) и запускает его версию; три сбоя новой версии
подряд — возвращает установку к `previous`. Решение принимает `LauncherLogic`
без `Process` и окна и проверяется в `Kern.Update.Check`; раскладку и
состояние лаунчер берёт исходниками из `Kern.Update`.

Запускать `kern-release` через `dotnet run` или `dotnet <путь>/kern-release.dll`.
На машине с аппаратной защитой стека (CET) `kern-release.exe` под .NET 9 падает
при старте с утверждением CoreCLR
`!AreShadowStacksEnabled() || UseSpecialUserModeApc()`
([dotnet/runtime #110920](https://github.com/dotnet/runtime/issues/110920));
запуск через `dotnet` от этого не зависит.

## Terrain и lighting

Нормативные Terrain/Lighting требования и обмен через `ITerrainLightingExchange`
описаны в [`../docs/WORLD_AND_RENDERING.md`](../docs/WORLD_AND_RENDERING.md).
Первый исполняемый слой сравнительного harness реализован в `Kern.FrameHarness`:
он анализирует captures и сравнивает before/after; опциональный JSON-экспорт
существующего PlayMode benchmark. Полный replay и production/GPU-проверки пока
не реализованы.

- [`harness/Kern.FrameHarness`](harness/Kern.FrameHarness/README.md) — проверка captures,
  счётчиковые правила OPT-1 для S0/S1/S4, отдельные CPU/GPU-бюджеты, PASS/FAIL/INCOMPLETE.
- `harness/Kern.TerrainBench` — бенчмарки terrain.
- `tests/Kern.TerrainTests` — standalone terrain tests.
- `tests/Kern.WorldLightingExchangeTests` — контракты и обмен Terrain/Lighting без Unity Editor.
- `tests/Kern.LightingTests` — lighting harness и fixtures.
- `tests/Kern.TerrainCrystalTests` — проверки кристаллической анимации из исходного проекта.
- `tests/Kern.TerrainRasterTests` — raster/contact-AO regression checks.

## Правила

- `bin/`, `obj/` и `TestResults/` — generated output, не исходники.
- Tool не доказывает production-поведение Unity, если он не проходит через
  реальный production path; особенно это относится к GPU/visual claims.
- Общая архитектурная карта — в [`../docs/ARCHITECTURE.md`](../docs/ARCHITECTURE.md)
  и [`../AI_CONTEXT.md`](../AI_CONTEXT.md).
