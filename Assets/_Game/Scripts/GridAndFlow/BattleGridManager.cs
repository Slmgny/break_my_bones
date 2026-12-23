using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace BreakMyBones
{
    public enum CellTerrain
    {
        OuterSpawnZone,
        CourtyardWalkable,
        Road,
        ImpassableWall,
        CastleCore
    }

    /// <summary>
    /// Owns the 36x26 tactical courtyard layout, paints the Tilemaps using the user's 16x16 Tileset & Decorations,
    /// manages Destructible Barricades, and keeps the FlowField & SpatialHashGrid updated.
    /// </summary>
    public class BattleGridManager : MonoBehaviour
    {
        public static BattleGridManager Instance { get; private set; }

        public const int DefaultGridWidth = 36;
        public const int DefaultGridHeight = 26;
        public const float CellSize = 1.0f;
        public const int SpawnPerimeterThickness = 3;

        public int GridWidth { get; private set; } = DefaultGridWidth;
        public int GridHeight { get; private set; } = DefaultGridHeight;
        public bool HasCastleObstacle { get; private set; }
        public Rect CastleObstacleBounds { get; private set; }
        public Vector2 CastleObstacleCenter => CastleObstacleBounds.center;
        public float CastleAvoidanceRadius
        {
            get
            {
                float halfDiag = HasCastleObstacle
                    ? new Vector2(CastleObstacleBounds.width * 0.5f, CastleObstacleBounds.height * 0.5f).magnitude
                    : 2.5f;
                float castleBody = CastleController.Instance != null ? CastleController.Instance.BodyRadius : 2.0f;
                return Mathf.Max(halfDiag, castleBody) + 0.55f;
            }
        }
        private Vector2Int _gridOriginCell = new Vector2Int(-DefaultGridWidth / 2, -DefaultGridHeight / 2);

        [Header("Map Authoring Mode")]
        [Tooltip("When true and GroundTilemap has painted tiles, reads your hand-painted Ground, Wall, and SpawnZone tilemaps instead of generating a procedural map.")]
        public bool useScenePaintedTilemaps = true;

        [Tooltip("Flat Arena Mode: if SpawnZoneTilemap is empty, automatically treats the outer 3-tile border of GroundTilemap as the summon ring.")]
        public bool flatArenaMode = false;

        [Header("Circular Summon Zone")]
        [Tooltip("When true (with Flat Arena Mode), uses a smooth circular forbidden inner zone centered on the castle.")]
        public bool useCircularSummonZone = true;

        [Tooltip("Radius of the inner forbidden circle around the castle. Values <= 0.5 auto-size to 36% of the map.")]
        public float circularSummonRadius = 25f;

        [Tooltip("Extra tile padding painted outside the authored map horizontally so max zoom-out never shows empty void.")]
        public int outerTilePaddingX = 28;

        [Tooltip("Extra tile padding painted outside the authored map vertically so max zoom-out never shows empty void.")]
        public int outerTilePaddingY = 8;

        [Header("Tile References")]
        public Tilemap groundTilemap;
        public Tilemap wallTilemap;
        public Tilemap overlayTilemap;
        public Tilemap decorTilemap;

        public Sprite outerGrassSprite;
        public Sprite outerGrassDetailSprite;
        public Sprite innerGrassSprite;
        public Sprite innerGrassTuftSprite;
        public Sprite dirtRoadSprite;
        public Sprite dirtCobbleSprite;
        public Sprite stoneWallSprite;
        public Sprite waterTileSprite;

        [Header("Prop & Barricade Sprites")]
        public Sprite logBarricadeSprite;
        public Sprite stoneBarricadeSprite;
        public Sprite[] perimeterTreeSprites;
        public Sprite[] bushAndRockSprites;
        public Material hitFlashMaterial;

        private CellTerrain[,] _terrain;
        private bool[,] _barricadeBlocked;
        private readonly List<Vector2Int> _castleGoalCells = new List<Vector2Int>();
        private readonly List<DestructibleBarricade> _barricades = new List<DestructibleBarricade>();
        private readonly List<GuardSpawnPoint> _initialGuardSpawns = new List<GuardSpawnPoint>();
        private LineRenderer _summonBoundaryRing;
        private Coroutine _boundaryFlashCoroutine;

        public FlowField Flow { get; private set; }
        public SpatialHashGrid SpatialGrid { get; private set; }
        public Vector2 Origin => new Vector2(_gridOriginCell.x * CellSize, _gridOriginCell.y * CellSize);
        public Rect WorldBounds => new Rect(Origin.x, Origin.y, GridWidth * CellSize, GridHeight * CellSize);
        public Vector2 SummonCircleCenter { get; private set; }
        public float SummonCircleRadius { get; private set; }
        public IReadOnlyList<GuardSpawnPoint> InitialGuardSpawns => _initialGuardSpawns;
        public IReadOnlyList<DestructibleBarricade> Barricades => _barricades;

        public struct GuardSpawnPoint
        {
            public Vector2 Position;
            public GuardArchetype Archetype;
        }

        public enum GuardArchetype
        {
            Archer,
            Knight,
            Axeman,
            Templar,
            Priest,
            Soldier,
            Wizard,
            EliteArcher
        }

        private void Awake()
        {
            Instance = this;
            InitializeArena();
        }

        public void InitializeArena()
        {
            if (_terrain != null) return;

            bool hasAuthoredTiles = useScenePaintedTilemaps && HasAnyPaintedTiles(groundTilemap);
            if (hasAuthoredTiles)
            {
                ComputeAuthoredGridBounds();
            }
            else
            {
                GridWidth = DefaultGridWidth;
                GridHeight = DefaultGridHeight;
                _gridOriginCell = new Vector2Int(-GridWidth / 2, -GridHeight / 2);
            }

            _terrain = new CellTerrain[GridWidth, GridHeight];
            _barricadeBlocked = new bool[GridWidth, GridHeight];
            Flow = new FlowField(GridWidth, GridHeight, CellSize, Origin);

            float spatialCell = GridWidth > 60 ? 2.0f : 1.0f;
            int spCols = Mathf.Max(8, Mathf.CeilToInt((GridWidth * CellSize) / spatialCell));
            int spRows = Mathf.Max(8, Mathf.CeilToInt((GridHeight * CellSize) / spatialCell));
            SpatialGrid = new SpatialHashGrid(spCols, spRows, spatialCell, Origin, 1024);

            if (hasAuthoredTiles)
            {
                ReadTerrainFromSceneTilemaps();
                SpawnDefaultGuardsForAuthoredMap();
            }
            else
            {
                BuildCourtyardLayout();
                PaintTilemapsAndProps();
                SpawnBarricades();
            }

            RebuildFlowField();
            SyncCameraBounds();
        }

        public void SyncCameraBounds()
        {
            if (TacticalCameraController.Instance == null) return;
            float heightFit = GridHeight * CellSize * 0.56f;
            float widthFit = (GridWidth * CellSize / 1.77f) * 0.56f;
            float fullOrtho = Mathf.Max(22f, Mathf.Max(heightFit, widthFit));
            TacticalCameraController.Instance.ConfigureBounds(WorldBounds, fullOrtho);
        }

        private void ComputeAuthoredGridBounds()
        {
            int minX = int.MaxValue, maxX = int.MinValue;
            int minY = int.MaxValue, maxY = int.MinValue;

            foreach (var tm in new[] { groundTilemap, overlayTilemap, wallTilemap, decorTilemap })
            {
                if (tm == null) continue;
                tm.CompressBounds();
                var b = tm.cellBounds;
                if (b.size.x <= 0 || b.size.y <= 0) continue;
                minX = Mathf.Min(minX, b.xMin);
                maxX = Mathf.Max(maxX, b.xMax);
                minY = Mathf.Min(minY, b.yMin);
                maxY = Mathf.Max(maxY, b.yMax);
            }

            if (minX >= maxX || minY >= maxY)
            {
                GridWidth = DefaultGridWidth;
                GridHeight = DefaultGridHeight;
                _gridOriginCell = new Vector2Int(-GridWidth / 2, -GridHeight / 2);
                return;
            }

            if (useCircularSummonZone && flatArenaMode)
            {
                minX -= Mathf.Max(0, outerTilePaddingX);
                maxX += Mathf.Max(0, outerTilePaddingX);
                minY -= Mathf.Max(0, outerTilePaddingY);
                maxY += Mathf.Max(0, outerTilePaddingY);
            }

            GridWidth = Mathf.Clamp(maxX - minX, 16, 256);
            GridHeight = Mathf.Clamp(maxY - minY, 16, 256);
            _gridOriginCell = new Vector2Int(minX, minY);
        }

        private static bool HasAnyPaintedTiles(Tilemap tm)
        {
            if (tm == null) return false;
            tm.CompressBounds();
            var b = tm.cellBounds;
            return b.size.x > 0 && b.size.y > 0;
        }

        private static bool IsWaterTileAt(Tilemap tm, Vector3Int cellPos)
        {
            if (tm == null) return false;
            var tile = tm.GetTile<Tile>(cellPos);
            if (tile == null || tile.sprite == null) return false;
            string n = tile.sprite.name;
            return n.StartsWith("Tile_10_") || n.StartsWith("Tile_11_") || n.StartsWith("Tile_12_") || n.StartsWith("Tile_13_") || n.StartsWith("Tile_14_");
        }

        private void ReadTerrainFromSceneTilemaps()
        {
            _castleGoalCells.Clear();
            _initialGuardSpawns.Clear();

            bool explicitSpawnPainted = HasAnyPaintedTiles(overlayTilemap);
            Vector2 castleWorldPos = CastleController.Instance != null ? CastleController.Instance.Position : Vector2.zero;

            if (useCircularSummonZone && flatArenaMode)
            {
                var innerPalette = new List<TileBase>();
                var innerFallbackPalette = new List<TileBase>();
                var outerPalette = new List<TileBase>();

                for (int y = 0; y < GridHeight; y++)
                {
                    for (int x = 0; x < GridWidth; x++)
                    {
                        var cellPos = new Vector3Int(_gridOriginCell.x + x, _gridOriginCell.y + y, 0);
                        bool hasOverlay = overlayTilemap != null && overlayTilemap.HasTile(cellPos);

                        if (groundTilemap != null && groundTilemap.HasTile(cellPos) && !IsWaterTileAt(groundTilemap, cellPos))
                        {
                            TileBase gt = groundTilemap.GetTile(cellPos);
                            if (gt != null)
                            {
                                if (!innerFallbackPalette.Contains(gt))
                                    innerFallbackPalette.Add(gt);
                                if (!hasOverlay && !innerPalette.Contains(gt))
                                    innerPalette.Add(gt);
                            }
                        }

                        if (hasOverlay && !IsWaterTileAt(overlayTilemap, cellPos))
                        {
                            TileBase ot = overlayTilemap.GetTile(cellPos);
                            if (ot != null && !outerPalette.Contains(ot))
                                outerPalette.Add(ot);
                        }
                    }
                }

                if (innerPalette.Count == 0)
                    innerPalette.AddRange(innerFallbackPalette);
                if (outerPalette.Count == 0)
                    outerPalette.AddRange(innerPalette);

                SummonCircleCenter = CastleController.Instance != null
                    ? castleWorldPos
                    : new Vector2(Origin.x + GridWidth * CellSize * 0.5f, Origin.y + GridHeight * CellSize * 0.5f);
                SummonCircleRadius = circularSummonRadius > 0.5f
                    ? circularSummonRadius
                    : Mathf.Min(GridWidth, GridHeight) * CellSize * 0.36f;

                for (int y = 0; y < GridHeight; y++)
                {
                    for (int x = 0; x < GridWidth; x++)
                    {
                        var cellPos = new Vector3Int(_gridOriginCell.x + x, _gridOriginCell.y + y, 0);
                        bool hasWall = (wallTilemap != null && wallTilemap.HasTile(cellPos))
                                    || IsWaterTileAt(decorTilemap, cellPos)
                                    || IsWaterTileAt(groundTilemap, cellPos);
                        Vector2 cellCenter = new Vector2(
                            Origin.x + (x + 0.5f) * CellSize,
                            Origin.y + (y + 0.5f) * CellSize);
                        float dist = Vector2.Distance(cellCenter, SummonCircleCenter);
                        int hash = ((_gridOriginCell.x + x) * 73856093 ^ (_gridOriginCell.y + y) * 19349663) & 0x7fffffff;

                        if (hasWall)
                        {
                            _terrain[x, y] = CellTerrain.ImpassableWall;
                        }
                        else if (dist < SummonCircleRadius)
                        {
                            _terrain[x, y] = CellTerrain.CourtyardWalkable;
                            if (overlayTilemap != null && overlayTilemap.HasTile(cellPos))
                                overlayTilemap.SetTile(cellPos, null);
                            if (groundTilemap != null && !groundTilemap.HasTile(cellPos) && innerPalette.Count > 0)
                                groundTilemap.SetTile(cellPos, innerPalette[hash % innerPalette.Count]);
                        }
                        else
                        {
                            _terrain[x, y] = CellTerrain.OuterSpawnZone;
                            if (groundTilemap != null && !groundTilemap.HasTile(cellPos) && innerPalette.Count > 0)
                                groundTilemap.SetTile(cellPos, innerPalette[hash % innerPalette.Count]);
                            if (overlayTilemap != null && !overlayTilemap.HasTile(cellPos) && outerPalette.Count > 0)
                                overlayTilemap.SetTile(cellPos, outerPalette[hash % outerPalette.Count]);
                        }
                    }
                }

                var oldSquareBorder = transform.Find("SpawnZoneInnerBorder");
                if (oldSquareBorder != null) Destroy(oldSquareBorder.gameObject);
                BuildCircularSummonBoundaryLine();
            }
            else
            {
                for (int y = 0; y < GridHeight; y++)
                {
                    for (int x = 0; x < GridWidth; x++)
                    {
                        var cellPos = new Vector3Int(_gridOriginCell.x + x, _gridOriginCell.y + y, 0);
                        bool hasWall = (wallTilemap != null && wallTilemap.HasTile(cellPos))
                                    || IsWaterTileAt(decorTilemap, cellPos)
                                    || IsWaterTileAt(groundTilemap, cellPos);
                        bool hasSpawn = explicitSpawnPainted
                            ? (overlayTilemap != null && overlayTilemap.HasTile(cellPos))
                            : (flatArenaMode && (x < SpawnPerimeterThickness || x >= GridWidth - SpawnPerimeterThickness ||
                                                 y < SpawnPerimeterThickness || y >= GridHeight - SpawnPerimeterThickness));
                        bool hasGround = groundTilemap != null && groundTilemap.HasTile(cellPos);

                        if (hasWall)
                            _terrain[x, y] = CellTerrain.ImpassableWall;
                        else if (hasSpawn && (explicitSpawnPainted || hasGround))
                            _terrain[x, y] = CellTerrain.OuterSpawnZone;
                        else if (hasGround)
                            _terrain[x, y] = CellTerrain.CourtyardWalkable;
                        else
                            _terrain[x, y] = CellTerrain.ImpassableWall;
                    }
                }

                if (flatArenaMode && !explicitSpawnPainted)
                {
                    BuildSpawnPerimeterBorderLine();
                }
            }

            // Mark Castle core around MainCastle position and surrounding goal ring
            Vector2Int castleCenter = Flow.WorldToCell(castleWorldPos);

            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -2; dx <= 1; dx++)
                {
                    int gx = castleCenter.x + dx;
                    int gy = castleCenter.y + dy;
                    if (Flow.InBounds(gx, gy))
                        _terrain[gx, gy] = CellTerrain.CastleCore;
                }
            }
            UpdateCastleObstacleBounds();

            for (int dy = -2; dy <= 2; dy++)
            {
                for (int dx = -3; dx <= 2; dx++)
                {
                    int gx = castleCenter.x + dx;
                    int gy = castleCenter.y + dy;
                    if (Flow.InBounds(gx, gy) && _terrain[gx, gy] != CellTerrain.CastleCore && _terrain[gx, gy] != CellTerrain.ImpassableWall)
                        _castleGoalCells.Add(new Vector2Int(gx, gy));
                }
            }

            // Register any barricades placed manually in the scene under BattleGrid
            _barricades.Clear();
            foreach (var bar in GetComponentsInChildren<DestructibleBarricade>(true))
            {
                _barricades.Add(bar);
                bar.Destroyed -= OnBarricadeDestroyed;
                bar.Destroyed += OnBarricadeDestroyed;
                if (bar.occupiedCells != null)
                {
                    foreach (var c in bar.occupiedCells)
                        if (Flow.InBounds(c.x, c.y)) _barricadeBlocked[c.x, c.y] = true;
                }
            }
        }

        private void SpawnDefaultGuardsForAuthoredMap()
        {
            Vector2 castlePos = CastleController.Instance != null ? CastleController.Instance.Position : Vector2.zero;
            // Bastion gate squads (8 chokepoints around the central courtyard + outer pickets)
            Vector2[] soldierSquadCenters =
            {
                new Vector2(-4.5f, -8.0f), new Vector2(4.5f, -8.0f),
                new Vector2(-4.5f,  8.0f), new Vector2(4.5f,  8.0f),
                new Vector2(-9.5f, -3.5f), new Vector2(-9.5f, 3.5f),
                new Vector2( 9.5f, -3.5f), new Vector2( 9.5f, 3.5f),
                new Vector2(0f, -13.5f),   new Vector2(0f, 13.5f),
                new Vector2(-15.5f, 0f),   new Vector2(15.5f, 0f)
            };

            foreach (var off in soldierSquadCenters)
            {
                AddGuardSquad(castlePos + off, 3, 1.35f, GuardArchetype.Soldier);
            }

            Vector2[] knightSpots =
            {
                new Vector2(-4.0f, -4.5f), new Vector2(4.0f, -4.5f),
                new Vector2(-4.0f,  4.5f), new Vector2(4.0f,  4.5f),
                new Vector2(-5.5f,  0.0f), new Vector2(5.5f,  0.0f)
            };
            foreach (var off in knightSpots)
            {
                Vector2 p = castlePos + off;
                if (IsWalkableWorldPos(p))
                    _initialGuardSpawns.Add(new GuardSpawnPoint { Position = p, Archetype = GuardArchetype.Knight });
            }

            Vector2[] templarSpots = { new Vector2(-2.0f, -2.5f), new Vector2(2.0f, -2.5f) };
            foreach (var off in templarSpots)
            {
                Vector2 p = castlePos + off;
                if (IsWalkableWorldPos(p))
                    _initialGuardSpawns.Add(new GuardSpawnPoint { Position = p, Archetype = GuardArchetype.Templar });
            }
        }

        private void OnDrawGizmos()
        {
            if (useScenePaintedTilemaps && HasAnyPaintedTiles(groundTilemap)) return;
            Gizmos.color = new Color(0.24f, 0.91f, 0.71f, 0.45f);
            Gizmos.DrawWireCube(Vector3.zero, new Vector3(DefaultGridWidth * CellSize, DefaultGridHeight * CellSize, 0f));
        }

        public void ResetBarricadesAndRebuild()
        {
            for (int x = 0; x < GridWidth; x++)
                for (int y = 0; y < GridHeight; y++)
                    _barricadeBlocked[x, y] = false;

            for (int i = 0; i < _barricades.Count; i++)
            {
                var b = _barricades[i];
                if (b == null) continue;
                b.ResetBarricade();
                foreach (var c in b.occupiedCells)
                {
                    if (Flow.InBounds(c.x, c.y))
                        _barricadeBlocked[c.x, c.y] = true;
                }
            }
            RebuildFlowField();
        }

        private void UpdateCastleObstacleBounds()
        {
            int minX = int.MaxValue, maxX = int.MinValue;
            int minY = int.MaxValue, maxY = int.MinValue;

            for (int y = 0; y < GridHeight; y++)
            {
                for (int x = 0; x < GridWidth; x++)
                {
                    if (_terrain[x, y] == CellTerrain.CastleCore)
                    {
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                }
            }

            if (minX <= maxX && minY <= maxY)
            {
                HasCastleObstacle = true;
                CastleObstacleBounds = new Rect(
                    Origin.x + minX * CellSize,
                    Origin.y + minY * CellSize,
                    (maxX - minX + 1) * CellSize,
                    (maxY - minY + 1) * CellSize);
            }
            else
            {
                HasCastleObstacle = false;
                CastleObstacleBounds = default;
            }
        }

        public bool IsValidSummonPosition(Vector2 worldPos)
        {
            if (Flow == null) return false;
            int cx = Mathf.FloorToInt((worldPos.x - Origin.x) / CellSize);
            int cy = Mathf.FloorToInt((worldPos.y - Origin.y) / CellSize);
            if (!Flow.InBounds(cx, cy)) return false;

            CellTerrain terr = _terrain[cx, cy];
            if (terr == CellTerrain.ImpassableWall || terr == CellTerrain.CastleCore)
                return false;

            if (useCircularSummonZone && flatArenaMode)
            {
                return Vector2.Distance(worldPos, SummonCircleCenter) >= SummonCircleRadius;
            }

            return terr == CellTerrain.OuterSpawnZone;
        }

        public bool IsWalkableWorldPos(Vector2 worldPos)
        {
            int cx = Mathf.FloorToInt((worldPos.x - Origin.x) / CellSize);
            int cy = Mathf.FloorToInt((worldPos.y - Origin.y) / CellSize);
            if (!Flow.InBounds(cx, cy)) return false;
            return _terrain[cx, cy] != CellTerrain.ImpassableWall && _terrain[cx, cy] != CellTerrain.CastleCore;
        }

        public Vector2 PushOutOfWalls(Vector2 desiredPos, Vector2 previousPos)
        {
            // Clamp inside arena bounds
            float minX = Origin.x + 0.4f;
            float maxX = Origin.x + GridWidth * CellSize - 0.4f;
            float minY = Origin.y + 0.4f;
            float maxY = Origin.y + GridHeight * CellSize - 0.4f;
            desiredPos.x = Mathf.Clamp(desiredPos.x, minX, maxX);
            desiredPos.y = Mathf.Clamp(desiredPos.y, minY, maxY);

            if (IsWalkableWorldPos(desiredPos))
                return desiredPos;

            // Try sliding horizontally or vertically
            Vector2 slideX = new Vector2(desiredPos.x, previousPos.y);
            if (IsWalkableWorldPos(slideX)) return slideX;

            Vector2 slideY = new Vector2(previousPos.x, desiredPos.y);
            if (IsWalkableWorldPos(slideY)) return slideY;

            return previousPos;
        }

        public void RebuildFlowField()
        {
            for (int y = 0; y < GridHeight; y++)
            {
                for (int x = 0; x < GridWidth; x++)
                {
                    byte cost = 10;
                    switch (_terrain[x, y])
                    {
                        case CellTerrain.Road:
                            cost = 8;
                            break;
                        case CellTerrain.OuterSpawnZone:
                        case CellTerrain.CourtyardWalkable:
                            cost = 10;
                            break;
                        case CellTerrain.CastleCore:
                            cost = 1;
                            break;
                        case CellTerrain.ImpassableWall:
                            cost = FlowField.ImpassableCost;
                            break;
                    }

                    if (_barricadeBlocked[x, y] && cost != FlowField.ImpassableCost)
                    {
                        // Destructible barricades add high path cost so units prefer breached gates,
                        // while units right in front of an intact barricade march up to smash it.
                        cost = 48;
                    }

                    Flow.SetCost(x, y, cost);
                }
            }

            Flow.Rebuild(_castleGoalCells);
        }

        private void BuildCourtyardLayout()
        {
            _castleGoalCells.Clear();
            _initialGuardSpawns.Clear();

            int cxMid = GridWidth / 2;  // 18
            int cyMid = GridHeight / 2; // 13

            // 1. Default fill: outer 3-tile perimeter = OuterSpawnZone, interior = CourtyardWalkable
            for (int y = 0; y < GridHeight; y++)
            {
                for (int x = 0; x < GridWidth; x++)
                {
                    bool isPerimeter = x < SpawnPerimeterThickness || x >= GridWidth - SpawnPerimeterThickness ||
                                       y < SpawnPerimeterThickness || y >= GridHeight - SpawnPerimeterThickness;
                    _terrain[x, y] = isPerimeter ? CellTerrain.OuterSpawnZone : CellTerrain.CourtyardWalkable;
                }
            }

            // 2. Outer stone & moat fortification ring at distance 4 from edge (x=4, x=31, y=4, y=21)
            for (int x = 4; x <= GridWidth - 5; x++)
            {
                _terrain[x, 4] = CellTerrain.ImpassableWall;
                _terrain[x, 5] = CellTerrain.ImpassableWall;
                _terrain[x, GridHeight - 5] = CellTerrain.ImpassableWall;
                _terrain[x, GridHeight - 6] = CellTerrain.ImpassableWall;
            }
            for (int y = 4; y <= GridHeight - 5; y++)
            {
                _terrain[4, y] = CellTerrain.ImpassableWall;
                _terrain[5, y] = CellTerrain.ImpassableWall;
                _terrain[GridWidth - 5, y] = CellTerrain.ImpassableWall;
                _terrain[GridWidth - 6, y] = CellTerrain.ImpassableWall;
            }

            // 3. Inner bastion pillars / wall segments creating tactical courtyard lanes & chokepoints
            CarveWallRect(10, 9, 3, 2);
            CarveWallRect(23, 9, 3, 2);
            CarveWallRect(10, 15, 3, 2);
            CarveWallRect(23, 15, 3, 2);

            // Inner moat flank walls
            CarveWallRect(13, 7, 2, 2);
            CarveWallRect(21, 7, 2, 2);
            CarveWallRect(13, 17, 2, 2);
            CarveWallRect(21, 17, 2, 2);

            // 4. Carve 4 grand dirt-road approaches through the outer fortification walls to the center!
            // South Main Gate (4 tiles wide: x = 16..19)
            for (int y = 2; y <= cyMid - 2; y++)
                for (int x = cxMid - 2; x <= cxMid + 1; x++)
                    _terrain[x, y] = y < SpawnPerimeterThickness ? CellTerrain.OuterSpawnZone : CellTerrain.Road;

            // North Gate (4 tiles wide: x = 16..19)
            for (int y = cyMid + 2; y <= GridHeight - 3; y++)
                for (int x = cxMid - 2; x <= cxMid + 1; x++)
                    _terrain[x, y] = y >= GridHeight - SpawnPerimeterThickness ? CellTerrain.OuterSpawnZone : CellTerrain.Road;

            // West Gate (3 tiles tall: y = 12..14)
            for (int x = 2; x <= cxMid - 3; x++)
                for (int y = cyMid - 1; y <= cyMid + 1; y++)
                    _terrain[x, y] = x < SpawnPerimeterThickness ? CellTerrain.OuterSpawnZone : CellTerrain.Road;

            // East Gate (3 tiles tall: y = 12..14)
            for (int x = cxMid + 3; x <= GridWidth - 3; x++)
                for (int y = cyMid - 1; y <= cyMid + 1; y++)
                    _terrain[x, y] = x >= GridWidth - SpawnPerimeterThickness ? CellTerrain.OuterSpawnZone : CellTerrain.Road;

            // Courtyard plaza ring around the Castle
            for (int y = cyMid - 3; y <= cyMid + 3; y++)
                for (int x = cxMid - 4; x <= cxMid + 3; x++)
                    _terrain[x, y] = CellTerrain.Road;

            // 5. Central Castle Footprint (4x3 cells at x = 16..19, y = 12..14)
            for (int y = cyMid - 1; y <= cyMid + 1; y++)
            {
                for (int x = cxMid - 2; x <= cxMid + 1; x++)
                {
                    _terrain[x, y] = CellTerrain.CastleCore;
                }
            }
            UpdateCastleObstacleBounds();

            // Goal cells = walkable road ring immediately surrounding the Castle so skeletons surround and bash the gates!
            for (int y = cyMid - 2; y <= cyMid + 2; y++)
            {
                for (int x = cxMid - 3; x <= cxMid + 2; x++)
                {
                    if (_terrain[x, y] != CellTerrain.CastleCore)
                        _castleGoalCells.Add(new Vector2Int(x, y));
                }
            }

            // 6. Author ~36 Courtyard Defender Guard Positions (Gates + Flanks + Inner Royal Ring)
            // South Gate garrison
            AddGuardSquad(new Vector2(0f, -6.2f), 5, 1.15f, GuardArchetype.Soldier);
            AddGuardSquad(new Vector2(0f, -4.0f), 2, 1.4f, GuardArchetype.Knight);

            // North Gate garrison
            AddGuardSquad(new Vector2(0f, 6.2f), 5, 1.15f, GuardArchetype.Soldier);
            AddGuardSquad(new Vector2(0f, 4.0f), 2, 1.4f, GuardArchetype.Knight);

            // West Gate garrison
            AddGuardSquad(new Vector2(-9.8f, 0f), 4, 1.05f, GuardArchetype.Soldier);
            AddGuardSquad(new Vector2(-6.2f, 0f), 2, 1.3f, GuardArchetype.Knight);

            // East Gate garrison
            AddGuardSquad(new Vector2(9.8f, 0f), 4, 1.05f, GuardArchetype.Soldier);
            AddGuardSquad(new Vector2(6.2f, 0f), 2, 1.3f, GuardArchetype.Knight);

            // Diagonal courtyard patrol squads
            AddGuardSquad(new Vector2(-5.2f, -4.2f), 2, 1.1f, GuardArchetype.Soldier);
            AddGuardSquad(new Vector2(5.2f, -4.2f), 2, 1.1f, GuardArchetype.Soldier);
            AddGuardSquad(new Vector2(-5.2f, 4.2f), 2, 1.1f, GuardArchetype.Soldier);
            AddGuardSquad(new Vector2(5.2f, 4.2f), 2, 1.1f, GuardArchetype.Soldier);

            // Inner Castle Royal Guard Templars
            _initialGuardSpawns.Add(new GuardSpawnPoint { Position = new Vector2(-1.6f, -2.3f), Archetype = GuardArchetype.Templar });
            _initialGuardSpawns.Add(new GuardSpawnPoint { Position = new Vector2(1.6f, -2.3f), Archetype = GuardArchetype.Templar });
            _initialGuardSpawns.Add(new GuardSpawnPoint { Position = new Vector2(-2.9f, 0.2f), Archetype = GuardArchetype.Knight });
            _initialGuardSpawns.Add(new GuardSpawnPoint { Position = new Vector2(2.9f, 0.2f), Archetype = GuardArchetype.Knight });
        }

        private void AddGuardSquad(Vector2 center, int count, float spread, GuardArchetype type)
        {
            for (int i = 0; i < count; i++)
            {
                float angle = (i / (float)Mathf.Max(1, count)) * Mathf.PI * 2f + 0.35f;
                float r = count == 1 ? 0f : spread * (0.55f + 0.35f * (i % 2));
                Vector2 p = center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * r;
                if (IsWalkableWorldPos(p))
                {
                    _initialGuardSpawns.Add(new GuardSpawnPoint { Position = p, Archetype = type });
                }
            }
        }

        private void CarveWallRect(int x0, int y0, int w, int h)
        {
            for (int y = y0; y < y0 + h; y++)
                for (int x = x0; x < x0 + w; x++)
                    if (Flow.InBounds(x, y))
                        _terrain[x, y] = CellTerrain.ImpassableWall;
        }

        private void PaintTilemapsAndProps()
        {
            EnsureTilemapsExist();

            groundTilemap.ClearAllTiles();
            wallTilemap.ClearAllTiles();
            overlayTilemap.ClearAllTiles();

            var tOuterGrass = MakeTile(outerGrassSprite);
            var tOuterDetail = MakeTile(outerGrassDetailSprite != null ? outerGrassDetailSprite : outerGrassSprite);
            var tInnerGrass = MakeTile(innerGrassSprite);
            var tInnerTuft = MakeTile(innerGrassTuftSprite != null ? innerGrassTuftSprite : innerGrassSprite);
            var tRoad = MakeTile(dirtRoadSprite);
            var tCobble = MakeTile(dirtCobbleSprite != null ? dirtCobbleSprite : dirtRoadSprite);
            var tWall = MakeTile(stoneWallSprite);
            var tWater = MakeTile(waterTileSprite != null ? waterTileSprite : stoneWallSprite);
            var tSpawnTint = MakeColorTile(RuntimeSpriteFactory.WhitePixelSprite, GamePalette.SpawnZoneTint);

            var rng = new System.Random(9001);

            for (int y = 0; y < GridHeight; y++)
            {
                for (int x = 0; x < GridWidth; x++)
                {
                    var pos = new Vector3Int(x - GridWidth / 2, y - GridHeight / 2, 0);
                    var terr = _terrain[x, y];

                    switch (terr)
                    {
                        case CellTerrain.OuterSpawnZone:
                            groundTilemap.SetTile(pos, rng.NextDouble() < 0.16 ? tOuterDetail : tOuterGrass);
                            overlayTilemap.SetTile(pos, tSpawnTint);
                            break;

                        case CellTerrain.CourtyardWalkable:
                            groundTilemap.SetTile(pos, rng.NextDouble() < 0.18 ? tInnerTuft : tInnerGrass);
                            break;

                        case CellTerrain.Road:
                        case CellTerrain.CastleCore:
                            groundTilemap.SetTile(pos, rng.NextDouble() < 0.25 ? tCobble : tRoad);
                            break;

                        case CellTerrain.ImpassableWall:
                            groundTilemap.SetTile(pos, tInnerGrass);
                            bool outerMoatRow = (x == 4 || x == GridWidth - 5 || y == 4 || y == GridHeight - 5);
                            wallTilemap.SetTile(pos, outerMoatRow ? tWater : tWall);
                            break;
                    }
                }
            }

            BuildSpawnPerimeterBorderLine();
            ScatterDecorativeProps(rng);
        }

        private void EnsureTilemapsExist()
        {
            var grid = GetComponent<Grid>();
            if (grid == null) grid = gameObject.AddComponent<Grid>();
            grid.cellSize = new Vector3(CellSize, CellSize, 0f);

            if (groundTilemap == null)
                groundTilemap = CreateChildTilemap("GroundTilemap", "Ground", 0);
            if (overlayTilemap == null)
                overlayTilemap = CreateChildTilemap("SpawnZoneOverlay", "Zones", 1);
            if (wallTilemap == null)
                wallTilemap = CreateChildTilemap("FortificationTilemap", "Ground", 2);
        }

        private Tilemap CreateChildTilemap(string objName, string sortingLayer, int order)
        {
            var existing = transform.Find(objName);
            if (existing != null)
            {
                var tmExisting = existing.GetComponent<Tilemap>();
                if (tmExisting != null) return tmExisting;
            }

            var go = new GameObject(objName);
            go.transform.SetParent(transform, false);
            var tm = go.AddComponent<Tilemap>();
            var tr = go.AddComponent<TilemapRenderer>();
            tr.sortingLayerName = sortingLayer;
            tr.sortingOrder = order;
            var unlitSpriteShader = Shader.Find("Sprites/Default");
            if (unlitSpriteShader != null)
                tr.sharedMaterial = new Material(unlitSpriteShader);
            return tm;
        }

        private void BuildSpawnPerimeterBorderLine()
        {
            if (useCircularSummonZone && flatArenaMode) return;

            var existing = transform.Find("SpawnZoneInnerBorder");
            if (existing != null) Destroy(existing.gameObject);

            var borderGo = new GameObject("SpawnZoneInnerBorder");
            borderGo.transform.SetParent(transform, false);
            var lr = borderGo.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.loop = true;
            lr.positionCount = 4;
            lr.startWidth = 0.08f;
            lr.endWidth = 0.08f;
            lr.material = new Material(Shader.Find("Sprites/Default"));
            lr.startColor = GamePalette.SpawnZoneLine;
            lr.endColor = GamePalette.SpawnZoneLine;
            lr.sortingLayerName = "Zones";
            lr.sortingOrder = 5;

            float xMin = Origin.x + SpawnPerimeterThickness * CellSize;
            float xMax = Origin.x + (GridWidth - SpawnPerimeterThickness) * CellSize;
            float yMin = Origin.y + SpawnPerimeterThickness * CellSize;
            float yMax = Origin.y + (GridHeight - SpawnPerimeterThickness) * CellSize;

            lr.SetPositions(new[]
            {
                new Vector3(xMin, yMin, 0f),
                new Vector3(xMax, yMin, 0f),
                new Vector3(xMax, yMax, 0f),
                new Vector3(xMin, yMax, 0f)
            });
        }

        private void BuildCircularSummonBoundaryLine()
        {
            var existing = transform.Find("SpawnZoneCircularBorder");
            if (existing != null) Destroy(existing.gameObject);

            var borderGo = new GameObject("SpawnZoneCircularBorder");
            borderGo.transform.SetParent(transform, false);
            var lr = borderGo.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.loop = true;
            lr.startWidth = 0.14f;
            lr.endWidth = 0.14f;
            lr.material = new Material(Shader.Find("Sprites/Default"));
            Color startCol = GamePalette.WithAlpha(GamePalette.SpawnZoneLine, 0f);
            lr.startColor = startCol;
            lr.endColor = startCol;
            lr.sortingLayerName = "Zones";
            lr.sortingOrder = 6;

            const int segments = 96;
            lr.positionCount = segments;
            for (int i = 0; i < segments; i++)
            {
                float a = (i / (float)segments) * Mathf.PI * 2f;
                lr.SetPosition(i, new Vector3(
                    SummonCircleCenter.x + Mathf.Cos(a) * SummonCircleRadius,
                    SummonCircleCenter.y + Mathf.Sin(a) * SummonCircleRadius,
                    0f));
            }

            lr.enabled = false;
            _summonBoundaryRing = lr;
        }

        public void FlashSummonBoundaryRing()
        {
            if (!useCircularSummonZone || !flatArenaMode) return;
            if (_summonBoundaryRing == null)
                BuildCircularSummonBoundaryLine();
            if (_summonBoundaryRing == null) return;

            if (_boundaryFlashCoroutine != null)
                StopCoroutine(_boundaryFlashCoroutine);
            _boundaryFlashCoroutine = StartCoroutine(FlashBoundaryRingRoutine());
        }

        private IEnumerator FlashBoundaryRingRoutine()
        {
            const float fadeInDuration = 0.12f;
            const float holdDuration = 0.55f;
            const float fadeOutDuration = 0.65f;
            const float peakAlpha = 0.85f;

            Color baseColor = GamePalette.SpawnZoneLine;
            _summonBoundaryRing.enabled = true;

            float t = 0f;
            while (t < fadeInDuration)
            {
                t += Time.unscaledDeltaTime;
                float a = Mathf.Lerp(0f, peakAlpha, Mathf.Clamp01(t / fadeInDuration));
                Color c = GamePalette.WithAlpha(baseColor, a);
                _summonBoundaryRing.startColor = c;
                _summonBoundaryRing.endColor = c;
                yield return null;
            }

            Color peak = GamePalette.WithAlpha(baseColor, peakAlpha);
            _summonBoundaryRing.startColor = peak;
            _summonBoundaryRing.endColor = peak;

            float hold = 0f;
            while (hold < holdDuration)
            {
                hold += Time.unscaledDeltaTime;
                yield return null;
            }

            t = 0f;
            while (t < fadeOutDuration)
            {
                t += Time.unscaledDeltaTime;
                float a = Mathf.Lerp(peakAlpha, 0f, Mathf.Clamp01(t / fadeOutDuration));
                Color c = GamePalette.WithAlpha(baseColor, a);
                _summonBoundaryRing.startColor = c;
                _summonBoundaryRing.endColor = c;
                yield return null;
            }

            _summonBoundaryRing.enabled = false;
            _boundaryFlashCoroutine = null;
        }

        private void ScatterDecorativeProps(System.Random rng)
        {
            var existing = transform.Find("EnvironmentProps");
            if (existing != null) Destroy(existing.gameObject);

            var root = new GameObject("EnvironmentProps").transform;
            root.SetParent(transform, false);

            // Place atmospheric trees at outer corners and stone/bush clusters near wall pillars
            if (perimeterTreeSprites != null && perimeterTreeSprites.Length > 0)
            {
                Vector2[] treeSpots =
                {
                    new Vector2(-17.2f, -12.2f), new Vector2(17.2f, -12.2f),
                    new Vector2(-17.2f, 12.2f),  new Vector2(17.2f, 12.2f),
                    new Vector2(-17.4f, -5.5f),  new Vector2(17.4f, 5.5f),
                    new Vector2(-17.4f, 5.5f),   new Vector2(17.4f, -5.5f)
                };
                for (int i = 0; i < treeSpots.Length; i++)
                {
                    var sp = perimeterTreeSprites[i % perimeterTreeSprites.Length];
                    if (sp == null) continue;
                    CreateDecorProp(root, $"Tree_{i}", sp, treeSpots[i], 0.85f);
                }
            }

            if (bushAndRockSprites != null && bushAndRockSprites.Length > 0)
            {
                Vector2[] propSpots =
                {
                    new Vector2(-7.5f, -5.8f), new Vector2(7.5f, -5.8f),
                    new Vector2(-7.5f, 5.8f),  new Vector2(7.5f, 5.8f),
                    new Vector2(-11.2f, -3.5f), new Vector2(11.2f, -3.5f),
                    new Vector2(-11.2f, 3.5f),  new Vector2(11.2f, 3.5f)
                };
                for (int i = 0; i < propSpots.Length; i++)
                {
                    var sp = bushAndRockSprites[rng.Next(bushAndRockSprites.Length)];
                    if (sp == null) continue;
                    CreateDecorProp(root, $"Prop_{i}", sp, propSpots[i], 1f);
                }
            }
        }

        private static void CreateDecorProp(Transform parent, string name, Sprite sp, Vector2 worldPos, float scale)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = worldPos;
            go.transform.localScale = Vector3.one * scale;
            var sg = go.AddComponent<UnityEngine.Rendering.SortingGroup>();
            sg.sortingLayerName = "World";

            var vis = new GameObject("Sprite").AddComponent<SpriteRenderer>();
            vis.transform.SetParent(go.transform, false);
            vis.sprite = sp;
            vis.sortingLayerName = "World";
            var b = sp.bounds;
            vis.transform.localPosition = new Vector3(-b.center.x, -b.min.y, 0f);
        }

        private void SpawnBarricades()
        {
            foreach (var b in _barricades)
                if (b != null) Destroy(b.gameObject);
            _barricades.Clear();

            var root = new GameObject("Barricades").transform;
            root.SetParent(transform, false);

            int cxMid = GridWidth / 2;  // 18
            int cyMid = GridHeight / 2; // 13

            // Place destructible wooden log / boulder barricades in the 4 gate chokepoints!
            CreateBarricadePair(root, "SouthGateBarricade_L", logBarricadeSprite, new[] { new Vector2Int(cxMid - 2, 5), new Vector2Int(cxMid - 1, 5) }, 85f);
            CreateBarricadePair(root, "SouthGateBarricade_R", logBarricadeSprite, new[] { new Vector2Int(cxMid, 5), new Vector2Int(cxMid + 1, 5) }, 85f);

            CreateBarricadePair(root, "NorthGateBarricade_L", logBarricadeSprite, new[] { new Vector2Int(cxMid - 2, GridHeight - 6), new Vector2Int(cxMid - 1, GridHeight - 6) }, 85f);
            CreateBarricadePair(root, "NorthGateBarricade_R", logBarricadeSprite, new[] { new Vector2Int(cxMid, GridHeight - 6), new Vector2Int(cxMid + 1, GridHeight - 6) }, 85f);

            CreateBarricadePair(root, "WestGateBarricade", stoneBarricadeSprite != null ? stoneBarricadeSprite : logBarricadeSprite,
                new[] { new Vector2Int(5, cyMid - 1), new Vector2Int(5, cyMid), new Vector2Int(5, cyMid + 1) }, 110f);

            CreateBarricadePair(root, "EastGateBarricade", stoneBarricadeSprite != null ? stoneBarricadeSprite : logBarricadeSprite,
                new[] { new Vector2Int(GridWidth - 6, cyMid - 1), new Vector2Int(GridWidth - 6, cyMid), new Vector2Int(GridWidth - 6, cyMid + 1) }, 110f);
        }

        private void CreateBarricadePair(Transform parent, string objName, Sprite sprite, Vector2Int[] cells, float hp)
        {
            Vector2 avg = Vector2.zero;
            foreach (var c in cells)
            {
                avg += Flow.CellToWorldCenter(c.x, c.y);
                _barricadeBlocked[c.x, c.y] = true;
            }
            avg /= Mathf.Max(1, cells.Length);

            var go = new GameObject(objName);
            go.transform.SetParent(parent, false);
            go.transform.position = avg;

            var bar = go.AddComponent<DestructibleBarricade>();
            bar.Initialize(sprite != null ? sprite : RuntimeSpriteFactory.WhitePixelSprite, hitFlashMaterial, cells, hp);
            bar.Destroyed += OnBarricadeDestroyed;
            _barricades.Add(bar);
        }

        private void OnBarricadeDestroyed(DestructibleBarricade barricade)
        {
            if (barricade.occupiedCells != null)
            {
                foreach (var c in barricade.occupiedCells)
                {
                    if (Flow.InBounds(c.x, c.y))
                        _barricadeBlocked[c.x, c.y] = false;
                }
            }
            RebuildFlowField();
        }

        private static Tile MakeTile(Sprite sp)
        {
            var t = ScriptableObject.CreateInstance<Tile>();
            t.sprite = sp != null ? sp : RuntimeSpriteFactory.WhitePixelSprite;
            t.color = Color.white;
            return t;
        }

        private static Tile MakeColorTile(Sprite sp, Color col)
        {
            var t = ScriptableObject.CreateInstance<Tile>();
            t.sprite = sp;
            t.color = col;
            return t;
        }
    }
}
