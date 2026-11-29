#nullable enable

using Kern.Core;
using UnityEngine;

namespace Kern.Game;

public static class WorldRenderConfigHolder
{
    public const float SpriteAlphaCull = 0.003f;
    public const float GlowFieldThreshold = 0.05f;

    // Доля альбедо, которая уходит в glow-поле как эмиссия спрайта. Полное
    // альбедо транспорт умножал на GlowScale = 12, и здания засвечивали себя,
    // игроков и эффекты. С блумом и 0.25 (≈3× альбедо) белые грани пака шли в 2.4
    // выше порога — большое гало и пересвет земли рядом. 0.12 даёт в поле
    // ≈1.4× альбедо: белые грани на уровне бумаги, гало мягкое.
    public const float EntityGlowEmission = 0.12f;
    public const float SurfaceFieldThreshold = 0.05f;
}
