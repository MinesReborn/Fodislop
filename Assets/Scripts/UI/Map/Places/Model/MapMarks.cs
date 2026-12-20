#nullable enable

using System;
using System.Collections.Generic;
using UnityEngine;

namespace Kern.UI.Map;

/// <summary>Одна метка игрока на карте: клетка, имя и цвет из палитры темы. Пишется в файл через JsonUtility.</summary>
[Serializable]
public sealed class MapMark : IEquatable<MapMark>
{
    public int Id;
    public int X;
    public int Y;
    public string Name = string.Empty;
    public byte ColorIndex;

    public MapMark()
    {
    }

    public MapMark(int id, int x, int y, string name, byte colorIndex)
    {
        Id = id;
        X = x;
        Y = y;
        Name = name;
        ColorIndex = colorIndex;
    }

    public bool Equals(MapMark? other) =>
        other != null &&
        Id == other.Id && X == other.X && Y == other.Y &&
        Name == other.Name && ColorIndex == other.ColorIndex;

    public override bool Equals(object? obj) => Equals(obj as MapMark);

    public override int GetHashCode() => HashCode.Combine(Id, X, Y, Name, ColorIndex);

    public override string ToString() => $"{Name} ({X}:{Y})";
}

/// <summary>
/// Метки игрока на карте мира: сколько угодно, с именем и цветом. Чистая модель без UI:
/// добавление, переименование, смена цвета, перенос, удаление и событие изменения. Файлом
/// ведает <see cref="MapMarksFile"/>, слоем на карте — панель.
/// </summary>
public sealed class MapMarks
{
    public const int MaxMarks = 64;
    public const int PaletteSize = 8;

    private readonly List<MapMark> _ordered = new();
    private int _nextId = 1;

    public event Action? Changed;

    /// <summary>Метки в порядке добавления.</summary>
    public IReadOnlyList<MapMark> Marks => _ordered;

    public MapMark? Find(int id)
    {
        foreach (MapMark mark in _ordered)
        {
            if (mark.Id == id)
            {
                return mark;
            }
        }

        return null;
    }

    /// <param name="name">Имя метки; пустое заменяется запасным.</param>
    /// <param name="fallbackName">Локализованное имя по умолчанию («Метка N»).</param>
    public MapMark Add(int x, int y, string name, byte colorIndex, string fallbackName)
    {
        if (_ordered.Count >= MaxMarks)
        {
            throw new InvalidOperationException($"[MapMarks] At most {MaxMarks} marks are allowed.");
        }

        var mark = new MapMark(
            _nextId++,
            x,
            y,
            string.IsNullOrWhiteSpace(name) ? fallbackName : name.Trim(),
            NormalizeColor(colorIndex));
        _ordered.Add(mark);
        Changed?.Invoke();
        return mark;
    }

    public void Rename(int id, string name)
    {
        MapMark? mark = Find(id);
        if (mark == null || string.IsNullOrWhiteSpace(name) || name.Trim() == mark.Name)
        {
            return;
        }

        mark.Name = name.Trim();
        Changed?.Invoke();
    }

    public void SetColor(int id, byte colorIndex)
    {
        MapMark? mark = Find(id);
        byte normalized = NormalizeColor(colorIndex);
        if (mark == null || normalized == mark.ColorIndex)
        {
            return;
        }

        mark.ColorIndex = normalized;
        Changed?.Invoke();
    }

    public void Move(int id, int x, int y)
    {
        MapMark? mark = Find(id);
        if (mark == null || (mark.X == x && mark.Y == y))
        {
            return;
        }

        mark.X = x;
        mark.Y = y;
        Changed?.Invoke();
    }

    public bool Remove(int id)
    {
        MapMark? mark = Find(id);
        if (mark == null)
        {
            return false;
        }

        _ordered.Remove(mark);
        Changed?.Invoke();
        return true;
    }

    public void Clear()
    {
        if (_ordered.Count == 0)
        {
            return;
        }

        _ordered.Clear();
        Changed?.Invoke();
    }

    /// <summary>Загружает сохранённые метки, заменяя текущие. Идентификаторы выдаются заново:
    /// файл — данные, а не часть модели. Пустые имена заменяются запасными с порядковым номером.</summary>
    public void Load(IEnumerable<MapMark> saved, string fallbackNameFormat)
    {
        _ordered.Clear();
        _nextId = 1;
        foreach (MapMark mark in saved)
        {
            if (_ordered.Count >= MaxMarks)
            {
                break;
            }

            string name = string.IsNullOrWhiteSpace(mark.Name)
                ? FormatName(fallbackNameFormat, _ordered.Count + 1)
                : mark.Name;
            _ordered.Add(new MapMark(_nextId++, mark.X, mark.Y, name, NormalizeColor(mark.ColorIndex)));
        }

        Changed?.Invoke();
    }

    /// <summary>«Метка 3» по локализованному шаблону «Метка {0}».</summary>
    public static string FormatName(string fallbackNameFormat, int ordinal) =>
        string.Format(System.Globalization.CultureInfo.InvariantCulture, fallbackNameFormat, ordinal);

    /// <summary>Следующее свободное имя по умолчанию — «Метка N», где N — число меток плюс один.</summary>
    public string NextDefaultName(string fallbackNameFormat) =>
        FormatName(fallbackNameFormat, _ordered.Count + 1);

    /// <summary>Цвет вне палитры приводится к крайнему допустимому.</summary>
    public static byte NormalizeColor(byte colorIndex) =>
        (byte)Math.Clamp((int)colorIndex, 0, PaletteSize - 1);
}
