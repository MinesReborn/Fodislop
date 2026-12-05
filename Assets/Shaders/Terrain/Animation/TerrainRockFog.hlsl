#ifndef KERN_TERRAIN_ROCK_FOG_INCLUDED
#define KERN_TERRAIN_ROCK_FOG_INCLUDED

// Туман скалы — презентация видимого прохода для клеток с флагом clientFog в
// строке типа. Это область, а не тип породы: туман лежит там, где клетка с
// флагом ушла от открытого грунта (загруженные клетки без clientFog:
// выкопанный грунт, пол, дороги и любая другая порода) дальше edge.x клеток.
// Порода без флага
// тумана не носит и кромку тумана от себя отодвигает: к ней туман не подходит
// вплотную. В полосе у грунта порода видна как есть — что красноскал, что
// черноскал; дальше масса чернеет по широкой мягкой кромке (edge.y клеток,
// как туман войны в Mindustry), и кромку медленно колышет шум. Клетка без
// clientFogVisibility гаснет в чёрное, с ним остаётся тёмным силуэтом; целиком
// блоки туман не прячет и ореолов вокруг них не рисует.
//
// Темнота — это непрогруженное. Порода под сплошным туманом чёрная, поэтому
// клиент её и не получает (круг прогруза, WorldLoadPolicy): незагруженная
// клетка (тип 0) закрывается чёрным тем же ранним выходом — слово сплошного
// тумана ей собирает вершинная стадия (TerrainCellVertexLoader.hlsl) — и не
// считается грунтом (TerrainCellData.IsOpenGround): грунтом она рвала бы
// кромку у края прогруза.
//
// Расстояние до грунта вершина отдаёт словом FogData в animData.w
// (TerrainCellFormat.hlsl, TerrainFogGroundDistance): по углам квада, в 1/16
// клетки; интерполяция ведёт его по кваду.
//
// Свет клетки кромка гасит геометрически — вдвое на ступень, до нуля под
// сплошным туманом (TerrainRockFogVisibility). Глаз и HDR-выход меряют свет
// логарифмически: линейное по свету погасание почти всё занимает в яркой
// части, а у чёрного сваливается в него за долю клетки — кромка читается
// обрывом. Равные ступени света дают ровный туман по всей ширине кромки.
//
// Поле материалов эту презентацию не знает: его альбедо остаётся снимком
// породы.
//
// Требует TerrainCellFormat.hlsl, TerrainGeometryContract.hlsl и
// TerrainCellVariation.hlsl (хэш клетки). Кромку передаёт видимый проход
// свойством _RockFogEdge материала (TerrainMaterialCBuffer.hlsl):
//   x — где от грунта туман начинается (клетки), y — ширина перехода (клетки),
//   z — масштаб времени, w — ступени плотности (0 — плавно).
// Сплошной туман — не ближе x + y + размах шума; дальше KERN_TERRAIN_FOG_FAR_CELLS
// вершина грунта уже не ищет, поэтому сумма не должна её превышать.

// Размах шума кромки, клетки: на столько плотный туман продвигается к грунту
// и отступает от него. Полоса перехода широкая: чтобы движение кромки было
// в ней видно, шум берёт заметную её долю.
static const float KERN_TERRAIN_ROCK_FOG_NOISE_CELLS = 0.6;

// Шум — value noise на целой решётке. База решётки — мировая клетка, поэтому
// узлы точны на любом краю мира; арт-пиксель (1/32 клетки) — единица рисунка,
// как у текселей террейна. Узлы — раз в клетку и три на клетку: кромку ведёт
// крупная волна, мелкая лишь разрыхляет её; более частая рвала бы мягкий
// переход на зазубрины.
static const int KERN_TERRAIN_ROCK_FOG_COARSE_FREQUENCY = 1;
static const int KERN_TERRAIN_ROCK_FOG_FINE_FREQUENCY = 3;

// Каждая октава обходит небольшой круг в своей решётке: сдвиг ограничен,
// рисунок возвращается, и точность float не тает со временем игры. Вторая
// катится назад и несоизмерима с первой по скорости.
static const float KERN_TERRAIN_ROCK_FOG_COARSE_RADIUS = 0.7;
static const float KERN_TERRAIN_ROCK_FOG_COARSE_ANGULAR_SPEED = 0.24;
static const float KERN_TERRAIN_ROCK_FOG_FINE_RADIUS = 1.1;
static const float KERN_TERRAIN_ROCK_FOG_FINE_ANGULAR_SPEED = -0.39;
static const float KERN_TERRAIN_ROCK_FOG_FINE_PHASE = 1.3;
static const float KERN_TERRAIN_ROCK_FOG_FINE_WEIGHT = 0.38;

// Сумма двух октав держится около 0.5 ± 0.1: усиление возвращает кромке
// полный размах шума.
static const float KERN_TERRAIN_ROCK_FOG_NOISE_GAIN = 2.2;

