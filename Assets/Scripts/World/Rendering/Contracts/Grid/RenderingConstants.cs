#nullable enable

namespace Kern.World;

public static class RenderingConstants
{
    public const int CELL_SIZE = 32;

    public const int BUILDING_WALL_VARIANT_BASE_TILE = 8;

    public const int BUILDING_ROOF_SORTING_ORDER = 600;

    // Полоса превью установки (голограммы) и маркеров запрета: поверх зданий
    // (600), кланового бейджа (610) и луча выстрела пушки (617). Внутри
    // оверлей-батча WorldEntityBatchRenderer порядок хэндла задаёт порядок
    // отрисовки, поэтому уровни разделены.
    public const int HOLOGRAM_FILL_SORTING_ORDER = 620;
    public const int HOLOGRAM_RING_SORTING_ORDER = 621;
    public const int HOLOGRAM_SPRITE_SORTING_ORDER = 622;
    public const int PLACE_DENY_SORTING_ORDER = 623;

    public const float PIXELS_PER_UNIT = 16f;
}
