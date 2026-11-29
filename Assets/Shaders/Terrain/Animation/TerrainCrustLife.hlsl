#ifndef KERN_TERRAIN_CRUST_LIFE_INCLUDED
#define KERN_TERRAIN_CRUST_LIFE_INCLUDED

// Жизнь скальной коры — презентация видимого прохода для анимации
// KERN_TERRAIN_ANIMATION_TYPE_CRUSTLIFE. Поле материала этой
// анимации не знает: его альбедо остаётся снимком, не зависящим от времени.
//
// Требует KERN_TERRAIN_CELL_TEXELS из TerrainCellFormat.hlsl.
//
// Масштаб посчитан по листу RedRock.png в linear: среднее альбедо
// (0.075, 0.013, 0.009), светлая галька — от яркости 0.03. Оба слагаемых меняют
// только альбедо, а его умножает мировой свет: без света кора не светится, в
// блум не попадает — источник без glow-текселя начинается от яркости 1.5.

// Угли — тепло 0..1 в точке мира: 0.5 и две бегущие синусоиды. Наклон задан
// в радианах на клетку по осям мира, скорость — в радианах в секунду; вторая
// катится назад по времени и сдвинута по фазе, чтобы гребни не шли вместе.
// Полоса каждой — 2.2–2.4 клетки, период первой — около 8 секунд, второй —
// около 11, узор целиком повторяется через 78. Поле общее для всех клеток:
// соседние разгораются согласованно, а не каждая сама по себе.
static const float2 KERN_TERRAIN_CRUST_EMBER_FIRST_WAVE = float2(2.1, -1.5);
static const float KERN_TERRAIN_CRUST_EMBER_FIRST_AMPLITUDE = 0.31;
static const float KERN_TERRAIN_CRUST_EMBER_FIRST_SPEED = 0.8;
static const float2 KERN_TERRAIN_CRUST_EMBER_SECOND_WAVE = float2(-1.3, 2.5);
static const float KERN_TERRAIN_CRUST_EMBER_SECOND_AMPLITUDE = 0.19;
static const float KERN_TERRAIN_CRUST_EMBER_SECOND_SPEED = 0.56;
static const float KERN_TERRAIN_CRUST_EMBER_SECOND_PHASE = 1.7;

// Тепло умножает альбедо: на нуле — 1 − сила, на единице — 1 + сила.
static const float KERN_TERRAIN_CRUST_EMBER_GAIN = 0.55;

// Разгорается только светлый тексель: яркость между границами. Тепло в
// квадрате умножает этот цвет (linear) — отблеск углей поверх альбедо.
static const float2 KERN_TERRAIN_CRUST_EMBER_PEBBLE_LUMINANCE = float2(0.03, 0.12);
static const float3 KERN_TERRAIN_CRUST_EMBER_COLOR = float3(0.2, 0.065, 0.02);

// 0..1: тепло этого арт-пикселя сейчас.
float TerrainCrustHeat(float2 surfacePosition)
{
    // Центр арт-пикселя: внутри текселя поле не меняется, сетка остаётся чистой.
    float2 texelCenter = (floor(surfacePosition * KERN_TERRAIN_CELL_TEXELS) + 0.5) /
        KERN_TERRAIN_CELL_TEXELS;
    float first = sin(dot(texelCenter, KERN_TERRAIN_CRUST_EMBER_FIRST_WAVE) +
        KERN_TERRAIN_CRUST_EMBER_FIRST_SPEED * _Time.y);
    float second = sin(dot(texelCenter, KERN_TERRAIN_CRUST_EMBER_SECOND_WAVE) -
        KERN_TERRAIN_CRUST_EMBER_SECOND_SPEED * _Time.y + KERN_TERRAIN_CRUST_EMBER_SECOND_PHASE);
    return 0.5 +
        KERN_TERRAIN_CRUST_EMBER_FIRST_AMPLITUDE * first +
        KERN_TERRAIN_CRUST_EMBER_SECOND_AMPLITUDE * second;
}

float3 TerrainCrustLife(float3 baseColor, float3 luminanceSource, float2 surfacePosition)
{
    float heat = TerrainCrustHeat(surfacePosition);
    float ember = smoothstep(
        KERN_TERRAIN_CRUST_EMBER_PEBBLE_LUMINANCE.x,
        KERN_TERRAIN_CRUST_EMBER_PEBBLE_LUMINANCE.y,
        dot(luminanceSource, float3(0.2126, 0.7152, 0.0722)));
    return baseColor * (1.0 + KERN_TERRAIN_CRUST_EMBER_GAIN * (heat - 0.5) * 2.0) +
        KERN_TERRAIN_CRUST_EMBER_COLOR * (heat * heat * ember);
}

#endif
