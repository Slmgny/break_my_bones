using System;
using UnityEngine;

namespace BreakMyBones
{
    /// <summary>
    /// Zero-allocation 2D Spatial Hash Grid for 200+ autonomous units.
    /// Handles smooth Boids-like local separation and ultra-fast proximity/cleave queries without Rigidbody2D overhead.
    /// </summary>
    public class SpatialHashGrid
    {
        private readonly int _cols;
        private readonly int _rows;
        private readonly float _cellSize;
        private readonly Vector2 _origin;

        private readonly int[] _cellHeads;
        private int[] _nextEntry;
        private Entry[] _entries;
        private int _entryCount;

        public struct Entry
        {
            public int Id;
            public Vector2 Position;
            public float Radius;
            public TeamId Team;
            public ICombatTarget Target;
        }

        public SpatialHashGrid(int cols, int rows, float cellSize, Vector2 origin, int initialCapacity = 512)
        {
            _cols = cols;
            _rows = rows;
            _cellSize = cellSize;
            _origin = origin;

            _cellHeads = new int[cols * rows];
            Array.Fill(_cellHeads, -1);

            _nextEntry = new int[initialCapacity];
            _entries = new Entry[initialCapacity];
            _entryCount = 0;
        }

        public void Clear()
        {
            Array.Fill(_cellHeads, -1);
            _entryCount = 0;
        }

        public int Insert(int id, Vector2 pos, float radius, TeamId team, ICombatTarget target)
        {
            if (_entryCount >= _entries.Length)
            {
                int newCap = _entries.Length * 2;
                Array.Resize(ref _entries, newCap);
                Array.Resize(ref _nextEntry, newCap);
            }

            int cx = Mathf.Clamp(Mathf.FloorToInt((pos.x - _origin.x) / _cellSize), 0, _cols - 1);
            int cy = Mathf.Clamp(Mathf.FloorToInt((pos.y - _origin.y) / _cellSize), 0, _rows - 1);
            int cellIdx = cy * _cols + cx;

            int idx = _entryCount++;
            _entries[idx] = new Entry
            {
                Id = id,
                Position = pos,
                Radius = radius,
                Team = team,
                Target = target
            };

            _nextEntry[idx] = _cellHeads[cellIdx];
            _cellHeads[cellIdx] = idx;
            return idx;
        }

        /// <summary>
        /// Computes local separation vector so units flow naturally through narrow gates without stacking.
        /// Same-team units gently slide around each other; opposing units push harder to prevent overlap.
        /// </summary>
        public Vector2 ComputeSeparation(int selfId, Vector2 pos, float selfRadius, TeamId selfTeam)
        {
            int minX = Mathf.Clamp(Mathf.FloorToInt((pos.x - 1.2f - _origin.x) / _cellSize), 0, _cols - 1);
            int maxX = Mathf.Clamp(Mathf.FloorToInt((pos.x + 1.2f - _origin.x) / _cellSize), 0, _cols - 1);
            int minY = Mathf.Clamp(Mathf.FloorToInt((pos.y - 1.2f - _origin.y) / _cellSize), 0, _rows - 1);
            int maxY = Mathf.Clamp(Mathf.FloorToInt((pos.y + 1.2f - _origin.y) / _cellSize), 0, _rows - 1);

            Vector2 force = Vector2.zero;
            int neighbors = 0;

            for (int y = minY; y <= maxY; y++)
            {
                int rowOffset = y * _cols;
                for (int x = minX; x <= maxX; x++)
                {
                    int eIdx = _cellHeads[rowOffset + x];
                    while (eIdx != -1)
                    {
                        ref var other = ref _entries[eIdx];
                        if (other.Id != selfId)
                        {
                            Vector2 diff = pos - other.Position;
                            float minSep = selfRadius + other.Radius;
                            float distSq = diff.sqrMagnitude;
                            if (distSq < minSep * minSep)
                            {
                                float dist = Mathf.Sqrt(distSq);
                                Vector2 dir = dist > 0.001f
                                    ? diff / dist
                                    : new Vector2(Mathf.Cos(selfId * 2.399f), Mathf.Sin(selfId * 2.399f));

                                float overlap = (minSep - dist) / Mathf.Max(0.05f, minSep);
                                float weight = other.Team == selfTeam ? 1.0f : 1.55f;
                                force += dir * (overlap * weight);
                                neighbors++;
                                if (neighbors >= 10) break;
                            }
                        }
                        eIdx = _nextEntry[eIdx];
                    }
                    if (neighbors >= 10) break;
                }
                if (neighbors >= 10) break;
            }

            return Vector2.ClampMagnitude(force, 1.6f);
        }

