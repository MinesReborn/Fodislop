# Ассеты и кэш

Мир доставляется с сервера манифестом; клиентские встроенные ассеты (меню,
иконки UI, поверхность) в манифест не входят. Прямого CDN-скачивания нет — всё
через игровое соединение.

## 1. Манифест мира (`WorldInitPacket`)

- `WorldInitProcessor` (`Networking/Processing/World/WorldInit/`) принимает
  `WorldInitPacket(CodeName, DisplayName, Width, Height, TileGroups,
  AssetsManifest, Cells, DecalMap)`.
- **Манифест** — `AssetsDefinitionPacket[]`: `Filename`, `ETag`, `SizeBytes`.
  Тип файла определяется расширением (`AssetBatchDispatcher`): без расширения
  или `.png` — текстура; `.bank` — FMOD-банк. Отдельного поля «тип» нет.
- `ETag` = MD5 (hex, сравнение case-insensitive; расчёт `ETagCalculator`).
- Обработка: валидация ETag, сброс роботов/зданий, сброс серверной позиции,
  `NotifyWorldLoaded`, `MapManager.LoadWorldInit`, банки →
  `IAudioBankManifestState`, манифест → `ITextureService.LoadWorldAssets`.
  Есть путь same-world контент-апдейта (`ApplyContentUpdate`).

## 2. Синхронизация (`AssetManifestSynchronizer`)

`Assets/Scripts/World/Textures/Manifest/Synchronization/AssetManifestSynchronizer.cs`:

1. Параллельная проверка кэша (семафор
   `AssetStreamingLimits.MaximumConcurrentManifestAssetDownloads`).
2. Кэш-хит = файл на диске с совпавшим **MD5** **и** записанным ETag равным
   серверному.
3. Недостающие/изменившиеся — докачка через `IAssetLoader.GetAssetBytesAsync`,
   до 2 попыток (`MaxDownloadAttempts`), после — контрольный MD5.
4. Прогресс: фаза проверки (checked/total) + байты загрузки (монотонный
   publish; трафик сэмплится по `ReceivedBytes` каждые 100 мс).
5. Хвост: `_persistentCache.RetainOnly(filenames)` — удаление файлов,
   отсутствующих в новом манифесте (пропускается при пустом манифесте).
6. Мир считается готовым только после этой синхронизации (часть
   `WaitUntilReadyAsync` стартового пайплайна).

## 3. Дисковый и RAM-кэш

- **Диск**: `PersistentAssetCache` — корень
  `Application.persistentDataPath + "/Assets"`; файлы адресуются
  манифест-относительными путями (traversal-guarded). Инвентарь кэша —
  `PersistentAssetCacheManifest` (`AssetPipeline/Cache/Persistence/`).
- **RAM**: `AssetCache` (`AssetPipeline/Cache/Memory/`) — декодированные записи;
  `ReleaseDecodedForLowMemory` по `Application.lowMemory`.
- Локальная карта мира — отдельная история (см. docs/WORLD_AND_RENDERING.md):
  `<world>.map` — память игрока, не ассет манифеста.

## 4. Загрузка (`ClientAssetLoader`)

`Assets/Scripts/AssetPipeline/Loading/Requests/ClientAssetLoader.cs`
(`[DefaultExecutionOrder(-10000)]`, `IAssetLoader`/`IAssetSubscription`):

API: `GetAssetBytesAsync(filename[, expectedETag])`, `GetAssetPathAsync`
(путь в persistent-кэше — обязателен для FMOD), `GetTextureAsync`,
`GetAudioAsync`, `GetSpritesAsync`, `GetAnimatedSpritesAsync`,
`IsKnownMissing`, `ReplaceAssets`, `ClearCache`, счётчики `Pending/Queued`.

Порядок резолва (`LoadBytesFromServer`):
1. Оффлайн → persistent-кэш.
2. Текстуры → `TextureStorageManager.GetTextureData` (ре-персист при нужде).
3. Онлайн → `AssetBatchDispatcher.RequestAssetBytesAsync` — запрос/ответ
   `RuntimeAssetRequestPacket` → `RuntimeAssetPacket` (ETag-условный).
