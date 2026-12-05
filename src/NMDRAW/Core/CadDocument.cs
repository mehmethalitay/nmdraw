using System;
using System.Collections.Generic;
using System.Linq;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;

namespace NMDRAW.Core
{
    public class CadDocument
    {
        private readonly List<CadEntity> _entities = new List<CadEntity>();
        private readonly HashSet<CadEntity> _entitySet = new HashSet<CadEntity>();
        private readonly Dictionary<string, CadLayer> _layerMap = new Dictionary<string, CadLayer>(StringComparer.OrdinalIgnoreCase);

        private readonly SpatialIndex2D _spatialIndex = new SpatialIndex2D();
        private readonly List<CadEntity> _queryScratch = new List<CadEntity>(128);
        private bool _spatialIndexDirty = true;
        private BoundingBox2D _cachedExtents = BoundingBox2D.Empty;
        private bool _extentsDirty = true;

        public IReadOnlyList<CadEntity> Entities => _entities;
        public List<CadLayer> Layers { get; } = new List<CadLayer>();
        public UndoRedoManager UndoRedo { get; } = new UndoRedoManager();

        public int DocumentRevision { get; private set; } = 1;
        public int SelectionRevision { get; private set; } = 1;

        public string ActiveLayerName { get; set; } = "0";
        public CadColor ActiveColor { get; set; } = CadColor.ByLayer;
        public string ActiveLineType { get; set; } = "Continuous";
        public string CurrentFilePath { get; set; }
        public bool IsModified { get; set; }

        public event EventHandler DocumentChanged;
        public event EventHandler SelectionChanged;

        public CadDocument()
        {
            InitializeDefaultLayers();
            UndoRedo.StateChanged += (s, e) =>
            {
                IsModified = true;
                MarkGeometryDirty();
                NotifyDocumentChanged();
                NotifySelectionChanged();
            };
        }

        private void MarkGeometryDirty()
        {
            _spatialIndexDirty = true;
            _extentsDirty = true;
            unchecked { DocumentRevision++; }
        }

        private SpatialIndex2D EnsureSpatialIndex()
        {
            if (_spatialIndexDirty)
            {
                _spatialIndex.Rebuild(_entities);
                _spatialIndexDirty = false;
            }
            return _spatialIndex;
        }

        public void QuerySpatial(BoundingBox2D queryBox, List<CadEntity> results)
        {
            EnsureSpatialIndex().Query(queryBox, results);
        }

        public bool ContainsEntity(CadEntity entity)
        {
            return entity != null && _entitySet.Contains(entity);
        }

        public bool IsLayerVisible(string layerName)
        {
            if (string.IsNullOrEmpty(layerName)) return true;
            return !_layerMap.TryGetValue(layerName, out CadLayer layer) || layer.IsVisible;
        }

        public bool IsLayerSelectable(string layerName)
        {
            if (string.IsNullOrEmpty(layerName)) return true;
            return !_layerMap.TryGetValue(layerName, out CadLayer layer) || (layer.IsVisible && !layer.IsLocked);
        }

        public void InitializeDefaultLayers()
        {
            Layers.Clear();
            _layerMap.Clear();

            AddOrGetLayer("0", CadColor.White);
            AddOrGetLayer("KESIM", CadColor.Green);
            AddOrGetLayer("IC_KESIM", CadColor.Cyan);
            AddOrGetLayer("OLCU", CadColor.Yellow);
            AddOrGetLayer("REFERANS", CadColor.Red);

            ActiveLayerName = "0";
            ActiveColor = CadColor.ByLayer;
        }

        public CadLayer AddOrGetLayer(string name, CadColor defaultColor)
        {
            if (string.IsNullOrWhiteSpace(name))
                name = "0";

            if (_layerMap.TryGetValue(name, out CadLayer existing))
                return existing;

            var layer = new CadLayer(name.Trim(), defaultColor);
            Layers.Add(layer);
            _layerMap[layer.Name] = layer;
            return layer;
        }

        public CadColor ResolveEntityColor(CadEntity entity)
        {
            if (entity == null) return CadColor.White;
            if (!entity.Color.IsByLayer)
                return entity.Color;

            if (!string.IsNullOrEmpty(entity.Layer) && _layerMap.TryGetValue(entity.Layer, out CadLayer layer))
                return layer.Color;

            return CadColor.White;
        }

