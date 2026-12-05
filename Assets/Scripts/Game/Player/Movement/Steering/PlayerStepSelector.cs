#nullable enable

using System;
using Kern.Core.Interfaces;
using MinesServer.Data;
using UnityEngine;

namespace Kern.Game.Player.Movement;

// Выбор одного кардинального шага из намерения движения. Сервер принимает
// только шаг в соседнюю по стороне клетку, поэтому:
//  - диагональ чередует оси (змейка), а у стены скользит по открытой оси;
//  - с помощью в движении (и выключенным автокопанием) непроходимая клетка
//    впереди обходится через ObstacleDetourPlanner;
//  - клетка, из которой робот вышел обходом, закрыта, пока удерживается то же
//    намерение: прямого хода из неё нет, и робот не возвращается в тупик.
// Возвращается направление в осях Unity. Если идти некуда, это направление
// на препятствие: исполнитель повернёт к нему или будет копать, как раньше.
public static class PlayerStepSelector
{
    // Сколько удерживать направление до первого шага, чтобы включился обход.
    // Короткое нажатие в сторону породы только поворачивает к ней робота
    // (под ручной бур), а не уводит его в сторону.
    public const float AssistHoldDelay = 0.2f;

    private const int FlagAutoDig = 1;
    private const int FlagAssistArmed = 2;
    private const int FlagIgnoreCollision = 4;

    // Сколько тупиков помнить за одно удержание.
    private const int DeadEndCapacity = 32;

    private enum StepCell
    {
        Open,
        Unknown,
        Solid,
        OutOfWorld,

        // Проходима, но робот уже выходил из неё обходом.
        DeadEnd,
    }

    public static Vector2Int Select(
        PlayerStepSelectorState state,
        MovementIntent intent,
        Vector2Int position,
        IMapDataProvider mapDataProvider,
        IWorldDataStorage storage,
        bool autoDig,
        bool movementAssist,
        bool ignoreCollision,
        float time)
    {
        if (intent.IsNone)
        {
            Release(state);
            return Vector2Int.zero;
        }

        if (state.Intent.Primary != intent.Primary || state.Intent.Secondary != intent.Secondary)
        {
            state.Intent = intent;
            state.IntentSince = time;
            state.StepsInIntent = 0;
            state.LastDetourStep = Vector2Int.zero;
            state.DeadEndCount = 0;
            state.HasCachedStep = false;
        }

        bool assistArmed = movementAssist && !autoDig && !ignoreCollision &&
            (state.StepsInIntent > 0 || time - state.IntentSince >= AssistHoldDelay);
        int flags = (autoDig ? FlagAutoDig : 0) |
            (assistArmed ? FlagAssistArmed : 0) |
            (ignoreCollision ? FlagIgnoreCollision : 0);
        long revision = storage.Revision;
        if (state.HasCachedStep &&
            state.CachedPosition == position &&
            state.CachedRevision == revision &&
            state.CachedFlags == flags &&
            state.CachedLastStep == state.LastStep)
        {
            return state.CachedStep;
        }

        ForgetOpenedDeadEnds(state, intent, mapDataProvider, storage, revision);
        Vector2Int step = intent.IsDiagonal
            ? SelectDiagonal(state, intent, position, mapDataProvider, storage, autoDig, assistArmed, ignoreCollision)
            : SelectStraight(state, intent.Primary, position, mapDataProvider, storage, assistArmed, ignoreCollision);

        state.HasCachedStep = true;
        state.CachedPosition = position;
        state.CachedRevision = revision;
        state.CachedFlags = flags;
        state.CachedLastStep = state.LastStep;
        state.CachedStep = step;
        return step;
    }

    // Шаг ушёл серверу: следующая диагональная ось берётся от него.
    public static void NoteStep(PlayerStepSelectorState state, Vector2Int direction)
    {
        state.LastStep = direction;
        state.StepsInIntent++;
    }

    // Ввод отпущен: следующее нажатие начинается с чистого намерения.
    public static void Release(PlayerStepSelectorState state)
    {
        state.Intent = MovementIntent.None;
        state.StepsInIntent = 0;
        state.LastDetourStep = Vector2Int.zero;
        state.DeadEndCount = 0;
        state.HasCachedStep = false;
    }

    // Сервер переставил робота (телепорт, новый вход): прошлые шаги и обход
    // к новой клетке отношения не имеют.
    public static void Reset(PlayerStepSelectorState state)
    {
        Release(state);
        state.LastStep = Vector2Int.zero;
    }