        /// <summary>
        /// Finds the closest enemy unit/barricade within maxRange that still has an open attacker slot.
        /// </summary>
        public ICombatTarget FindNearestAvailableEnemy(Vector2 pos, float maxRange, TeamId enemyTeam, bool requireSlot = true)
        {
            int minX = Mathf.Clamp(Mathf.FloorToInt((pos.x - maxRange - _origin.x) / _cellSize), 0, _cols - 1);
            int maxX = Mathf.Clamp(Mathf.FloorToInt((pos.x + maxRange - _origin.x) / _cellSize), 0, _cols - 1);
            int minY = Mathf.Clamp(Mathf.FloorToInt((pos.y - maxRange - _origin.y) / _cellSize), 0, _rows - 1);
            int maxY = Mathf.Clamp(Mathf.FloorToInt((pos.y + maxRange - _origin.y) / _cellSize), 0, _rows - 1);

            float bestScore = float.MaxValue;
            ICombatTarget best = null;

            for (int y = minY; y <= maxY; y++)
            {
                int rowOffset = y * _cols;
                for (int x = minX; x <= maxX; x++)
                {
                    int eIdx = _cellHeads[rowOffset + x];
                    while (eIdx != -1)
                    {
                        ref var e = ref _entries[eIdx];
                        if (e.Team == enemyTeam && e.Target != null && e.Target.IsAlive)
                        {
                            if (!requireSlot || e.Target.HasFreeAttackerSlot)
                            {
                                float edgeDist = Vector2.Distance(pos, e.Position) - e.Radius;
                                if (edgeDist <= maxRange)
                                {
                                    // Slightly prefer live guards over wooden barricades when both are side-by-side
                                    float score = edgeDist + (e.Target.IsStructure ? 0.55f : 0f);
                                    if (score < bestScore)
                                    {
                                        bestScore = score;
                                        best = e.Target;
                                    }
                                }
                            }
                        }
                        eIdx = _nextEntry[eIdx];
                    }
                }
            }

            return best;
        }

        /// <summary>
        /// Collects up to maxResults living allied UnitAgents within radius for squad alert propagation.
        /// </summary>
        public int QueryAlliesInRadius(int selfId, Vector2 center, float radius, TeamId team, UnitAgent[] results, int maxResults)
        {
            int minX = Mathf.Clamp(Mathf.FloorToInt((center.x - radius - _origin.x) / _cellSize), 0, _cols - 1);
            int maxX = Mathf.Clamp(Mathf.FloorToInt((center.x + radius - _origin.x) / _cellSize), 0, _cols - 1);
            int minY = Mathf.Clamp(Mathf.FloorToInt((center.y - radius - _origin.y) / _cellSize), 0, _rows - 1);
            int maxY = Mathf.Clamp(Mathf.FloorToInt((center.y + radius - _origin.y) / _cellSize), 0, _rows - 1);

            float radiusSq = radius * radius;
            int count = 0;

            for (int y = minY; y <= maxY && count < maxResults; y++)
            {
                int rowOffset = y * _cols;
                for (int x = minX; x <= maxX && count < maxResults; x++)
                {
                    int eIdx = _cellHeads[rowOffset + x];
                    while (eIdx != -1 && count < maxResults)
                    {
                        ref var e = ref _entries[eIdx];
                        if (e.Id != selfId && e.Team == team && e.Target is UnitAgent ally && ally.IsAlive)
                        {
                            if ((e.Position - center).sqrMagnitude <= radiusSq)
                            {
                                results[count++] = ally;
                            }
                        }
                        eIdx = _nextEntry[eIdx];
                    }
                }
            }

            return count;
        }

        /// <summary>
        /// Collects up to maxHits enemy targets inside a melee swing circle/arc at the exact OnAttackHit animation frame.
        /// </summary>
        public int QueryMeleeArc(Vector2 attackerPos, Vector2 facingDir, float reach, float arcCosThreshold, TeamId enemyTeam, ICombatTarget[] results, int maxHits)
        {
            float searchR = reach + 1.2f;
            int minX = Mathf.Clamp(Mathf.FloorToInt((attackerPos.x - searchR - _origin.x) / _cellSize), 0, _cols - 1);
            int maxX = Mathf.Clamp(Mathf.FloorToInt((attackerPos.x + searchR - _origin.x) / _cellSize), 0, _cols - 1);
            int minY = Mathf.Clamp(Mathf.FloorToInt((attackerPos.y - searchR - _origin.y) / _cellSize), 0, _rows - 1);
            int maxY = Mathf.Clamp(Mathf.FloorToInt((attackerPos.y + searchR - _origin.y) / _cellSize), 0, _rows - 1);

            int count = 0;
            for (int y = minY; y <= maxY && count < maxHits; y++)
            {
                int rowOffset = y * _cols;
                for (int x = minX; x <= maxX && count < maxHits; x++)
                {
                    int eIdx = _cellHeads[rowOffset + x];
                    while (eIdx != -1 && count < maxHits)
                    {
                        ref var e = ref _entries[eIdx];
                        if (e.Team == enemyTeam && e.Target != null && e.Target.IsAlive)
                        {
                            Vector2 toTarget = e.Position - attackerPos;
                            float centerDist = toTarget.magnitude;
                            float edgeDist = centerDist - e.Radius;
                            if (edgeDist <= reach)
                            {
                                bool inArc = centerDist < 0.35f || Vector2.Dot(toTarget / centerDist, facingDir) >= arcCosThreshold;
                                if (inArc)
                                {
                                    bool duplicate = false;
                                    for (int k = 0; k < count; k++)
                                    {
                                        if (ReferenceEquals(results[k], e.Target))
                                        {
                                            duplicate = true;
                                            break;
                                        }
                                    }
                                    if (!duplicate)
                                    {
                                        results[count++] = e.Target;
                                    }
                                }
                            }
                        }
                        eIdx = _nextEntry[eIdx];
                    }
                }
            }
            return count;
        }
    }
}