        public CadColor ResolvePreviewColor()
        {
            if (!ActiveColor.IsByLayer)
                return ActiveColor;

            if (_layerMap.TryGetValue(ActiveLayerName, out CadLayer layer))
                return layer.Color;

            return CadColor.White;
        }

        public void PrepareNewEntity(CadEntity entity)
        {
            entity.Layer = ActiveLayerName;
            entity.Color = ActiveColor;
            entity.LineType = ActiveLineType;
        }

        public void AddEntityWithUndo(CadEntity entity, string description = "Çizim")
        {
            if (entity == null) return;
            PrepareNewEntity(entity);
            UndoRedo.ExecuteAction(new AddEntitiesAction(this, entity, description));
        }

        public void AddEntitiesWithUndo(IEnumerable<CadEntity> entities, string description, bool applyActiveLayerColor = false)
        {
            if (entities == null) return;
            var list = entities.Where(e => e != null).ToList();
            if (list.Count == 0) return;

            if (applyActiveLayerColor)
            {
                for (int i = 0; i < list.Count; i++)
                    PrepareNewEntity(list[i]);
            }

            UndoRedo.ExecuteAction(new AddEntitiesAction(this, list, description));
        }

        public void ApplyBatchEditWithUndo(IEnumerable<CadEntity> toRemove, IEnumerable<CadEntity> toAdd, string description)
        {
            UndoRedo.ExecuteAction(new BatchEditAction(this, toRemove, toAdd, description));
        }

        public int DeleteSelectedWithUndo()
        {
            var selected = GetSelectedEntities();
            if (selected.Count == 0) return 0;

            UndoRedo.ExecuteAction(new RemoveEntitiesAction(this, selected, "Sil"));
            NotifySelectionChanged();
            return selected.Count;
        }

        internal void AddEntityInternal(CadEntity entity)
        {
            if (entity != null && _entitySet.Add(entity))
            {
                entity.DrawOrderIndex = _entities.Count;
                _entities.Add(entity);
                MarkGeometryDirty();
            }
        }

        internal void AddEntitiesBulkInternal(IReadOnlyList<CadEntity> entities)
        {
            if (entities == null || entities.Count == 0) return;
            bool addedAny = false;
            for (int i = 0; i < entities.Count; i++)
            {
                var ent = entities[i];
                if (ent != null && _entitySet.Add(ent))
                {
                    ent.DrawOrderIndex = _entities.Count;
                    _entities.Add(ent);
                    addedAny = true;
                }
            }
            if (addedAny)
                MarkGeometryDirty();
        }

        internal void RemoveEntityInternal(CadEntity entity)
        {
            if (entity != null && _entitySet.Remove(entity))
            {
                _entities.Remove(entity);
                MarkGeometryDirty();
            }
        }

        internal void RemoveEntitiesBulkInternal(IReadOnlyList<CadEntity> entitiesToRemove)
        {
            if (entitiesToRemove == null || entitiesToRemove.Count == 0) return;

            if (entitiesToRemove.Count == 1)
            {
                RemoveEntityInternal(entitiesToRemove[0]);
                return;
            }

            var removeSet = new HashSet<CadEntity>(entitiesToRemove);
            int removedCount = 0;
            for (int i = 0; i < entitiesToRemove.Count; i++)
            {
                var ent = entitiesToRemove[i];
                if (ent != null && _entitySet.Remove(ent))
                    removedCount++;
            }

            if (removedCount > 0)
            {
                _entities.RemoveAll(e => removeSet.Contains(e));
                MarkGeometryDirty();
            }
        }

        public void ClearAll()
        {
            _entities.Clear();
            _entitySet.Clear();
            InitializeDefaultLayers();
            UndoRedo.Clear();
            CurrentFilePath = null;
            IsModified = false;
            MarkGeometryDirty();
            NotifyDocumentChanged();
            NotifySelectionChanged();
        }

        public void LoadEntitiesDirect(IEnumerable<CadEntity> entities)
        {
            _entities.Clear();
            _entitySet.Clear();
            if (entities != null)
            {
                foreach (var ent in entities)
                {
                    if (ent != null && _entitySet.Add(ent))
                    {
                        ent.DrawOrderIndex = _entities.Count;
                        _entities.Add(ent);
                    }
                }
            }
            UndoRedo.Clear();
            IsModified = false;
            MarkGeometryDirty();
            NotifyDocumentChanged();
            NotifySelectionChanged();
        }