    // Сервер поправил клетку на соседнюю (отказ шага, догоняющий снимок).
    // Сбрасываем только обход и кэш шага: удерживаемое намерение, его таймер
    // и фаза змейки остаются. Иначе каждая коррекция сервера заново взводила
    // задержку обхода на AssistHoldDelay, и помощь в движении замолкала.
    public static void Resync(PlayerStepSelectorState state)
    {
        state.LastDetourStep = Vector2Int.zero;
        state.HasCachedStep = false;
    }

    private static Vector2Int SelectStraight(
        PlayerStepSelectorState state,
        Vector2Int forward,
        Vector2Int position,
        IMapDataProvider mapDataProvider,
        IWorldDataStorage storage,
        bool assistArmed,
        bool ignoreCollision)
    {
        if (!assistArmed ||
            Classify(position, forward, mapDataProvider, storage, ignoreCollision) != StepCell.Solid)
        {
            state.LastDetourStep = Vector2Int.zero;
            return forward;
        }

        return PlanDetour(state, position, forward, Vector2Int.zero, mapDataProvider, storage) ?? forward;
    }

    private static Vector2Int SelectDiagonal(
        PlayerStepSelectorState state,
        MovementIntent intent,
        Vector2Int position,
        IMapDataProvider mapDataProvider,
        IWorldDataStorage storage,
        bool autoDig,
        bool assistArmed,
        bool ignoreCollision)
    {
        bool lastOnPrimaryAxis = state.LastStep != Vector2Int.zero &&
            (state.LastStep.x != 0) == (intent.Primary.x != 0);
        Vector2Int first = lastOnPrimaryAxis ? intent.Secondary : intent.Primary;
        Vector2Int second = lastOnPrimaryAxis ? intent.Primary : intent.Secondary;
        StepCell firstCell = Classify(position, first, mapDataProvider, storage, ignoreCollision);
        StepCell secondCell = Classify(position, second, mapDataProvider, storage, ignoreCollision);

        // Автокопание: змейка строгая, порода на очередной оси бурится.
        // Ось за границей мира пропускаем в пользу второй.
        if (autoDig)
        {
            return firstCell == StepCell.OutOfWorld ? second : first;
        }

        if (assistArmed)
        {
            firstCell = CloseDeadEnd(state, position, first, firstCell);
            secondCell = CloseDeadEnd(state, position, second, secondCell);
        }

        if (firstCell is StepCell.Open or StepCell.Unknown)
        {
            state.LastDetourStep = Vector2Int.zero;
            return first;
        }

        if (secondCell is StepCell.Open or StepCell.Unknown)
        {
            state.LastDetourStep = Vector2Int.zero;
            return second;
        }

        if (!assistArmed)
        {
            return firstCell == StepCell.Solid || secondCell != StepCell.Solid ? first : second;
        }

        // Обе оси закрыты: прямого хода из этой клетки нет. Пока зажаты те же
        // клавиши, она остаётся тупиком — иначе скольжение по открытой оси
        // возвращало в неё робота за каждым шагом обхода, и он ходил туда-сюда
        // между тупиком и клеткой рядом.
        RememberDeadEnd(state, position);

        // Идти некуда: направление на настоящее препятствие или грань мира,
        // к которому исполнитель только повернёт робота. Клетка-тупик
        // проходима, и шаг в неё исполнитель сделал бы.
        Vector2Int blocked = firstCell == StepCell.Solid ? first
            : secondCell == StepCell.Solid ? second
            : firstCell == StepCell.OutOfWorld ? first
            : secondCell == StepCell.OutOfWorld ? second
            : first;
        return PlanDetour(state, position, intent.Primary, intent.Secondary, mapDataProvider, storage) ?? blocked;
    }

    // Открытая клетка, из которой робот уже вышел обходом: для того же
    // намерения шаг в неё — возврат в тупик.
    private static StepCell CloseDeadEnd(
        PlayerStepSelectorState state,
        Vector2Int position,
        Vector2Int direction,
        StepCell cell)
    {
        if (cell != StepCell.Open || state.DeadEndCount == 0)
        {
            return cell;
        }

        Vector2Int target = position + PlayerDirectionMapping.MovementToDeltaServer(direction);
        return ContainsDeadEnd(state, target) ? StepCell.DeadEnd : cell;
    }

    private static void RememberDeadEnd(PlayerStepSelectorState state, Vector2Int position)
    {
        if (ContainsDeadEnd(state, position))
        {
            return;
        }

        Vector2Int[] cells = state.DeadEndCells ??= new Vector2Int[DeadEndCapacity];
        if (state.DeadEndCount == cells.Length)
        {
            // За одно удержание тупиков больше, чем помещается: забываются старейшие.
            System.Array.Copy(cells, 1, cells, 0, cells.Length - 1);
            state.DeadEndCount--;
        }

        cells[state.DeadEndCount++] = position;
    }

