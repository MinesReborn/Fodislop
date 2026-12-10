# Kern agent guidance

Инструкция для ИИ перенесена в [AI_CONTEXT.md](AI_CONTEXT.md); проектная
документация — в `docs/`:

- [AI_CONTEXT.md](AI_CONTEXT.md) — Unity-версия, стек, инварианты, правила кода,
  сцен/префабов, границы Unity, git.
- [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) — сцены, DI, старт, сеть, asmdef.
- [docs/UI_SYSTEM.md](docs/UI_SYSTEM.md) — UI Toolkit, токены, серверные окна.
- [docs/ASSETS_AND_CACHE.md](docs/ASSETS_AND_CACHE.md) — манифест, кэш, иконки, банки.
- [docs/WORLD_AND_RENDERING.md](docs/WORLD_AND_RENDERING.md) — чанки, туман,
  террейн, свет, сущности, карта.

Специализированные навыки (csharp-conventions, lighting-guide, ui-uitk и др.)
дополняют эту документацию; протокол — в сабмодуле
`Packages/MinesServerNetworking` (его `AI_CONTEXT.md` и `docs/`).
Исходный код — источник истины, если документ устарел.