        public List<CadEntity> GetSelectedEntities()
        {
            var result = new List<CadEntity>();
            for (int i = 0; i < _entities.Count; i++)
            {
                var e = _entities[i];
                if (e.IsSelected)
                    result.Add(e);
            }
            return result;
        }

        public void ClearSelection()
        {
            bool anyChanged = false;
            for (int i = 0; i < _entities.Count; i++)
            {
                var e = _entities[i];
                if (e.IsSelected)
                {
                    e.IsSelected = false;
                    anyChanged = true;
                }
            }
            if (anyChanged)
                NotifySelectionChanged();
        }

        public CadEntity FindEntityAt(Point2D worldPoint, double worldTolerance)
        {
            CadEntity best = null;
            double bestDist = worldTolerance;
            int bestOrder = -1;

            if (_entities.Count > 96)
            {
                var searchBox = new BoundingBox2D(
                    worldPoint.X - worldTolerance,
                    worldPoint.Y - worldTolerance,
                    worldPoint.X + worldTolerance,
                    worldPoint.Y + worldTolerance);

                var candidates = new List<CadEntity>(32);
                EnsureSpatialIndex().Query(searchBox, candidates);

                for (int i = 0; i < candidates.Count; i++)
                {
                    var entity = candidates[i];
                    if (!IsLayerSelectable(entity.Layer))
                        continue;

                    double d = entity.DistanceTo(worldPoint, out _);
                    if (d < bestDist - 1e-9 || (Math.Abs(d - bestDist) <= 1e-9 && entity.DrawOrderIndex > bestOrder))
                    {
                        if (d <= worldTolerance)
                        {
                            bestDist = d;
                            best = entity;
                            bestOrder = entity.DrawOrderIndex;
                        }
                    }
                    else if (d <= bestDist)
                    {
                        bestDist = d;
                        best = entity;
                        bestOrder = entity.DrawOrderIndex;
                    }
                }
                return best;
            }

            // Küçük sahnelerde doğrudan son çizilenden geriye doğru tara
            for (int i = _entities.Count - 1; i >= 0; i--)
            {
                var entity = _entities[i];
                if (!IsLayerSelectable(entity.Layer))
                    continue;

                double d = entity.DistanceTo(worldPoint, out _);
                if (d <= bestDist)
                {
                    bestDist = d;
                    best = entity;
                }
            }
            return best;
        }

        public List<CadEntity> FindAllEntitiesAt(Point2D worldPoint, double worldTolerance)
        {
            var hits = new List<CadEntity>();

            if (_entities.Count > 96)
            {
                var searchBox = new BoundingBox2D(
                    worldPoint.X - worldTolerance,
                    worldPoint.Y - worldTolerance,
                    worldPoint.X + worldTolerance,
                    worldPoint.Y + worldTolerance);

                var candidates = new List<CadEntity>(32);
                EnsureSpatialIndex().Query(searchBox, candidates);
                candidates.Sort((a, b) => b.DrawOrderIndex.CompareTo(a.DrawOrderIndex));

                for (int i = 0; i < candidates.Count; i++)
                {
                    var entity = candidates[i];
                    if (!IsLayerSelectable(entity.Layer))
                        continue;

                    if (entity.DistanceTo(worldPoint, out _) <= worldTolerance)
                        hits.Add(entity);
                }
                return hits;
            }

            for (int i = _entities.Count - 1; i >= 0; i--)
            {
                var entity = _entities[i];
                if (!IsLayerSelectable(entity.Layer))
                    continue;

                if (entity.DistanceTo(worldPoint, out _) <= worldTolerance)
                    hits.Add(entity);
            }
            return hits;
        }

        public int SelectAll()
        {
            int count = 0;
            for (int i = 0; i < _entities.Count; i++)
            {
                var entity = _entities[i];
                if (!IsLayerSelectable(entity.Layer))
                    continue;
                entity.IsSelected = true;
                count++;
            }
            NotifySelectionChanged();
            return count;
        }