4. Фолбэк на кэш/текстурное хранилище; аудио-банки софт-фейлятся
   (`MarkMissing`).

Батч-цикл supervised `_dispatcher.ProcessBatchLoop`; HTTP-загрузчик для
картинок серверных окон — `WebAssetLoader` (RAM-only).

## 5. Текстуры

- **`RuntimeTextureFactory`** (`AssetPipeline/Loading/Textures/Creation/`):
  `CreateRGBA32NoMip`/`MipChain` (формат RGBA32, color space явно), HDR-варианты
  `RGBAHalf`/`RGBAFloat` (+3D), декодирование `DecodeEncodedImageToRGBA32*`,
  GPU-copy путь `CopyToRGBA32*`. Стримленные/декодированные мировые картинки
  и копии атласов идут через эту фабрику (без mip, с явным sampling); atlas-копии
  валидируют размеры и graphics format. Диагностические текстуры отсутствующих
  ассетов — намеренные, не удалять.
- **Формат мира — PNG** (`EncodedImageHeader`): IHDR, big-endian размеры;
  GIF/WebP/KTX2 в проде не используются.
- Анимации: кадровые раскладки —
  `Resources/Visual/Sprites/Configuration/AnimationFrameLayouts.json`,
  декодер `AnimationContainerDecoder`; плавный decode иконок через
  UniTask-очереди `ClientAssetLoader`.

## 6. Иконки предметов

- `ItemRegistry` (`Game/Inventory/Catalog/`, `IItemCatalog`): имена и
  описания — `SelectItemPacket` с локальным фолбэком `ItemInfoCatalog`;
  **иконки приходят с сервера** — директория
  `Visual/Items/` (кандидаты имени camelCase/lowercase `.png`).
- `GetIconAsync(ItemType)` — RAM-кэш + дедупликация in-flight задач;
  **staleness-guard**: подписка `AssetsChanged` выкидывает из кэша иконки,
  чьи файлы обновились в манифесте.
- Потребители: `InventorySlotCollection` и серверные окна (`ImagePacket` URI
  `Visual/Items/…`, `Visual/UI/…`); встроенная папка `Assets/Textures/Items`
  удалена — источник один, серверный.

## 7. FMOD-банки

- `AudioBankManifestState` держит `.bank`-записи манифеста (дедуп по имени,
  сортировка). `FmodAudioBackend`: сначала `.strings.bank`
  (`OrderBy(EndsWith ".strings.bank")`), путь — `GetAssetPathAsync` →
  `persistentDataPath/Assets/<filename>`; на смену манифеста устаревшие банки
  выгружаются.
- Загрузка фоновая: отказ/медленно — `AudioSystem.IsDegraded`, вход в мир не
  блокируется. Мьют в фоне: `OnApplicationFocus` → пауза master-шины.
- Шины: `Master` (`bus:/`), `SFX`, `Music`, `Voice`, `Ambience`, `UI`
  (`AudioBusType`); привязка к `AudioSettings` — `AudioBusRegistry`;
  `ClientConfigPacket` применяет громкости сервера.

## 8. Встроенные ассеты и генерация

- `Assets/Resources/` — только runtime-путевые загрузки; манифестные ассеты
  стримятся вне Resources.
- Каталог доставки текстур — `Assets/Settings/Build/Textures/TextureDeliveryCatalog.json`
  (Embedded-only: арт предметов/серверные картинки приходят с сервера).
- Сгенерированные файлы (KernTokens.uss, Icons.uss, анимационные раскладки)
  не править руками — править источник и запускать генератор.

## 9. Пределы

- Очередь входящих пакетов: 4096 пакетов / 16 МиБ (`NetworkRuntimeLimits`) —
  переполнение = сброс буфера.
- Скачивание: 2 попытки на файл; по 32 файла на `RuntimeAssetRequest`.
- RAM-кэш декодированных ассетов — под `Application.lowMemory`.
