#ifndef KERN_TERRAIN_CELL_VERTEX_LOADER_INCLUDED
#define KERN_TERRAIN_CELL_VERTEX_LOADER_INCLUDED

// Считает ли проход слово тумана, он решает сам — до включения: #if в теле
// LoadTerrainCellVertex читает макрос в точке включения файла. Не решивший
// проход не компилируется: молча получить слово тумана нулём он не может.
#ifndef KERN_TERRAIN_RESOLVE_ROCK_FOG
#error Define KERN_TERRAIN_RESOLVE_ROCK_FOG (0 or 1) before including TerrainCellData.hlsl
#endif

// Расстояние от угла клетки до ближайшего открытого грунта — поле distance
// слова FogData (TerrainCellFormat.hlsl): в 1/16 клетки, не дальше
// KERN_TERRAIN_FOG_FAR_CELLS. Грунт берётся из маски _TerrainOpenBlocks по
// квадрату KERN_TERRAIN_FOG_REACH_CELLS клеток в каждую сторону от угла.
//
// window — клетка в координатах окна маски: кольцо без шва, столбец и строка 0
// — кайма слева и снизу. За краем окна данных нет — клетка за ним не грунт.
//
// Зазор до клетки грунта — по осям: ноль, когда квадрат грунта перекрывает
// угол по этой оси, иначе расстояние между краями. Строка, чей вертикальный
// зазор уже не меньше лучшего найденного, пропускается; в строке обходятся
// только биты грунта — от младшего установленного, без перебора нулей.
uint TerrainFogGroundDistance(int2 window, int2 corner)
{
    int width = (int)round(_TerrainCellGridSize.x);
    int height = (int)round(_TerrainCellGridSize.y);
    int rowFirst = window.y + corner.y - KERN_TERRAIN_FOG_REACH_CELLS;
    int rowLast = rowFirst + KERN_TERRAIN_FOG_REACH_CELLS * 2 - 1;
    int columnFirst = window.x + corner.x - KERN_TERRAIN_FOG_REACH_CELLS;
    int columnLast = columnFirst + KERN_TERRAIN_FOG_REACH_CELLS * 2 - 1;
    rowFirst = rowFirst < 0 ? 0 : rowFirst;
    columnFirst = columnFirst < 0 ? 0 : columnFirst;
    rowLast = rowLast > height - 1 ? height - 1 : rowLast;
    columnLast = columnLast > width - 1 ? width - 1 : columnLast;

    // Лучший зазор по осям; его квадрат длины сравнивается без корня.
    float2 bestGap = float2(KERN_TERRAIN_FOG_FAR_CELLS, 0.0);
    // Индексы блоков беззнаковые: после усечения квадратом окна они неотрицательны,
    // и деление на степень двойки обходится без медленного целочисленного деления.
    uint blockColumns = ((uint)width + KERN_TERRAIN_OPEN_BLOCK_COLUMNS - 1) / KERN_TERRAIN_OPEN_BLOCK_COLUMNS;
    uint rowBlockFirst = (uint)rowFirst / KERN_TERRAIN_OPEN_BLOCK_ROWS;
    uint rowBlockLast = (uint)rowLast / KERN_TERRAIN_OPEN_BLOCK_ROWS;
    uint columnBlockFirst = (uint)columnFirst / KERN_TERRAIN_OPEN_BLOCK_COLUMNS;
    uint columnBlockLast = (uint)columnLast / KERN_TERRAIN_OPEN_BLOCK_COLUMNS;
    [loop]
    for (uint rowBlock = rowBlockFirst; rowBlock <= rowBlockLast; rowBlock++)
    {
        [loop]
        for (uint columnBlock = columnBlockFirst; columnBlock <= columnBlockLast; columnBlock++)
        {
            uint4 block = _TerrainOpenBlocks[rowBlock * blockColumns + columnBlock];
            uint lanes[4] = { block.x, block.y, block.z, block.w };
            // Столбцы квадрата поиска внутри этого блока — маска его битов.
            int columnBase = (int)(columnBlock * KERN_TERRAIN_OPEN_BLOCK_COLUMNS);
            int blockFirst = columnFirst > columnBase ? columnFirst : columnBase;
            int blockLast = columnLast < columnBase + KERN_TERRAIN_OPEN_BLOCK_COLUMNS
                ? columnLast
                : columnBase + KERN_TERRAIN_OPEN_BLOCK_COLUMNS - 1;
            uint bitFirst = (uint)(blockFirst - columnBase);
            uint bitLast = (uint)(blockLast - columnBase);
            uint columnMask = (((1u << bitLast) << 1u) - 1u) & ~((1u << bitFirst) - 1u);
            [unroll]
            for (int lane = 0; lane < 4; lane++)
            {
                [unroll]
                for (int tier = 0; tier < 2; tier++)
                {
                    int row = (int)(rowBlock * KERN_TERRAIN_OPEN_BLOCK_ROWS) + lane * 2 + tier;
                    if (row < rowFirst || row > rowLast)
                    {
                        continue;
                    }

                    float gapY = (float)(row - window.y) + 0.5 - (float)corner.y;
                    gapY = max(gapY < 0.0 ? -gapY : gapY, 0.5) - 0.5;
                    if (gapY * gapY >= dot(bestGap, bestGap))
                    {
                        continue;
                    }

                    uint bits = (lanes[lane] >> (tier * 16)) & columnMask;
                    [loop]
                    while (bits != 0u)
                    {
                        float gapX = (float)(columnBase + (int)firstbitlow(bits) - window.x) + 0.5 - (float)corner.x;
                        bits &= bits - 1u;
                        gapX = max(gapX < 0.0 ? -gapX : gapX, 0.5) - 0.5;
                        float2 gap = float2(gapX, gapY);
                        if (dot(gap, gap) < dot(bestGap, bestGap))
                        {
                            bestGap = gap;
                        }
                    }
                }
            }
        }
    }

    return round(length(bestGap) * KERN_TERRAIN_FOG_DISTANCE_SCALE);
}