        public int SelectSimilar()
        {
            var selected = GetSelectedEntities();
            if (selected.Count == 0) return 0;

            var signatures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < selected.Count; i++)
            {
                var s = selected[i];
                CadColor c = ResolveEntityColor(s);
                signatures.Add(string.Concat(s.EntityTypeName, "|", c.R, ",", c.G, ",", c.B));
            }

            int count = 0;
            for (int i = 0; i < _entities.Count; i++)
            {
                var entity = _entities[i];
                if (!IsLayerSelectable(entity.Layer))
                    continue;

                CadColor entColor = ResolveEntityColor(entity);
                string key = string.Concat(entity.EntityTypeName, "|", entColor.R, ",", entColor.G, ",", entColor.B);
                if (signatures.Contains(key))
                {
                    entity.IsSelected = true;
                    count++;
                }
            }
            NotifySelectionChanged();
            return count;
        }

        public int SelectInLasso(IReadOnlyList<Point2D> lassoPolygon, bool crossing, bool unselect = false)
        {
            if (lassoPolygon == null || lassoPolygon.Count < 3)
                return 0;

            var lassoBounds = BoundingBox2D.Empty;
            for (int i = 0; i < lassoPolygon.Count; i++)
                lassoBounds.Include(lassoPolygon[i]);

            EnsureSpatialIndex().Query(lassoBounds, _queryScratch);

            int count = 0;
            for (int i = 0; i < _queryScratch.Count; i++)
            {
                var entity = _queryScratch[i];
                if (!IsLayerSelectable(entity.Layer))
                    continue;

                if (EntityHitTestLasso(entity, lassoPolygon, lassoBounds, crossing))
                {
                    if (unselect)
                    {
                        if (entity.IsSelected)
                        {
                            entity.IsSelected = false;
                            count++;
                        }
                    }
                    else
                    {
                        entity.IsSelected = true;
                        count++;
                    }
                }
            }
            NotifySelectionChanged();
            return count;
        }

        private static bool EntityHitTestLasso(CadEntity entity, IReadOnlyList<Point2D> lasso, BoundingBox2D lassoBounds, bool crossing)
        {
            var eb = entity.GetBounds();
            if (eb.IsEmpty || !lassoBounds.Intersects(eb))
                return false;

            var samples = new List<Point2D>();
            var chords = new List<(Point2D A, Point2D B)>();

            switch (entity)
            {
                case CadLine ln:
                    samples.Add(ln.Start);
                    samples.Add(ln.Midpoint);
                    samples.Add(ln.End);
                    chords.Add((ln.Start, ln.End));
                    break;

                case CadCircle cir:
                    for (int k = 0; k < 16; k++)
                    {
                        Point2D p1 = Point2D.Polar(cir.Center, cir.Radius, k * 22.5);
                        Point2D p2 = Point2D.Polar(cir.Center, cir.Radius, (k + 1) * 22.5);
                        samples.Add(p1);
                        chords.Add((p1, p2));
                    }
                    break;

                case CadArc arc:
                    double sw = arc.SweepAngle;
                    for (int k = 0; k <= 12; k++)
                    {
                        Point2D p = Point2D.Polar(arc.Center, arc.Radius, arc.StartAngle + sw * k / 12.0);
                        samples.Add(p);
                        if (k > 0) chords.Add((samples[samples.Count - 2], p));
                    }
                    break;

                case CadPolyline poly:
                    int sc = poly.SegmentCount;
                    for (int s = 0; s < sc; s++)
                    {
                        poly.GetSegment(s, out Point2D p1, out Point2D p2, out double bulge);
                        if (GeometryMath.TryBulgeToArc(p1, p2, bulge, out Point2D c, out double r, out double sDeg, out double eDeg))
                        {
                            double bsw = GeometryMath.GetSweepDegreesCCW(sDeg, eDeg);
                            Point2D prev = Point2D.Polar(c, r, sDeg);
                            samples.Add(prev);
                            for (int m = 1; m <= 8; m++)
                            {
                                Point2D cur = Point2D.Polar(c, r, sDeg + bsw * m / 8.0);
                                samples.Add(cur);
                                chords.Add((prev, cur));
                                prev = cur;
                            }
                        }
                        else
                        {
                            samples.Add(p1);
                            samples.Add(p2);
                            chords.Add((p1, p2));
                        }
                    }
                    break;

                default:
                    samples.Add(new Point2D(eb.MinX, eb.MinY));
                    samples.Add(new Point2D(eb.MaxX, eb.MinY));
                    samples.Add(new Point2D(eb.MaxX, eb.MaxY));
                    samples.Add(new Point2D(eb.MinX, eb.MaxY));
                    break;
            }

            if (!crossing)
            {
                for (int i = 0; i < samples.Count; i++)
                {
                    if (!GeometryMath.IsPointInPolygon(samples[i], lasso))
                        return false;
                }
                for (int i = 0; i < chords.Count; i++)
                {
                    if (GeometryMath.SegmentIntersectsPolygonEdges(chords[i].A, chords[i].B, lasso))
                        return false;
                }
                return samples.Count > 0;
            }
            else
            {
                for (int i = 0; i < samples.Count; i++)
                {
                    if (GeometryMath.IsPointInPolygon(samples[i], lasso))
                        return true;
                }
                for (int i = 0; i < chords.Count; i++)
                {
                    if (GeometryMath.SegmentIntersectsPolygonEdges(chords[i].A, chords[i].B, lasso))
                        return true;
                }
                return false;
            }
        }

