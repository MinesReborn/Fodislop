#ifndef KERN_TERRAIN_CRUST_LIFE_INCLUDED
#define KERN_TERRAIN_CRUST_LIFE_INCLUDED

// Жизнь скальной коры — презентация видимого прохода для клиентского кода
// анимации KERN_TERRAIN_TYPE_ANIMATION_CLIENT_CRUST_LIFE. Поле материала этой
// анимации не знает: его альбедо остаётся снимком, не зависящим от времени.
//
// Требует TerrainCellHash из TerrainCellVariation.hlsl: подключается после
// TerrainCellData.hlsl.

// Дыхание — тёплый отблеск до этой добавки к альбедо (linear); дальше его
// умножает мировой свет, как сам альбедо. Только прибавка: темнее кора не становится.
static const float3 KERN_TERRAIN_CRUST_BREATH_ALBEDO = float3(0.016, 0.010, 0.005);

// Направление — радиан на клетку, темп — радиан в секунду: волна идёт со
// скоростью темп / |направление| клеток в секунду; две волны — в разные стороны.
static const float2 KERN_TERRAIN_CRUST_BREATH_DIRECTION_A = float2(0.21, -0.17);
static const float KERN_TERRAIN_CRUST_BREATH_TEMPO_A = 0.14;
static const float2 KERN_TERRAIN_CRUST_BREATH_DIRECTION_B = float2(-0.12, 0.10);
static const float KERN_TERRAIN_CRUST_BREATH_TEMPO_B = 0.09;

// Блик — на этой доле арт-пикселей (сайтов из 2^32: один на ~24 клетки), у сайта
// свой период и фаза. Бликует только светлый тексель — гравий, а не тёмная щель:
// яркость текселя — между этими границами.
static const uint KERN_TERRAIN_CRUST_GLINT_SITES = 175000u;
static const float2 KERN_TERRAIN_CRUST_GLINT_PERIOD_SECONDS = float2(9.0, 17.0);
static const float2 KERN_TERRAIN_CRUST_GLINT_PEBBLE_LUMINANCE = float2(0.045, 0.110);
static const float3 KERN_TERRAIN_CRUST_GLINT_ALBEDO = float3(0.85, 0.66, 0.45);

// 0..1: сколько отблеска в этой мировой точке сейчас.
float TerrainCrustBreath(float2 surfacePosition)
{
    // Центр арт-пикселя: волны не плывут внутри текселя.
    float2 pixelPosition = (floor(surfacePosition * KERN_TERRAIN_CELL_TEXELS) + 0.5) /
        KERN_TERRAIN_CELL_TEXELS;
    float waveA = sin(dot(pixelPosition, KERN_TERRAIN_CRUST_BREATH_DIRECTION_A) +
        _Time.y * KERN_TERRAIN_CRUST_BREATH_TEMPO_A);
    float waveB = sin(dot(pixelPosition, KERN_TERRAIN_CRUST_BREATH_DIRECTION_B) -
        _Time.y * KERN_TERRAIN_CRUST_BREATH_TEMPO_B);
    return 0.5 + 0.3 * waveA + 0.2 * waveB;
}

// 0..1: сила блика этого арт-пикселя сейчас.
float TerrainCrustGlint(float3 luminanceSource, float2 surfacePosition)
{
    int2 texel = (int2)floor(surfacePosition * KERN_TERRAIN_CELL_TEXELS);
    [branch]
    if (TerrainCellHash(texel.x, texel.y) >= KERN_TERRAIN_CRUST_GLINT_SITES)
    {
        return 0.0;
    }

    uint seed = TerrainCellHash(texel.x + 7919, texel.y - 104729);
    float period = lerp(
        KERN_TERRAIN_CRUST_GLINT_PERIOD_SECONDS.x,
        KERN_TERRAIN_CRUST_GLINT_PERIOD_SECONDS.y,
        (float)(seed & 0xFFFFu) / 65535.0);
    float phase = frac(_Time.y / period + (float)((seed >> 16) & 0xFFFFu) / 65535.0);
    // Короткая вспышка: подъём и спад — первые 11 % периода, остальное — покой.
    float flash = smoothstep(0.0, 0.04, phase) * (1.0 - smoothstep(0.04, 0.11, phase));
    float pebble = smoothstep(
        KERN_TERRAIN_CRUST_GLINT_PEBBLE_LUMINANCE.x,
        KERN_TERRAIN_CRUST_GLINT_PEBBLE_LUMINANCE.y,
        dot(luminanceSource, float3(0.299, 0.587, 0.114)));
    return flash * pebble;
}

float3 TerrainCrustLife(float3 baseColor, float3 luminanceSource, float2 surfacePosition)
{
    float breath = TerrainCrustBreath(surfacePosition);
    float glint = TerrainCrustGlint(luminanceSource, surfacePosition);
    return lerp(
        baseColor + KERN_TERRAIN_CRUST_BREATH_ALBEDO * breath,
        KERN_TERRAIN_CRUST_GLINT_ALBEDO,
        glint);
}

#endif
