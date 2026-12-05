#nullable enable

using Kern.World;
using UnityEngine;

namespace Kern.Game.Entities.Robots;

public sealed class RobotMovement
{
    // Original RobotController constructor (0x1A926D8), Update (0x1A8F6A4).
    // These are visual response coefficients in 1/seconds, not step speed
    // or an angular velocity limit. Logical movement remains server-owned.
    //
    // Ответ позиции — нижняя граница; при высоком каденсе шага (ускорение,
    // 20–26 мс на шаг) фиксированные 5/с оставляли тело на полклетки позади,
    // и скин лежал внутри породы. Робот поднимает ответ по своему MoveSpeed
    // (шагов в секунду из кулдауна карты), но не выше потолка.
    private const float BasePositionResponsePerSecond = 5f;
    private const float MaxPositionResponsePerSecond = 18f;

    // Поворот — 12/с как в Mines Original (RobotScript.PositionUpdate:
    // num4 = 12f * unscaledDeltaTime). У нас поднят до 30/с: шаг каденции
    // ждёт подтверждения сервера и идёт чаще, чем раз в 0,25 с, — при 12/с
    // спрайт не успевал доворачиваться до следующего шага и вечно смотрел
    // в сторону ПРЕДЫДУЩЕЙ оси змейки, что читалось как «езда задом».
    // 30/с доводит 90° за ~0,1 с, 180° за ~0,2 с — внутри одного шага.
    private const float RotationResponsePerSecond = 30f;

    private Vector3 _targetPosition;
    private Vector3 _serverPosition;
    private Vector3 _smoothPosition;
    private Vector3 _currentVelocity;
    private float _targetAngle;
    private Quaternion _smoothRotation = Quaternion.identity;
    private bool _hasReceivedInitialPosition;

    /// <summary>Отклик сглаживания позиции (1/с). База — как в референсе;
    /// при быстром каденсе шага робот её поднимает, чтобы тело поспевало.</summary>
    public float PositionResponsePerSecond { get; set; } = BasePositionResponsePerSecond;

    public Vector3 TargetPosition
    {
        get => _targetPosition;
        set => _targetPosition = value;
    }

    public Vector3 ServerPosition => _serverPosition;
    public Vector3 SmoothPosition => _smoothPosition;
    public float TargetAngle
    {
        get => _targetAngle;
        set => _targetAngle = value;
    }
    public bool HasReceivedInitialPosition => _hasReceivedInitialPosition;

    public void SnapTo(Vector3 position, float angle)
    {
        _hasReceivedInitialPosition = true;
        InitializePose(position, angle);
    }

    // A scene/factory pose is not a position received from the server.
    public void InitializePose(Vector3 position, float angle)
    {
        _targetPosition = position;
        _serverPosition = position;
        _smoothPosition = position;
        _targetAngle = angle;
        _smoothRotation = Quaternion.Euler(0f, 0f, angle);
        _currentVelocity = Vector3.zero;
    }

    public bool ApplyServerPosition(ushort x, ushort y, int worldHeight, bool isLocalPlayer, out bool isInitial)
    {
        _serverPosition = WorldCoordinateConverter.ServerToUnityPos(x, y, worldHeight);

        if (!_hasReceivedInitialPosition)
        {
            _hasReceivedInitialPosition = true;
            _smoothPosition = _serverPosition;
            _targetPosition = _serverPosition;
            _currentVelocity = Vector3.zero;
            isInitial = true;
            return true;
        }

        isInitial = false;
        if (!isLocalPlayer || Vector3.Distance(_targetPosition, _serverPosition) > 2.0f)
        {
            _targetPosition = _serverPosition;
            return true;
        }

        return false;
    }

    public bool IsSettled(bool tentaclesSettled)
    {
        return (_smoothPosition - _targetPosition).sqrMagnitude <= 1e-8f &&
               _currentVelocity.sqrMagnitude <= 1e-8f &&
               Quaternion.Angle(_smoothRotation, Quaternion.Euler(0f, 0f, _targetAngle)) <= 0.001f &&
               tentaclesSettled;
    }

    public void TeleportToTarget()
    {
        _smoothPosition = _targetPosition;
        _smoothRotation = Quaternion.Euler(0f, 0f, _targetAngle);
        _currentVelocity = Vector3.zero;
    }

    public (Vector3 position, float angle, float movementFactor) Step(float deltaTime)
    {
        Vector3 previousPosition = _smoothPosition;
        // Match the reference's per-frame clamped Lerp, including its response
        // to a long frame. There is no spring velocity or distance-based gain.
        _smoothPosition = Vector3.Lerp(
            _smoothPosition, _targetPosition, PositionResponsePerSecond * deltaTime);

        // Поворот по короткой дуге вместо Slerp. Один и тот же поворот живёт в
        // нескольких представлениях (270 ≡ -90), змейка шагов их перемешивает,
        // а Slerp при разнице около 180° выбирает сторону вращения численно
        // нестабильно: робот докручивался длинной дугой через противоположную
        // сторону и останавливался лицом не туда ("едет задним ходом").
        // DeltaAngle всегда даёт разницу в пределах ±180°, поэтому какое бы
        // представление цели ни пришло (шаг, снапшот, SnapTo с euler-ридбеком),
        // доворот всегда короткий и одинаковый.
        float rotationDelta = Mathf.DeltaAngle(_smoothRotation.eulerAngles.z, _targetAngle);
        float rotationResponse = Mathf.Clamp01(RotationResponsePerSecond * deltaTime);
        _smoothRotation = Quaternion.Euler(
            0f,
            0f,
            _smoothRotation.eulerAngles.z + rotationDelta * rotationResponse);

        // The existing tail simulation consumes actual visual root velocity.
        // Never feed logical step cadence into the body's visual response.
        _currentVelocity = deltaTime > 0f
            ? (_smoothPosition - previousPosition) / deltaTime
            : Vector3.zero;
        float movementFactor = Mathf.Clamp01(_currentVelocity.magnitude / 5f);
        return (_smoothPosition, _smoothRotation.eulerAngles.z, movementFactor);
    }
}