// Сколько раз свет клетки падает вдвое от начала кромки до сплошного тумана.
// Восемь-девять вдвое — весь путь от породы до чёрного любого экрана: свет
// гаснет до нуля, и чёрный раннего выхода непрозрачной грани — ровно тот
// цвет, что дал бы расчёт.
static const float KERN_TERRAIN_ROCK_FOG_HALVINGS = 9.0;

// Расстояние до открытого грунта в клетках из слова FogData вершины.
float TerrainRockFogDistance(float fogData)
{
    return (fogData - 128.0 * floor((fogData + 0.5) * (1.0 / 128.0))) *
        (1.0 / KERN_TERRAIN_FOG_DISTANCE_SCALE);
}

// Сплошной туман: при любом положении шума точка дальше кромки.
bool TerrainRockFogIsSolid(float distance, float4 edge)
{
    return distance >= edge.x + edge.y + KERN_TERRAIN_ROCK_FOG_NOISE_CELLS;
}

// Арт-пиксель точки. Точка за пределами клетки (смещённый носитель)
// считается на её краю.
float2 TerrainRockFogPixel(float2 cellPosition)
{
    return QuantizeTerrainPixelCenter(clamp(cellPosition, 0.0, 1.0));
}

// Значение шума в узле решётки: хэш клетки от координат узла.
float TerrainRockFogHash(int2 node)
{
    return (float)(TerrainCellHash(node.x, node.y) >> 8) * (1.0 / 16777216.0);
}

// Одна октава: frequency узлов на клетку, drift — сдвиг решётки в узлах.
float TerrainRockFogNoise(int2 cell, float2 pixel, int frequency, float2 drift)
{
    float2 local = pixel * (float)frequency + drift;
    int2 offset = (int2)floor(local);
    int2 node = cell * frequency + offset;
    float2 weight = local - (float2)offset;
    weight = weight * weight * (3.0 - 2.0 * weight);
    float lower = lerp(
        TerrainRockFogHash(node),
        TerrainRockFogHash(node + int2(1, 0)),
        weight.x);
    float upper = lerp(
        TerrainRockFogHash(node + int2(0, 1)),
        TerrainRockFogHash(node + int2(1, 1)),
        weight.x);
    return lerp(lower, upper, weight.y);
}

// Плотность тумана 0..1 в точке. distance — до ближайшего открытого грунта,
// клетки; cell — мировая клетка: x — столбец, y — строка вверх, как
// cellPosition; time — секунды.
float TerrainRockFogDensity(
    float distance,
    float2 cellPosition,
    int2 cell,
    float time,
    float4 edge)
{
    if (distance >= edge.x + edge.y + KERN_TERRAIN_ROCK_FOG_NOISE_CELLS)
    {
        return 1.0;
    }

    float2 pixel = TerrainRockFogPixel(cellPosition);
    float phase = time * edge.z;
    float coarseAngle = phase * KERN_TERRAIN_ROCK_FOG_COARSE_ANGULAR_SPEED;
    float fineAngle = phase * KERN_TERRAIN_ROCK_FOG_FINE_ANGULAR_SPEED + KERN_TERRAIN_ROCK_FOG_FINE_PHASE;
    float2 coarseDrift = float2(cos(coarseAngle), sin(coarseAngle)) * KERN_TERRAIN_ROCK_FOG_COARSE_RADIUS;
    float2 fineDrift = float2(cos(fineAngle), sin(fineAngle)) * KERN_TERRAIN_ROCK_FOG_FINE_RADIUS;
    float noise = lerp(
        TerrainRockFogNoise(cell, pixel, KERN_TERRAIN_ROCK_FOG_COARSE_FREQUENCY, coarseDrift),
        TerrainRockFogNoise(cell, pixel, KERN_TERRAIN_ROCK_FOG_FINE_FREQUENCY, fineDrift),
        KERN_TERRAIN_ROCK_FOG_FINE_WEIGHT);
    float wobble = (noise - 0.5) * KERN_TERRAIN_ROCK_FOG_NOISE_GAIN * KERN_TERRAIN_ROCK_FOG_NOISE_CELLS;
    float reach = saturate((distance - wobble - edge.x) / max(edge.y, 0.0001));
    float density = reach * reach * (3.0 - 2.0 * reach);
    return edge.w > 0.5 ? floor(density * edge.w) / edge.w : density;
}

// Доля света клетки, что доходит до глаза сквозь туман плотности density
// (TerrainRockFogDensity): единица у начала кромки, KERN_TERRAIN_ROCK_FOG_HALVINGS
// раз вдвое до нуля под сплошным. keep — доля света, остающаяся под сплошным
// туманом: 0 — клетка гаснет в чёрное, иначе остаётся тёмным силуэтом.
float TerrainRockFogVisibility(float density, float keep)
{
    float solid = exp2(-KERN_TERRAIN_ROCK_FOG_HALVINGS);
    float light = saturate(
        (exp2(-KERN_TERRAIN_ROCK_FOG_HALVINGS * density) - solid) * (1.0 / (1.0 - solid)));
    return keep + (1.0 - keep) * light;
}

#endif // KERN_TERRAIN_ROCK_FOG_INCLUDED
