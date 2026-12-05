#nullable enable

using System;
using System.Collections.Generic;
using Kern.Core.Interfaces;
using Kern.Core.Models;
using MinesServer.Data;
using UnityEngine;

namespace Kern.Game.Player.Stats;
public sealed class PlayerStatsModel : IPlayerStats, IBatchAwareProcessor
{
    private readonly Dictionary<string, StatusLineEntry> _statusLines = new();

    public event Action? OnStatusLinesChanged;

    public IReadOnlyDictionary<string, StatusLineEntry> StatusLines => _statusLines;

    public void AddStatusLine(string tag, string[] text, Color color, byte blinkRate, long expiry)
    {
        tag ??= string.Empty;
        text ??= Array.Empty<string>();
        if (_statusLines.TryGetValue(tag, out StatusLineEntry existing) &&
            PlayerStatsChangeDetection.AreStatusEntriesEqual(existing, text, color, blinkRate, expiry))
        {
            return;
        }

        _statusLines[tag] = new StatusLineEntry((string[])text.Clone(), color, blinkRate, expiry);
        NotifyStatusLinesChanged();
        NotifyStatsChanged();
    }

    public void RemoveStatusLine(string tag)
    {
        if (_statusLines.Remove(tag))
        {
            NotifyStatusLinesChanged();
            NotifyStatsChanged();
        }
    }

    public void ClearStatusLines()
    {
        if (_statusLines.Count == 0)
        {
            return;
        }

        _statusLines.Clear();
        NotifyStatusLinesChanged();
        NotifyStatsChanged();
    }

    public bool IsReady => MaxHealth > 0 && BasketCapacity > 0 && !string.IsNullOrEmpty(Nickname) && _hasLevel;
    public string Nickname { get; private set; } = string.Empty;
    public uint PlayerId
    {
        get => _playerId;
        set
        {
            if (_playerId == value)
            {
                return;
            }

            _playerId = value;
            NotifyStatsChanged();
        }
    }
    public long Level { get; private set; }
    public int Health { get; private set; }
    public int MaxHealth { get; private set; }
    public float HealthPercent => MaxHealth > 0 ? (float)Health / MaxHealth : 0f;
    public long Money { get; private set; }
    public long Credits { get; private set; }
    public int GeologyCurrent { get; private set; }
    public int GeologyMax { get; private set; }
    public string GeologyText { get; private set; } = string.Empty;
    public uint BasketCapacity { get; private set; }
    public long[] BasketContents { get; private set; } = Array.Empty<long>();
    public int BasketMaxPercent { get; private set; }
    public int OnlinePlayers { get; private set; }
    public int OnlineProgrammator { get; private set; }
    public int ClanId { get; private set; }
    public int MaxDepth { get; private set; }
    public int CurrentDepth { get; private set; }

    public bool IsMissionActive { get; private set; }
    public string MissionTitle { get; private set; } = string.Empty;
    public string MissionDescription { get; private set; } = string.Empty;
    public long MissionProgress { get; private set; }
    public long MissionMaxProgress { get; private set; }
    public string MissionImageUri { get; private set; } = string.Empty;
    public ushort MissionImageWidth { get; private set; }
    public ushort MissionImageHeight { get; private set; }
    public Vector2Int? MissionArrowTarget { get; private set; }

    public event Action? OnStatsChanged;
    public event Action? OnHealthChanged;
    public event Action<int, int>? OnHealthUpdated;
    public event Action? OnCurrencyChanged;
    public event Action<long, long>? OnCurrencyUpdated;
    public event Action? OnGeologyChanged;
    public event Action? OnLevelChanged;
    public event Action? OnNicknameChanged;
    public event Action? OnBasketChanged;
    public event Action<SkillType, long, long>? OnSkillProgress;
    public event Action? OnMissionChanged;
    public event Action? OnMissionArrowChanged;

    private int _batchDepth;
    private uint _playerId;

    // Ноль — легитимный общий уровень: робот может остаться без умений (все
    // удалены в окне UP). Вход в мир ждёт сам пакет уровня, а не положительное
    // значение, иначе такой робот навсегда висит на «Получение позиций».
    private bool _hasLevel;

    private bool _hasPendingStatsChanged;
    private bool _hasPendingStatusLinesChanged;
    private PendingNotifications _pendingNotifications;
    private readonly Dictionary<SkillType, (long Current, long Max)> _pendingSkillProgress = new();

    [Flags]
    private enum PendingNotifications
    {
        None = 0,
        Health = 1 << 0,
        Currency = 1 << 1,
        Geology = 1 << 2,
        Level = 1 << 3,
        Nickname = 1 << 4,
        Basket = 1 << 5,
        Mission = 1 << 7,
        MissionArrow = 1 << 8,
    }

    public void BeginBatch()
    {
        _batchDepth++;
    }

