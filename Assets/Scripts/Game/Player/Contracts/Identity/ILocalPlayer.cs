#nullable enable

using System;
using MinesServer.Data;
using UnityEngine;

namespace Kern.Core.Interfaces;
public interface ILocalPlayer
{
    GameObject gameObject { get; }

    Transform transform { get; }

    bool isActiveAndEnabled { get; }

    uint BotId { get; }

    Vector2Int Position { get; }

    bool HasServerPosition { get; }

    bool IsGameplayVisible { get; }

    Direction LastDirection { get; }

    bool IgnoreCollision { get; set; }

    bool AutoDig { get; set; }

    // Согласие ловить урон от своих пушек («Дружественный огонь», тумблер
    // HUD + клавиша L). Авторитет — сервер: состояние приходит пакетом
    // FriendlyFireStatePacket после каждого переключения.
    bool FriendlyFire { get; set; }

    // Помощь в движении: клиентская настройка (InterfaceSettings.MovementAssist),
    // шагобороты читают живой конфиг; сеттер сохраняет и уведомляет HUD.
    bool MovementAssist { get; set; }

    event Action<Vector2Int, Vector2Int>? OnPlayerMoved;

    // Мгновенное перемещение по решению сервера (респаун, ТП): камера должна
    // щёлкнуть на место, а не догонять сглаживанием.
    event Action? OnPlayerTeleported;

    event Action<bool>? OnAutoDigChanged;

    event Action<bool>? OnFriendlyFireChanged;

    event Action<bool>? OnMovementAssistChanged;

    // rotation — авторитетное направление из RobotPositionPacket. Клиент
    // держит его наравне с позицией: иначе ручной поворот вслепую считает,
    // что робот смотрит не туда, и Shift+направление молчит.
    void UpdateServerPosition(Vector2Int position, bool teleport = false, Direction? rotation = null);

    void ResetServerPosition();

    // Подтверждение копания (Bz от своего бота в VisualPacketProcessor).
    void ConfirmDigAction();

    // Направление, в котором клиент сам копал эту клетку последним.
    bool TryGetDigDirection(ushort x, ushort y, out Direction direction);

    void ResetDirection();

    void Initialize(uint botId);

    void SetGameplayVisible();

    T GetComponent<T>();

    bool TryGetComponent<T>(out T component);
}
