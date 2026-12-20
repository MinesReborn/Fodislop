#nullable enable

using System;
using Kern.Core;
using Kern.Rendering;

namespace Kern.Core.Interfaces;
public interface IClientConfigManager
{
    ClientConfig Config { get; }

    /// <summary>Выстреливает после применения любого обновления конфига
    /// (UpdateSection/UpdateAndSave/UpdatePostProcessAndSave): in-memory
    /// Config уже изменён, диск может отстать (SaveDeferred). Подписчики
    /// перечитывают то, что им важно (бейджи клавиш HUD и т.п.).</summary>
    event Action? Changed;
    string ConfigFilePath { get; }
    GraphicsPreset SelectedGraphicsPreset { get; }
    void SelectGraphicsPreset(GraphicsPreset preset);

    /// <example>
    /// <c>UpdateSection(config =&gt; config.Audio, audio =&gt; audio.MasterVolume = value);</c>
    /// </example>
    void UpdateSection<TSection>(Func<ClientConfig, TSection> select, Action<TSection> update)
        where TSection : class, new();

    void UpdatePostProcessAndSave(Action<ClientConfig> update);
    void UpdateAndSave(Action<ClientConfig> update);
    void Load();

    void Save();

    void SaveDeferred();

    void EnsureInitialized();
}
