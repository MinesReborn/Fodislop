#nullable enable

using UnityEngine;

namespace Kern.UI.Map;

/// <summary>
/// Цвета знаков на карте мира и миникарте — токены темы (KernTokens.uss, HUD.uss).
/// Цвет типа здания задан пользователем: маркет — оранжевый, апгрейд — зелёный,
/// респаун — синий, телепорт — фиолетовый, магазин бомб — жёлтый, крафтер — красный.
/// Литералы: Painter2D и текстура миникарты берут цвет из C#, токены USS в код не
/// читаются; смена токена — правка и здесь.
/// </summary>
internal static class MapPlaceColors
{
    public static readonly Color32 Market = new(255, 90, 31, 255);     // --signal — маркет
    public static readonly Color32 Upgrade = new(123, 220, 126, 255);  // --live — апгрейд
    public static readonly Color32 Respawn = new(122, 140, 255, 255);  // --cry-b — респаун (синий)
    public static readonly Color32 Teleport = new(98, 112, 255, 255);  // --cobalt — телепорт (фиолетовый)
    public static readonly Color32 BombShop = new(232, 226, 122, 255); // --creds — магазин бомб
    public static readonly Color32 Craft = new(255, 63, 106, 255);     // --danger — крафтер
    public static readonly Color32 Gun = new(255, 63, 106, 255);       // --danger — пушка (крест и радиус)
    public static readonly Color32 Storage = new(139, 135, 166, 255);  // --ash — склад
    public static readonly Color32 Science = new(79, 230, 240, 255);   // --mark-own — научный центр
    public static readonly Color32 Beacon = new(216, 213, 238, 255);   // --bone — маяк
    public static readonly Color32 Clan = new(238, 111, 224, 255);     // --cry-v — штаб клана
    public static readonly Color32 Observatory = new(216, 213, 238, 255); // --bone — обсерватория
    public static readonly Color32 WorkCenter = new(123, 220, 126, 255);  // --live — рабочий центр
    public static readonly Color32 Other = new(139, 135, 166, 255);    // --ash — прочее

    /// <summary>Палитра меток — .map-color--c0…c7.</summary>
    public static readonly Color32[] Marks =
    {
        new(79, 230, 240, 255),    // --mark-own
        new(216, 213, 238, 255),   // --bone
        new(255, 90, 31, 255),     // --signal
        new(98, 112, 255, 255),    // --cobalt
        new(123, 220, 126, 255),   // --live
        new(255, 63, 106, 255),    // --danger
        new(232, 226, 122, 255),   // --creds
        new(238, 111, 224, 255),   // --cry-v
    };

    /// <summary>Цвет знака известного здания по категории.</summary>
    public static Color32 ForBuilding(BuildingMarkKind kind) => kind switch
    {
        BuildingMarkKind.Respawn => Respawn,
        BuildingMarkKind.Teleport => Teleport,
        BuildingMarkKind.Gun => Gun,
        BuildingMarkKind.Market => Market,
        BuildingMarkKind.Storage => Storage,
        BuildingMarkKind.Craft => Craft,
        BuildingMarkKind.BombShop => BombShop,
        BuildingMarkKind.Upgrade => Upgrade,
        BuildingMarkKind.Science => Science,
        BuildingMarkKind.Beacon => Beacon,
        BuildingMarkKind.Clan => Clan,
        BuildingMarkKind.Observatory => Observatory,
        BuildingMarkKind.WorkCenter => WorkCenter,
        _ => Other,
    };
}
