#nullable enable

using System;
using Kern.Core.Interfaces;
using UnityEngine;
using UnityEngine.UIElements;

namespace Kern.UI.HUD;

// Красная вуаль критической глубины — порт redPad из декомпилированного
// клиента: пересечение порога даёт вспышку на весь экран (альфа 1), дальше
// свечение держится в пределах 0.01…0.51 тем сильнее, чем глубже порога.
// Сглаживание 0.9/0.1 за кадр привязано к 60 FPS и не зависит от частоты
// кадров. Порог присылает сервер (MaxDepthPacket); 0 — порог ещё не приходил,
// эффект выключен, как DEPTH=65000 по умолчанию в декомпилированном клиенте.
public sealed class PlayerHUDDepthOverlay
{
    private const float FlashAlpha = 1f;
    private const float SteadyAlphaFloor = 0.01f;
    private const float SteadyAlphaRange = 0.5f;
    private const float SteadyAlphaDepthScale = 0.01f;
    private const float SmoothingPerFrame = 0.9f;
    private const float ReferenceFps = 60f;
    private const float InvisibleAlpha = 1f / 255f;

    private readonly IPlayerStats _stats;
    private readonly ILocalPlayerState _localPlayerState;

    private VisualElement? _overlay;
    private float _alpha;
    private float _appliedAlpha = -1f;

    public PlayerHUDDepthOverlay(IPlayerStats stats, ILocalPlayerState localPlayerState)
    {
        _stats = stats;
        _localPlayerState = localPlayerState;
    }

    public void Initialize(VisualElement root)
    {
        _overlay = root.Q<VisualElement>("DepthRedOverlay") ??
            throw new InvalidOperationException("[PlayerHUD] DepthRedOverlay is missing from PlayerHUD.uxml.");
    }

    public void Tick(float deltaTime)
    {
        if (_overlay == null)
        {
            return;
        }

        float target = 0f;
        var player = _localPlayerState.Current;
        int threshold = _stats.MaxDepth;
        if (player != null && threshold > 0 && player.Position.y > threshold)
        {
            if (_alpha < SteadyAlphaFloor)
            {
                _alpha = FlashAlpha;
            }

            target = SteadyAlphaFloor
                + SteadyAlphaRange * Mathf.Min(SteadyAlphaDepthScale * (player.Position.y - threshold), 1f);
        }

        float smoothing = 1f - Mathf.Pow(SmoothingPerFrame, ReferenceFps * Mathf.Max(0f, deltaTime));
        _alpha = Mathf.Lerp(_alpha, target, smoothing);
        if (_alpha < InvisibleAlpha)
        {
            _alpha = 0f;
        }

        if (!Mathf.Approximately(_alpha, _appliedAlpha))
        {
            _appliedAlpha = _alpha;
            _overlay.style.opacity = _alpha;
        }
    }
}