    public void EndBatch()
    {
        if (_batchDepth <= 0)
        {
            return;
        }

        _batchDepth--;
        if (_batchDepth == 0)
        {
            if (_hasPendingStatusLinesChanged)
            {
                _hasPendingStatusLinesChanged = false;
                OnStatusLinesChanged?.Invoke();
            }

            if (_hasPendingStatsChanged)
            {
                _hasPendingStatsChanged = false;
                OnStatsChanged?.Invoke();
            }

            FlushPendingNotifications();
        }
    }

    private void Notify(PendingNotifications notification, Action? callback)
    {
        if (_batchDepth > 0)
        {
            _pendingNotifications |= notification;
            return;
        }

        callback?.Invoke();
    }

    private void FlushPendingNotifications()
    {
        PendingNotifications pending = _pendingNotifications;
        _pendingNotifications = PendingNotifications.None;
        if ((pending & PendingNotifications.Health) != 0)
        {
            OnHealthChanged?.Invoke();
            OnHealthUpdated?.Invoke(Health, MaxHealth);
        }

        if ((pending & PendingNotifications.Currency) != 0)
        {
            OnCurrencyChanged?.Invoke();
            OnCurrencyUpdated?.Invoke(Money, Credits);
        }

        if ((pending & PendingNotifications.Geology) != 0)
        {
            OnGeologyChanged?.Invoke();
        }

        if ((pending & PendingNotifications.Level) != 0)
        {
            OnLevelChanged?.Invoke();
        }

        if ((pending & PendingNotifications.Nickname) != 0)
        {
            OnNicknameChanged?.Invoke();
        }

        if ((pending & PendingNotifications.Basket) != 0)
        {
            OnBasketChanged?.Invoke();
        }

        if ((pending & PendingNotifications.Mission) != 0)
        {
            OnMissionChanged?.Invoke();
        }

        if ((pending & PendingNotifications.MissionArrow) != 0)
        {
            OnMissionArrowChanged?.Invoke();
        }

        foreach (KeyValuePair<SkillType, (long Current, long Max)> progress in _pendingSkillProgress)
        {
            OnSkillProgress?.Invoke(progress.Key, progress.Value.Current, progress.Value.Max);
        }

        _pendingSkillProgress.Clear();
    }

    private void NotifyStatsChanged()
    {
        if (_batchDepth > 0)
        {
            _hasPendingStatsChanged = true;
        }
        else
        {
            OnStatsChanged?.Invoke();
        }
    }

    private void NotifyStatusLinesChanged()
    {
        if (_batchDepth > 0)
        {
            _hasPendingStatusLinesChanged = true;
        }
        else
        {
            OnStatusLinesChanged?.Invoke();
        }
    }

    public void SetNickname(string nickname)
    {
        nickname ??= string.Empty;
        if (string.Equals(Nickname, nickname, StringComparison.Ordinal))
        {
            return;
        }

        Nickname = nickname;
        Notify(PendingNotifications.Nickname, OnNicknameChanged);
        NotifyStatsChanged();
    }

    public void SetLevel(long level)
    {
        _hasLevel = true;

        if (Level == level)
        {
            return;
        }

        Level = level;
        Notify(PendingNotifications.Level, OnLevelChanged);
        NotifyStatsChanged();
    }

    public void SetHealth(int current, int max)
    {
        if (Health == current && MaxHealth == max)
        {
            return;
        }

        Health = current;
        MaxHealth = max;
        if (_batchDepth > 0)
        {
            _pendingNotifications |= PendingNotifications.Health;
        }
        else
        {
            OnHealthChanged?.Invoke();
            OnHealthUpdated?.Invoke(current, max);
        }
        NotifyStatsChanged();
    }

    public void SetCurrency(long money, long credits)
    {
        if (Money == money && Credits == credits)
        {
            return;
        }

        Money = money;
        Credits = credits;
        if (_batchDepth > 0)
        {
            _pendingNotifications |= PendingNotifications.Currency;
        }
        else
        {
            OnCurrencyChanged?.Invoke();
            OnCurrencyUpdated?.Invoke(money, credits);
        }
        NotifyStatsChanged();
    }

    public void SetGeology(int current, int max, CellType cell, string text)
    {
        text ??= string.Empty;
        if (GeologyCurrent == current && GeologyMax == max &&
            string.Equals(GeologyText, text, StringComparison.Ordinal))
        {
            return;
        }

        GeologyCurrent = current;
        GeologyMax = max;
        GeologyText = text;
        Notify(PendingNotifications.Geology, OnGeologyChanged);
        NotifyStatsChanged();
    }

