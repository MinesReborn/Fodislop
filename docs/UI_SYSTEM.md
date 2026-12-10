# UI-система

Весь игровой UI — UI Toolkit (UGUI не используется; IMGUI — только авторские
инструменты). Дизайн-система Kern: токены, общие USS-контролы, SVG-иконки,
микрографика через `Painter2D`.

## 1. Структура UXML/USS

- Runtime-загружаемые UXML/USS — `Assets/Resources/UI/`: Chat, Connection,
  Controls, Gameplay, Gateway, HUD/Player, Inventory, Loading, Map/Minimap,
  Menu, Menus, Overlays, Programmator, Screen (Touch), ServerWindows/Styles,
  Settings, Sprites, Theme (Decoration/Foundation/Kern/Tokens), Tooltips,
  Windows, WorldLabels. Panel/theme-ассеты — `Assets/UI/Toolkit/`.
- **Тема**: `Assets/UI/Toolkit/Themes/Kern/KernTheme.tss` импортируется
  `PanelSettings.themeUss`; контроллеры не добавляют дублирующих стилей.
  Порядок импорта: default-тема → WorldLabels → токены
  (`ThemeTokens`, `TokenClasses` — машинный, `KernTokens`) → Theme → SciFi →
  Panel/Button/Input → Kern → Icons → HUD → … → `Touch.uss` (последним) →
  `PacketWindowKern.uss` (после Touch).
- **Токены**: `Assets/Resources/UI/Theme/Tokens/Styles/KernTokens.uss`
  генерируется из `visual/kern-ui/css/tokens.css` командой
  `tools/generators/Kern.DesignSystem emit-uss-tokens` (`--check` — сверка);
  палитра-данные — `Theme/Tokens/Data/TokenPalette.json`. `TokenClasses.uss`
  машинный. Hand-editing сгенерированных файлов запрещён — править источник.
- **Иконки HUD**: `Theme/Kern/Styles/Icons.uss` эмитится
  `visual/kern-ui/tools/emit-hud-icons.py`.
- Шрифты (`Resources/Fonts/`): Exo 2 — display, Onest — body/UI,
  JetBrains Mono — числа/данные; CJK — локализованные Noto Sans SDF.

## 2. Экран, масштаб, адаптивность

- `UIScreen.Bind(UIDocument, scale, textScale)` (`UI/Screen/Layout/`):
  масштаб (`UIScalePolicy`), safe area (`UISafeArea.Attach`), классы форм.
  На мобильных один panel-pixel = один dp (`PanelScaleMode.ConstantPixelSize`);
  `UIScale` — множитель. Каждый документ привязывается через `UIScreen.Bind`.
- Классы форм на `panel.visualTree` (`ScreenShapeRules` + `UILayoutTier`):
  `tier--compact|standard|wide` (CompactMaxWidth 900, WideMinWidth 1600),
  `form--desktop|micro|phone|tablet` (Micro ≤340×600 dp, Phone ≤600 dp,
  ReferenceDpi 160), `form--narrow|short` (только внутри Micro),
  `pointer--touch`. Тач-таргеты ≥ **44 dp**; весь тач-лейаут —
  `Resources/UI/Screen/Touch/Styles/Touch.uss`.
- Текст-масштаб: `text-scale--<n>` (0.75–2.0, шаг 0.05).
- Раскладка — flexbox/stretch; `Screen.width/height` и абсолютные
  `top/left`-расчёты запрещены. Видимость — класс `is-hidden` и `UIState`
  (не inline `display`); анимации видимости — `UIVisibilityAnimator`.
- Экран→панель — только `RuntimePanelUtils.ScreenToPanel`; общего
  `EventSystem` нет, фокус-навигация клавиатурой подавлена (модальный захват
  клавиш — только в настройках управления).

## 3. Motion и общие контролы

- Общие helpers движения — `Assets/Scripts/UI/Motion/`: `KernCount`,
  `KernQuant`, `KernFlash`, длительности — `KernMotionTiming`. Переиспользовать
  их вместо per-widget таймингов. Добавлять «непрошеное» движение запрещено.
- `KernVector` (`UIScreen.Bind` вешает на каждый корень, рескан каждые 500 мс):
  читает кастомные USS-свойства и рисует микрографику `Painter2D` — нотч-панели
  и кнопки, пиксель-выровненные кромки, квантованные бары, штриховки, точки,
  линейки, шевроны, галки. `KernPixelGrid` прижимает hairlines к пикселям
  экрана. `KernBarcode` — визуальная идентификация из значения, не контрольная
  сумма.

## 4. Серверные окна (рендер из пакетов)

Сервер авторитетен: окно — дерево пакетов, клиент только рендерит и возвращает
клики. Спецификация на проводе — в доке протокола (`docs/SERVER_UI_PROTOCOL.md`
репозитория MinesServerNetworking).

**Цепочка**: `WindowPacketProcessor` → `WindowCommandStream` (события
`OpenRequested/CloseRequested/ModalRequested/LinkRequested`,
`SetServerWindowVisibility`) → `ServerWindowPresenter`
(`UI/ServerWindows/Presentation/WindowPresentation/`).

- Оверлей `packet-window-overlay` + рамка `packet-window-frame` (размер из
  пакета; классы темы `packet-window--kern` / фон-зерно `KernVector`).