        public void ComputeSelectionSummary(out int selectedCount, out BoundingBox2D bounds, out double totalPathLength)
        {
            selectedCount = 0;
            bounds = BoundingBox2D.Empty;
            totalPathLength = 0.0;

            for (int i = 0; i < _entities.Count; i++)
            {
                var e = _entities[i];
                if (!e.IsSelected) continue;
                selectedCount++;
                bounds.Include(e.GetBounds());

                switch (e)
                {
                    case CadLine ln:
                        totalPathLength += ln.Length;
                        break;
                    case CadPolyline pl:
                        totalPathLength += pl.TotalLength;
                        break;
                    case CadCircle cir:
                        totalPathLength += cir.Circumference;
                        break;
                    case CadArc arc:
                        totalPathLength += arc.ArcLength;
                        break;
                }
            }
        }

        public int SelectInBox(BoundingBox2D box, bool crossing, bool additive = true, bool unselect = false)
        {
            if (!additive && !unselect)
            {
                for (int i = 0; i < _entities.Count; i++)
                    _entities[i].IsSelected = false;
            }

            int count = 0;
            if (_entities.Count > 96)
            {
                EnsureSpatialIndex().Query(box, _queryScratch);
                for (int i = 0; i < _queryScratch.Count; i++)
                {
                    var entity = _queryScratch[i];
                    if (!IsLayerSelectable(entity.Layer))
                        continue;

                    if (entity.HitTestWindow(box, crossing))
                    {
                        if (unselect)
                        {
                            if (entity.IsSelected)
                            {
                                entity.IsSelected = false;
                                count++;
                            }
                        }
                        else
                        {
                            entity.IsSelected = true;
                            count++;
                        }
                    }
                }

                NotifySelectionChanged();
                return count;
            }

            for (int i = 0; i < _entities.Count; i++)
            {
                var entity = _entities[i];
                if (!IsLayerSelectable(entity.Layer))
                    continue;

                if (entity.HitTestWindow(box, crossing))
                {
                    if (unselect)
                    {
                        if (entity.IsSelected)
                        {
                            entity.IsSelected = false;
                            count++;
                        }
                    }
                    else
                    {
                        entity.IsSelected = true;
                        count++;
                    }
                }
            }

            NotifySelectionChanged();
            return count;
        }

        public BoundingBox2D GetSelectedExtents()
        {
            var extents = BoundingBox2D.Empty;
            for (int i = 0; i < _entities.Count; i++)
            {
                var e = _entities[i];
                if (e.IsSelected)
                    extents.Include(e.GetBounds());
            }
            return extents;
        }

        public BoundingBox2D GetExtents()
        {
            if (!_extentsDirty)
                return _cachedExtents;

            var extents = BoundingBox2D.Empty;
            for (int i = 0; i < _entities.Count; i++)
            {
                extents.Include(_entities[i].GetBounds());
            }
            _cachedExtents = extents;
            _extentsDirty = false;
            return extents;
        }

        public void NotifyDocumentChanged()
        {
            MarkGeometryDirty();
            DocumentChanged?.Invoke(this, EventArgs.Empty);
        }

        public void NotifySelectionChanged()
        {
            unchecked { SelectionRevision++; }
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