    public void SetBasket(uint capacity, long[] contents)
    {
        if (contents == null)
        {
            throw new ArgumentNullException(nameof(contents), "[PlayerStatsModel] Basket contents from server are null");
        }

        if (BasketCapacity == capacity && PlayerStatsChangeDetection.AreContentsEqual(BasketContents, contents))
        {
            return;
        }

        BasketCapacity = capacity;
        // Packet payload arrays are owned by the networking layer. Keep an
        // immutable snapshot so a reused/deserialized buffer cannot mutate
        // the model without raising OnBasketChanged.
        BasketContents = (long[])contents.Clone();
        int maxPct = 0;
        for (int i = 0; i < BasketContents.Length; i++)
        {
            int pct = capacity > 0 ? (int)(BasketContents[i] * 100 / capacity) : 0;
            if (pct > maxPct)
            {
                maxPct = pct;
            }
        }

        // Перегруз — реальное состояние корзины (содержимое больше базовой
        // ёмкости): индикатор груза красится зонами 100-114% и выше, поэтому
        // верхнего клампа нет — отсекаются только отрицательные значения.
        BasketMaxPercent = maxPct < 0 ? 0 : maxPct;
        Notify(PendingNotifications.Basket, OnBasketChanged);
        NotifyStatsChanged();
    }

    public void SetSkillProgress(SkillType skill, long current, long max)
    {
        if (_batchDepth > 0)
        {
            _pendingSkillProgress[skill] = (current, max);
        }
        else
        {
            OnSkillProgress?.Invoke(skill, current, max);
        }
    }

    public void SetOnline(int players, int programmator)
    {
        if (OnlinePlayers == players && OnlineProgrammator == programmator)
        {
            return;
        }

        OnlinePlayers = players;
        OnlineProgrammator = programmator;
        NotifyStatsChanged();
    }

    public void SetClanId(int clanId)
    {
        if (ClanId == clanId)
        {
            return;
        }

        ClanId = clanId;
        NotifyStatsChanged();
    }

    public void SetMaxDepth(int depth)
    {
        if (MaxDepth == depth)
        {
            return;
        }

        MaxDepth = depth;
        NotifyStatsChanged();
    }
    public void SetMission(
        string title,
        string description,
        long max,
        string imageUri = "",
        ushort imageWidth = 0,
        ushort imageHeight = 0)
    {
        title ??= string.Empty;
        description ??= string.Empty;
        imageUri ??= string.Empty;
        if (IsMissionActive && string.Equals(MissionTitle, title, StringComparison.Ordinal) &&
            string.Equals(MissionDescription, description, StringComparison.Ordinal) &&
            MissionMaxProgress == max && MissionProgress == 0 &&
            string.Equals(MissionImageUri, imageUri, StringComparison.Ordinal) &&
            MissionImageWidth == imageWidth && MissionImageHeight == imageHeight)
        {
            return;
        }

        IsMissionActive = true;
        MissionTitle = title;
        MissionDescription = description;
        MissionProgress = 0;
        MissionMaxProgress = max;
        MissionImageUri = imageUri;
        MissionImageWidth = imageWidth;
        MissionImageHeight = imageHeight;
        Notify(PendingNotifications.Mission, OnMissionChanged);
        NotifyStatsChanged();
    }

    public void SetMissionProgress(long current)
    {
        if (MissionProgress == current)
        {
            return;
        }

        MissionProgress = current;
        Notify(PendingNotifications.Mission, OnMissionChanged);
        NotifyStatsChanged();
    }

    public void SetMissionMaxProgress(long max)
    {
        if (MissionMaxProgress == max)
        {
            return;
        }

        MissionMaxProgress = max;
        Notify(PendingNotifications.Mission, OnMissionChanged);
        NotifyStatsChanged();
    }

    public void SetMissionArrow(ushort x, ushort y)
    {
        var target = new Vector2Int(x, y);
        if (MissionArrowTarget == target)
        {
            return;
        }

        MissionArrowTarget = target;
        Notify(PendingNotifications.MissionArrow, OnMissionArrowChanged);
    }

    public void ClearMission()
    {
        if (!IsMissionActive && string.IsNullOrEmpty(MissionTitle) &&
            string.IsNullOrEmpty(MissionDescription) && MissionProgress == 0 &&
            MissionMaxProgress == 0 && !MissionArrowTarget.HasValue &&
            string.IsNullOrEmpty(MissionImageUri))
        {
            return;
        }

        bool hadArrow = MissionArrowTarget.HasValue;
        IsMissionActive = false;
        MissionTitle = string.Empty;
        MissionDescription = string.Empty;
        MissionProgress = 0;
        MissionMaxProgress = 0;
        MissionImageUri = string.Empty;
        MissionImageWidth = 0;
        MissionImageHeight = 0;
        MissionArrowTarget = null;
        Notify(PendingNotifications.Mission, OnMissionChanged);
        if (hadArrow)
        {
            Notify(PendingNotifications.MissionArrow, OnMissionArrowChanged);
        }

        NotifyStatsChanged();
    }
}