- Новый `OpenWindowPacket` закрывает все предыдущие окна (взаимоисключаемость);
  скролл запоминается по тегу (`_scrollByTag`); `CloseWindowPacket`/ESC —
  закрытие.
- Сборка на каждый пакет: `PacketUIBuilder.Build`
  (`UI/ServerWindows/Building/Dispatch/`) → `WindowBinding.Bind` →
  `ClickableElementOrder.Collect/Index`.

**Реестр компонентов** (`PacketUIBuilderFactory`) — ровно 13 типов протокола:
`TextPacket`, `ImagePacket`, `PanelPacket`, `LinePacket`, `DockPanelPacket`,
`CanvasPacket`, `GridPacket`, `ScrollViewerPacket`, `TextBoxPacket`,
`SelectablePacket`, `SliderPacket`, `IntDropdownPacket`, `StringDropdownPacket`.

Пайплайн элемента: фабрика → `StyleApplicator.ApplyStyles` (Background,
Border+Width, Margin, Padding — инлайн, поверх stylesheet) →
`ApplyCanvasGeometry` (`Canvas.X/Y/Width/Height` → absolute + класс `abs`;
`Element.Width/Height` — размер без позиционирования) → `userData = packet` →
`ApplyButtonShape` (`Button.Shape="notched"` → класс
`packet-window-action--notched`, силуэт рисует `KernVector.SetShapeDecoration`,
hover/active в `PacketWindowKern.uss` перекрывают packet-заливку).

**Attached-ключи** (см. протокол): `Canvas.*`, `Element.*`, `DockPanel.Dock`,
`Grid.Row/Column/RowSpan/ColumnSpan`, `ServerWindow.Action="close"`,
`Button.Shape`, `Text.Font` (`Display` = Exo 2, `Mono` = JetBrains Mono).

**Клики**: кликабельное = элементы с непустым `OnClickContext`, pre-order
(`ClickableElementOrder`, индекс по ссылке). `HandleElementClick` резолвит
контейнер входов (`ClickContextResolver.ResolveRoot`), собирает значения
(`CollectInputValues`: TextField/Dropdown — строка, Slider — float в
инвариантной культуре, Toggle/Selectable — `"True"/"False"`), шлёт
`ElementClickPacket(WindowTag, ElementIndex, значения)` через
`INetworkService.Send`. Неразрешимый контекст — исключение, клик не уходит.
ESC/крестик — клик по элементу с `ServerWindow.Action="close"`
(`TryRequestCloseTopWindow`). Перерисовка приходит новым `OpenWindowPacket` с
новым тегом — старые клики отбрасываются.

**Живые значения**: `WindowBinding` (`UI/Binding/`, SmartFormat+NCalc,
`Assets/Plugins/NCalc.Core.dll`, `SmartFormat.dll`) — источники: входы с
`Name`; цели: Label с `{…}` в исходном тексте (шаблон сохраняется). Любое
изменение входа переформатирует все шаблоны: `{имя}`,
`{:calc(ФОРМАТ):ВЫРАЖЕНИЕ}` (NCalc, инвариантная культура, `/` над целыми —
целочисленное). Ошибка → шаблон как есть. Биндинг живёт в
`ServerWindowState.Binding`, освобождается при закрытии/перерисовке.

**Каскадная ловушка**: канвас-контейнер носит классы `rel` (фабрика) и `abs`
(`ApplyCanvasGeometry`); `.rel` объявлен позже в машинном `TokenClasses.uss` и
побеждал — переопределено с повышенной специфичностью
(`.packet-window--kern .abs { position: absolute; }`). Скроллер с канвас-детьми
не смешивать: UITK-ScrollView меряет потоковых детей, абсолютное полотно
включает скролл без содержимого.

**Ввод**: `InputBlockState` (единственная реализация `IInputBlocker`) учитывает
`ServerWindowPresenter.HasOpenWindows`; геймплей и камера инжектят интерфейс,
UI-синглтоны напрямую не трогают.

## 5. Собственный UI клиента

- `GameManager.EnsureUISetup()` создаёт **выключенный** runtime `UIRoot` — HUD
  строится presentation-фазой старта; активация root'а только при разрешённом UI.
- `SettingsWindow` — общие настройки меню и паузы: страницы Graphics, Audio,
  Interface, Controls (`UI/Settings/Window/`); контролы привязаны к типизированным
  контрактам конфига; `ISettingsApply` сохраняет разницу контекста (меню пишет
  в конфиг, в игре применяет графику к живым системам).
- Локализация: `LocalizationService` грузит словари из
  `Resources/Localization/Locales/` — `ru`, `en`, `zh`, `zh-hant`; селектор
  держать синхронным с `SettingsChoices.Languages`.
- Чат, HUD, инвентарь, карта — контроллеры подписываются на модели/gateways;
  подписки — один раз, отписка в `OnDisable`.

## 6. Правила вёрстки (вытекают из замеров)

- Ряды управляющих элементов должны переноситься: `flex-wrap` на ряду
  (`modal-card-footer`, баннеры, чат-табы, индикаторы шагов), перенос разрешён
  и самому элементу (подпись-фраза, кнопка во всю колонку).
- Объявление `atomic`/неделимости — только для имён команд, не для предложений.
- Переносимому flex-дитя не давать сжиматься обратно (`flex-shrink: 0` для
  фиксированных элементов, иконок и картинок).