    // Карта изменилась: тупик могли вскрыть. Клетка остаётся тупиком, лишь
    // пока обе клетки по осям намерения из неё закрыты — породой, гранью мира
    // или другим тупиком. Проход повторяется, пока что-то открывается: тупик
    // глубиной в две клетки держится на тупике глубиной в одну.
    private static void ForgetOpenedDeadEnds(
        PlayerStepSelectorState state,
        MovementIntent intent,
        IMapDataProvider mapDataProvider,
        IWorldDataStorage storage,
        long revision)
    {
        Vector2Int[]? cells = state.DeadEndCells;
        if (cells is null || state.DeadEndCount == 0 || state.DeadEndRevision == revision)
        {
            return;
        }

        state.DeadEndRevision = revision;
        Vector2Int primaryDelta = PlayerDirectionMapping.MovementToDeltaServer(intent.Primary);
        Vector2Int secondaryDelta = PlayerDirectionMapping.MovementToDeltaServer(intent.Secondary);
        bool forgot;
        do
        {
            forgot = false;
            for (int i = state.DeadEndCount - 1; i >= 0; i--)
            {
                Vector2Int cell = cells[i];
                if (IsClosedForDeadEnd(state, cell + primaryDelta, mapDataProvider, storage) &&
                    IsClosedForDeadEnd(state, cell + secondaryDelta, mapDataProvider, storage))
                {
                    continue;
                }

                state.DeadEndCount--;
                System.Array.Copy(cells, i + 1, cells, i, state.DeadEndCount - i);
                forgot = true;
            }
        }
        while (forgot);
    }

    private static bool IsClosedForDeadEnd(
        PlayerStepSelectorState state,
        Vector2Int cell,
        IMapDataProvider mapDataProvider,
        IWorldDataStorage storage)
    {
        if (ContainsDeadEnd(state, cell) ||
            !PlayerMovementValidator.IsWithinWorldBounds(cell, mapDataProvider.WorldWidth, mapDataProvider.WorldHeight))
        {
            return true;
        }

        // Неполученную клетку решает сервер: как в Classify, она не закрыта.
        return storage.CellLayer != null &&
            storage.TryGetCell(cell.x, cell.y, out CellType type) &&
            type is not (CellType.Unloaded or CellType.Pregener) &&
            !PlayerMovementValidator.IsPassable(type, mapDataProvider.GetCellConfig(type));
    }

    private static bool ContainsDeadEnd(PlayerStepSelectorState state, Vector2Int cell)
    {
        Vector2Int[]? cells = state.DeadEndCells;
        for (int i = 0; cells is not null && i < state.DeadEndCount; i++)
        {
            if (cells[i] == cell)
            {
                return true;
            }
        }

        return false;
    }

    private static Vector2Int? PlanDetour(
        PlayerStepSelectorState state,
        Vector2Int position,
        Vector2Int forwardA,
        Vector2Int forwardB,
        IMapDataProvider mapDataProvider,
        IWorldDataStorage storage)
    {
        if (!ObstacleDetourPlanner.TryPlanFirstStep(
                position,
                PlayerDirectionMapping.MovementToDeltaServer(forwardA),
                PlayerDirectionMapping.MovementToDeltaServer(forwardB),
                PlayerDirectionMapping.MovementToDeltaServer(state.LastDetourStep),
                state.DeadEndCells.AsSpan(0, state.DeadEndCount),
                storage,
                mapDataProvider,
                out Vector2Int serverStep))
        {
            state.LastDetourStep = Vector2Int.zero;
            return null;
        }

        var step = new Vector2Int(serverStep.x, -serverStep.y);
        state.LastDetourStep = step;
        return step;
    }

    private static StepCell Classify(
        Vector2Int position,
        Vector2Int direction,
        IMapDataProvider mapDataProvider,
        IWorldDataStorage storage,
        bool ignoreCollision)
    {
        Vector2Int target = position + PlayerDirectionMapping.MovementToDeltaServer(direction);
        if (!PlayerMovementValidator.IsWithinWorldBounds(target, mapDataProvider.WorldWidth, mapDataProvider.WorldHeight))
        {
            return StepCell.OutOfWorld;
        }

        // Неполученную клетку решает сервер: шаг туда уходит как есть.
        if (storage.CellLayer == null ||
            !storage.TryGetCell(target.x, target.y, out CellType cell) ||
            cell is CellType.Unloaded or CellType.Pregener)
        {
            return StepCell.Unknown;
        }

        return ignoreCollision || PlayerMovementValidator.IsPassable(cell, mapDataProvider.GetCellConfig(cell))
            ? StepCell.Open
            : StepCell.Solid;
    }
}
