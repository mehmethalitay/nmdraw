using System;
using System.Collections.Generic;
using System.Threading;
using NMDRAW.Core.Entities;

namespace NMDRAW.Geometry
{
    /// <summary>
    /// Kalabalık 2D CAD çizimleri (10.000 - 250.000+ nesne) için düşük bellekli, sıfır-GC sorgulu
    /// 2D Hücresel Uzamsal İndeks (Uniform Spatial Hash Grid).
    /// </summary>
    public sealed class SpatialIndex2D
    {
        private const int MaxCellsPerEntityAxis = 24;

        private readonly Dictionary<long, List<CadEntity>> _cells = new Dictionary<long, List<CadEntity>>(2048);
        private readonly List<CadEntity> _largeEntities = new List<CadEntity>(32);
        private double _invCellSize = 0.01;
        private double _originX;
        private double _originY;

        private static int _globalStampCounter;

        public void Rebuild(IReadOnlyList<CadEntity> entities)
        {
            _cells.Clear();
            _largeEntities.Clear();

            if (entities == null || entities.Count == 0)
                return;

            int count = entities.Count;
            BoundingBox2D sceneBounds = BoundingBox2D.Empty;
            double sumSpan = 0.0;
            int validCount = 0;

            for (int i = 0; i < count; i++)
            {
                var ent = entities[i];
                if (ent == null) continue;
                ent.DrawOrderIndex = i;
                BoundingBox2D b = ent.GetBounds();
                if (b.IsEmpty) continue;

                sceneBounds.Include(b);
                sumSpan += Math.Max(b.Width, b.Height);
                validCount++;
            }

            if (validCount == 0 || sceneBounds.IsEmpty)
                return;

            _originX = sceneBounds.MinX;
            _originY = sceneBounds.MinY;

            double sceneArea = Math.Max(1.0, sceneBounds.Width * sceneBounds.Height);
            double targetCells = Math.Max(64.0, validCount * 0.5);
            double areaCellSize = Math.Sqrt(sceneArea / targetCells);
            double avgSpan = sumSpan / validCount;
            double cellSize = Math.Max(1e-3, Math.Max(areaCellSize, avgSpan * 2.0));
            _invCellSize = 1.0 / cellSize;

            for (int i = 0; i < count; i++)
            {
                var ent = entities[i];
                if (ent == null) continue;
                BoundingBox2D b = ent.GetBounds();
                if (b.IsEmpty) continue;

                int minCx = WorldToCell(b.MinX, _originX);
                int maxCx = WorldToCell(b.MaxX, _originX);
                int minCy = WorldToCell(b.MinY, _originY);
                int maxCy = WorldToCell(b.MaxY, _originY);

                long spanX = (long)maxCx - minCx + 1;
                long spanY = (long)maxCy - minCy + 1;

                // Çok geniş alan kaplayan büyük çerçeve/çizgileri hücreleri şişirmemek için ayrı listede tut
                if (spanX > MaxCellsPerEntityAxis || spanY > MaxCellsPerEntityAxis || (spanX * spanY) > 196)
                {
                    _largeEntities.Add(ent);
                    continue;
                }

                for (int cy = minCy; cy <= maxCy; cy++)
                {
                    for (int cx = minCx; cx <= maxCx; cx++)
                    {
                        long key = PackCellKey(cx, cy);
                        if (!_cells.TryGetValue(key, out List<CadEntity> bucket))
                        {
                            bucket = new List<CadEntity>(4);
                            _cells[key] = bucket;
                        }
                        bucket.Add(ent);
                    }
                }
            }
        }

        public void Query(BoundingBox2D queryBox, List<CadEntity> results)
        {
            results.Clear();
            if (queryBox.IsEmpty)
                return;

            int stamp = Interlocked.Increment(ref _globalStampCounter);
            if (stamp == int.MaxValue || stamp <= 0)
            {
                // Taşma durumunda tüm damgaları sıfırlamak yerine güvenli pozitif değer üret
                stamp = 1;
            }

            for (int i = 0; i < _largeEntities.Count; i++)
            {
                var ent = _largeEntities[i];
                if (ent.GetBounds().Intersects(queryBox))
                {
                    ent.SpatialQueryStamp = stamp;
                    results.Add(ent);
                }
            }

            if (_cells.Count == 0)
                return;

            int minCx = WorldToCell(queryBox.MinX, _originX);
            int maxCx = WorldToCell(queryBox.MaxX, _originX);
            int minCy = WorldToCell(queryBox.MinY, _originY);
            int maxCy = WorldToCell(queryBox.MaxY, _originY);

            long spanCells = ((long)maxCx - minCx + 1) * ((long)maxCy - minCy + 1);

            // Sorgu alanı tüm hücre tablosundan çok daha genişse doğrudan mevcut hücreleri tara
            if (spanCells > _cells.Count * 2L)
            {
                foreach (var kv in _cells)
                {
                    var bucket = kv.Value;
                    for (int i = 0; i < bucket.Count; i++)
                    {
                        var ent = bucket[i];
                        if (ent.SpatialQueryStamp == stamp) continue;
                        ent.SpatialQueryStamp = stamp;
                        if (ent.GetBounds().Intersects(queryBox))
                            results.Add(ent);
                    }
                }
                return;
            }

            for (int cy = minCy; cy <= maxCy; cy++)
            {
                for (int cx = minCx; cx <= maxCx; cx++)
                {
                    if (_cells.TryGetValue(PackCellKey(cx, cy), out List<CadEntity> bucket))
                    {
                        for (int i = 0; i < bucket.Count; i++)
                        {
                            var ent = bucket[i];
                            if (ent.SpatialQueryStamp == stamp) continue;
                            ent.SpatialQueryStamp = stamp;
                            if (ent.GetBounds().Intersects(queryBox))
                                results.Add(ent);
                        }
                    }
                }
            }
        }

        private int WorldToCell(double coord, double origin)
        {
            double rel = (coord - origin) * _invCellSize;
            if (rel >= int.MaxValue - 2) return int.MaxValue - 2;
            if (rel <= int.MinValue + 2) return int.MinValue + 2;
            return (int)Math.Floor(rel);
        }

        private static long PackCellKey(int cx, int cy)
        {
            return ((long)cx << 32) | (uint)cy;
        }
    }
}