TerrainCellVertex LoadTerrainCellVertex(
    float3 address,
    float2 cornerBase,
    bool retainBackground)
{
    TerrainCellVertex v = (TerrainCellVertex)0;
    // Слой 2 — накладка дверей: передний план, адрес уже в сетке, смещение
    // видимого окна к нему не прибавляется (меш накладки собран по сетке).
    int layer = (int)round(address.z);
    bool overlay = layer == 2;
    int x = (int)round(address.x) + (overlay ? 0 : (int)round(_TerrainCellViewOffset.x));
    int y = (int)round(address.y) + (overlay ? 0 : (int)round(_TerrainCellViewOffset.y));
    layer = overlay ? 1 : layer;
    int2 cornerStep = (int2)round(cornerBase);
    int corner = cornerStep.y == 0
        ? (cornerStep.x == 0 ? 0 : 1)
        : (cornerStep.x == 1 ? 2 : 3);
    int2 origin = (int2)round(_TerrainCellOrigin.xy);
    int gridX = origin.x + x;
    int unityY = origin.y + y;
    bool foreground = layer > 0;
    v.layer = layer;
    v.atlasIndex = -1.0;

    // Незагруженная клетка идёт квадом-носителем строки Unloaded: экранному
    // проходу нужно закрыть её чёрным (слово тумана ниже), диагностическим
    // видам поверхности — показать заглушку. Носитель доходит и до кромки
    // волнистого соседа (смещение геометрии ниже): темнота не оставляет щелей.
    uint cell = TerrainLoadCell(gridX, unityY);
    uint foregroundType = TerrainCellType(cell);

    // Верхняя граница мира — отдельная сцена, а не клетки RedRock.
    if (foregroundType == 0u && unityY >= (int)round(_TerrainCellOrigin.z))
    {
        return v;
    }

    // An unloaded cell has no background layer. Its foreground placeholder
    // is handled below; resolving an underfill here paints through missing data.
    if (foregroundType == 0u && !foreground)
    {
        return v;
    }

    // Соседи и признаки их передних типов читаются ровно по разу: всё
    // ниже — узлы, маски, кайма, перекрытие, изгибы — берёт их отсюда.
    uint neighbours[8];
    TerrainTypeRow neighbourRows[8];
    [unroll]
    for (int n = 0; n < 8; n++)
    {
        neighbours[n] = TerrainLoadCell(gridX + KERN_TERRAIN_NEIGHBOUR_X[n], unityY + KERN_TERRAIN_NEIGHBOUR_Y[n]);
        neighbourRows[n] = TerrainTypeRowOf(TerrainCellType(neighbours[n]));
    }

    TerrainTypeRow foregroundRow = TerrainTypeRowOf(foregroundType);
    bool foregroundIsBackground = TerrainTypeIsBackground(foregroundRow);
    bool foregroundCause = TerrainTypeWavy(foregroundRow);
    // Фон рисуется собственным типом клетки; под передним планом лежит
    // голос фоновых соседей (TerrainTypeUnderVoted): окружающий пол — дорога,
    // грунт, песок — продолжается по краям и углам блока, как до чистки
    // BackgroundFloodFill. Без фоновых соседей — глобальная подложка.
    uint layerType = foreground
        ? (foregroundIsBackground ? 0u : foregroundType)
        : TerrainTypeUnderVoted(foregroundType, foregroundRow, neighbours, neighbourRows);

    bool unloaded = foreground && foregroundType == 0u;
    if (layerType == 0u && !unloaded)
    {
        return v;
    }

    TerrainTypeRow row = TerrainTypeRowOf(layerType);
    v.reliefGroup = TerrainTypeReliefGroup(row);

    // Смещение геометрии применяется только к переднему плану. В фоновом
    // проходе оно нужно лишь для проверки, закрывает ли передний план фон.
    float4 geometryX = float4(0.0, 1.0, 1.0, 0.0);
    float4 geometryY = float4(0.0, 0.0, 1.0, 1.0);
    bool foregroundAnchored = false;
    // Узел — левый нижний угол клетки; клетки вокруг него: tl, tr, bl, br.
    TerrainTypeRow leftRow = neighbourRows[KERN_TERRAIN_LEFT];
    TerrainTypeRow rightRow = neighbourRows[KERN_TERRAIN_RIGHT];
    bool leftWavy = TerrainTypeWavy(leftRow);
    bool rightWavy = TerrainTypeWavy(rightRow);
    // Носитель темноты идёт за узлами, только когда с боку волнистый сосед:
    // иначе его углы на месте, и узлы считать незачем.
    bool carrierFollows = unloaded && (leftWavy || rightWavy);
    if (foregroundCause || carrierFollows)
    {
        TerrainTypeRow top = neighbourRows[KERN_TERRAIN_TOP];
        TerrainTypeRow bottom = neighbourRows[KERN_TERRAIN_BOTTOM];
        float2 node00 = TerrainNodeCells(TerrainNode(gridX, unityY,
            leftRow, foregroundRow, neighbourRows[KERN_TERRAIN_BOTTOM_LEFT], bottom));
        float2 node10 = TerrainNodeCells(TerrainNode(gridX + 1, unityY,
            foregroundRow, rightRow, bottom, neighbourRows[KERN_TERRAIN_BOTTOM_RIGHT]));
        float2 node11 = TerrainNodeCells(TerrainNode(gridX + 1, unityY + 1,
            top, neighbourRows[KERN_TERRAIN_TOP_RIGHT], foregroundRow, rightRow));
        float2 node01 = TerrainNodeCells(TerrainNode(gridX, unityY + 1,
            neighbourRows[KERN_TERRAIN_TOP_LEFT], top, leftRow, foregroundRow));
        foregroundAnchored =
            any(node00 != float2(0.0, 0.0)) ||
            any(node10 != float2(0.0, 0.0)) ||
            any(node11 != float2(0.0, 0.0)) ||
            any(node01 != float2(0.0, 0.0));
        if (foreground && foregroundCause)
        {
            geometryX += float4(node00.x, node10.x, node11.x, node01.x);
            geometryY += float4(node00.y, node10.y, node11.y, node01.y);
        }
        else if (carrierFollows)
        {
            // Темнота — сама эта клетка, и носитель закрывает всю полосу до
            // кромки волнистого соседа. Его кромка отступает от податливой
            // (Pliant) клетки в свою сторону (TerrainNode: ctl && cbl,
            // ctr && cbr и одиночные) — до четверти клетки, — и в полосе под
            // ней открывалась подложка без тумана: светлая линия вдоль края
            // прогруза. Своих узлов у носителя нет: углы с боку волнистого
            // соседа — общие с его кромкой узлы, обе координаты. У торца стены
            // узел уходит и по высоте, и кромка соседа наклонена иначе, чем у
            // носителя с углами на своих строках, — между ними оставалась бы
            // щель. Общие углы квантуются (1/32) одинаково, рёбра совпадают.
            // Носитель выходит за свою строку на тот же сдвиг, что и угол
            // соседа.
            geometryX += float4(
                leftWavy ? node00.x : 0.0,
                rightWavy ? node10.x : 0.0,
                rightWavy ? node11.x : 0.0,
                leftWavy ? node01.x : 0.0);
            geometryY += float4(
                leftWavy ? node00.y : 0.0,
                rightWavy ? node10.y : 0.0,
                rightWavy ? node11.y : 0.0,
                leftWavy ? node01.y : 0.0);
            foregroundAnchored =
                (leftWavy && (any(node00 != float2(0.0, 0.0)) || any(node01 != float2(0.0, 0.0)))) ||
                (rightWavy && (any(node10 != float2(0.0, 0.0)) || any(node11 != float2(0.0, 0.0))));
        }
    }

    // Фон под передним планом, закрывающим каждый пиксель клетки,
    // отбрасывается так же, как незаполненный квад (как
    // TerrainForegroundOcclusion.CoversCell до переноса в шейдер): у
    // переднего плана есть текстура, она непрозрачна в своём атласе, контур
    // не скруглён, а смещённая клетка лежит внутри массы — её
    // общие узлы закрывают прямоугольник встык с соседями.
    if (!foreground)
    {
        bool occluded = !foregroundIsBackground &&
            TerrainTypeHasAtlasRect(foregroundRow) &&
            !TerrainTypeRound(foregroundRow) &&
            TerrainTypeOpaqueOwn(foregroundRow);
        if (occluded && foregroundAnchored)
        {
            [unroll]
            for (int m = 0; m < 8; m++)
            {
                occluded = occluded && TerrainOpaqueMassCell(neighbourRows[m]);
            }
        }

#if defined(KERN_TERRAIN_DEBUG_BACKGROUND_TILE_VIEW)
        occluded = occluded && _TerrainDebugBackgroundTileIdentity == 0;
#endif
        bool exposedPresentationGround = false;
        if (occluded && retainBackground)
        {
            // A raised solid mass still covers its interior. Keep the ground
            // only near openings, including diagonal openings reached by the
            // bounded half-cell displacement. Field consumers do not enter here.
            [unroll]
            for (int groundNeighbour = 0; groundNeighbour < 8; groundNeighbour++)
            {
                exposedPresentationGround = exposedPresentationGround ||
                    TerrainTypeIsBackground(neighbourRows[groundNeighbour]);
            }
        }
        if (occluded && (!retainBackground || !exposedPresentationGround))
        {
            return v;
        }
    }

    // Дескриптор автотайла: передний план — по типам соседей и стене пака,
    // фон — по фоновым типам соседей (в кайме фона нет, как и в
    // TerrainBackgroundTileResolver за окном).
    TerrainTypeRow layerRows[8];
    [unroll]
    for (int t = 0; t < 8; t++)
    {
        if (foreground)
        {
            layerRows[t] = neighbourRows[t];
        }
        else
        {
            layerRows[t] = TerrainTypeRowOf(TerrainTypeUnder(TerrainCellType(neighbours[t]), neighbourRows[t]));
        }
    }

    uint descriptor = TerrainTilingDescriptor(row, layerRows);
    bool tiling = TerrainTypeHasTileGroup(row);
    if (foreground && TerrainTypeWall(row))
    {
        uint cornerSideMask =
            (TerrainTypeCorner(neighbourRows[KERN_TERRAIN_LEFT]) ? 1u : 0u) |
            (TerrainTypeCorner(neighbourRows[KERN_TERRAIN_RIGHT]) ? 2u : 0u) |
            (TerrainTypeCorner(neighbourRows[KERN_TERRAIN_TOP]) ? 4u : 0u) |
            (TerrainTypeCorner(neighbourRows[KERN_TERRAIN_BOTTOM]) ? 8u : 0u);
        if (cornerSideMask != 0u)
        {
            descriptor = TerrainBuildingWallVariant(descriptor, cornerSideMask);
            tiling = true;
        }
    }

    uint uvBits = TerrainCornerUvBits(descriptor, tiling);
    v.uvBits = uvBits;
    v.uv = float2(
        (uvBits >> (corner * KERN_TERRAIN_UV_BITS_PER_CORNER)) & 1u,
        (uvBits >> (corner * KERN_TERRAIN_UV_BITS_PER_CORNER + 1)) & 1u);
    v.atlasIndex = (float)TerrainTypeSlot(row);

    // Мировая клетка — от адреса: высота мира переводит строку Unity в
    // серверную, как CoordinateUtils.UnityToServerY.
    int serverY = (int)round(_TerrainCellOrigin.z) - 1 - unityY;
    float tileSize = TerrainTypeTileSize(row);
    v.subAtlasRect = TerrainTypeAtlasRect(row);
    v.tileSizeUV = float4(tileSize, tileSize, TerrainTypeFrameCount(row), TerrainTypeFrameHeight(row));
    v.worldPos = float4(
        gridX,
        serverY,
        (float)((descriptor & KERN_TERRAIN_COLUMN_MASK) | (TerrainTypeTextureAnchor(row) == KERN_TERRAIN_TEXTURE_ANCHOR_WORLD ? KERN_TERRAIN_COLUMN_WORLD_TEXTURE_ANCHOR : 0u)),
        tiling ? 1.0 : 0.0);
    // Туман скалы — слово FogData в animData.w (TerrainCellFormat.hlsl): квад
    // переднего плана клетки с флагом отдаёт расстояние своего угла до
    // открытого грунта и признаки строки типа. Считает только экранный проход
    // (KERN_TERRAIN_RESOLVE_ROCK_FOG): поля света эту презентацию не знают.
    float fogData = 0.0;
#if KERN_TERRAIN_RESOLVE_ROCK_FOG
    [branch]
    if (unloaded)
    {
        // Темнота — это непрогруженное: незагруженная клетка закрывается чёрным
        // тем же ранним выходом, что и порода под сплошным туманом. Грунтом она
        // не считается и в маске (TerrainCellData.IsOpenGround), поэтому кромка
        // тумана у края прогруза не рвётся.
        fogData = (float)(
            KERN_TERRAIN_FOG_OWN |
            KERN_TERRAIN_FOG_OPAQUE |
            (uint)round(KERN_TERRAIN_FOG_FAR_CELLS * KERN_TERRAIN_FOG_DISTANCE_SCALE));
    }
    else if (foreground && TerrainTypeFog(row))
    {
        fogData = (float)(
            KERN_TERRAIN_FOG_OWN |
            (TerrainTypeOpaqueOwn(row) ? KERN_TERRAIN_FOG_OPAQUE : 0u) |
            (TerrainTypeFogKeep(row) << KERN_TERRAIN_FOG_KEEP_SHIFT) |
            (uint)TerrainFogGroundDistance(int2(x + 1, y + 1), cornerStep));
    }
#endif
    v.animData = float4(
        (float)TerrainTypeAnimationType(row),
        TerrainTypeFrameSpeed(row),
        TerrainAnimationPhase(row, TerrainTypeHasAtlasRect(row), gridX, serverY),
        fogData);

    // Соседи-блоки — общие для слоёв (TerrainCellMaskRules): сверху,
    // слева, снизу, справа.
    uint foregroundSides =
        (TerrainTypeIsBackground(neighbourRows[KERN_TERRAIN_TOP]) ? 0u : 1u) |
        (TerrainTypeIsBackground(neighbourRows[KERN_TERRAIN_LEFT]) ? 0u : 2u) |
        (TerrainTypeIsBackground(neighbourRows[KERN_TERRAIN_BOTTOM]) ? 0u : 4u) |
        (TerrainTypeIsBackground(neighbourRows[KERN_TERRAIN_RIGHT]) ? 0u : 8u);

    // Кайма — только у переднего плана с ненулевой группой каймы
    // (TerrainCellMaskCalculator.CalculateRimMasks): стороны, где сосед —
    // та же поверхность, и вогнутые углы.
    uint contour = 0u;
    if (foreground)
    {
        contour = TerrainTypeRound(row) ? KERN_TERRAIN_ROUNDABLE_CONTOUR_FLAG : 0u;
        if (TerrainTypeReliefGroup(row) != 0u)
        {
            bool top = TerrainSameRim(row, neighbourRows[KERN_TERRAIN_TOP]);
            bool left = TerrainSameRim(row, neighbourRows[KERN_TERRAIN_LEFT]);
            bool bottom = TerrainSameRim(row, neighbourRows[KERN_TERRAIN_BOTTOM]);
            bool right = TerrainSameRim(row, neighbourRows[KERN_TERRAIN_RIGHT]);
            uint rimMask = (top ? 1u : 0u) | (left ? 2u : 0u) | (bottom ? 4u : 0u) | (right ? 8u : 0u);
            uint rimCorners =
                (bottom && left && !TerrainSameRim(row, neighbourRows[KERN_TERRAIN_BOTTOM_LEFT]) ? 1u : 0u) |
                (bottom && right && !TerrainSameRim(row, neighbourRows[KERN_TERRAIN_BOTTOM_RIGHT]) ? 2u : 0u) |
                (top && right && !TerrainSameRim(row, neighbourRows[KERN_TERRAIN_TOP_RIGHT]) ? 4u : 0u) |
                (top && left && !TerrainSameRim(row, neighbourRows[KERN_TERRAIN_TOP_LEFT]) ? 8u : 0u);
            contour += ((rimMask + 1u) << KERN_TERRAIN_RIM_SHIFT) +
                (rimCorners << KERN_TERRAIN_RIM_CORNERS_SHIFT);
        }
    }

    // Флаги света — раскладка TerrainLightingData; масса — блок
    // передний план.
    uint lightingFlags = foregroundSides |
        (TerrainTypeGlows(row) ? KERN_TERRAIN_GLOW_FLAG : 0u) |
        (foregroundType != 0u && foreground && !TerrainTypeIsBackground(row) ? KERN_TERRAIN_PHYSICAL_MASS_FLAG : 0u);
    uint decalTextureIndex = TerrainTypeDecalTextureIndex(row);
    float decalPlacement = TerrainDecalPlacement(decalTextureIndex, gridX, serverY);
    v.lightContourDecal = float4(
        decalPlacement != 0.0 ? (float)decalTextureIndex : 0.0,
        (float)lightingFlags + TerrainTypeGlow(row) * KERN_TERRAIN_GLOW_FRACTION_SCALE,
        (float)contour,
        decalPlacement);

    if (!foreground)
    {
        geometryX = float4(0.0, 1.0, 1.0, 0.0);
        geometryY = float4(0.0, 0.0, 1.0, 1.0);
    }

    bool anchored = foreground && foregroundAnchored;
    // Rasterize a carrier enclosing the ENTIRE pixel silhouette. Rasterizing
    // the displaced polygon first loses fragments on the outward half of every
    // staircase; fragment clipping cannot bring those fragments back.
    // Corners are cell-local, so the interpolant and POSITION use one scale.
    float2 carrierMin = float2(0.0, 0.0);
    float2 carrierMax = float2(1.0, 1.0);
    if (anchored)
    {
        float2 firstCorner = TerrainGeometryCorner(geometryX, geometryY, 0);
        float2 boundsMin = firstCorner;
        float2 boundsMax = firstCorner;
        [unroll]
        for (int corner = 1; corner < KERN_TERRAIN_SIDE_COUNT; corner++)
        {
            float2 finalCorner = TerrainGeometryCorner(geometryX, geometryY, corner);
            boundsMin = min(boundsMin, finalCorner);
            boundsMax = max(boundsMax, finalCorner);
        }

        carrierMin = boundsMin;
        carrierMax = boundsMax;
    }
    // Only the AO field extends its raster carrier for signed-distance filter
    // support. Screen and material passes cannot inherit this global state.
    float2 carrierPadding = float2(0.0, 0.0);
#if defined(KERN_TERRAIN_AO_FIELD)
    carrierPadding = max(_TerrainGeometryCarrierPaddingWorld, float2(0.0, 0.0)) /
        max(_TerrainCellGridSize.z, 0.0001);
#endif
    carrierMin -= carrierPadding;
    carrierMax += carrierPadding;
    float2 carrierCorner = lerp(carrierMin, carrierMax, cornerBase);
    v.packedData = float4(anchored ? 1.0 : 0.0, carrierCorner, 0.0);
    v.geometryCornersX = anchored
        ? geometryX
        : float4(0.0, 1.0, 1.0, 0.0);
    v.geometryCornersY = anchored
        ? geometryY
        : float4(0.0, 0.0, 1.0, 1.0);
    float cellSize = _TerrainCellGridSize.z;
    v.positionOS = float3(
        (x + carrierCorner.x) * cellSize,
        (y + carrierCorner.y) * cellSize,
        layer == 0 ? 0.1 : 0.0);
    return v;
}

// Physical fields and existing consumers retain their original culling.
TerrainCellVertex LoadTerrainCellVertex(float3 address, float2 cornerBase)
{
    return LoadTerrainCellVertex(address, cornerBase, false);
}

// Клип-позиция, которую растеризатор отбрасывает целиком.
float4 TerrainCulledPosition()
{
    return float4(2.0, 2.0, 2.0, 1.0);
}


#endif // KERN_TERRAIN_CELL_VERTEX_LOADER_INCLUDED
