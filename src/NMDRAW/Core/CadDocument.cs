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
        private readonly Dictionary<string, CadLayer> _layerMap = new Dictionary<string, CadLayer>(StringComparer.OrdinalIgnoreCase);

        public IReadOnlyList<CadEntity> Entities => _entities;
        public List<CadLayer> Layers { get; } = new List<CadLayer>();
        public UndoRedoManager UndoRedo { get; } = new UndoRedoManager();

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
                NotifyDocumentChanged();
                NotifySelectionChanged();
            };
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
                foreach (var e in list)
                    PrepareNewEntity(e);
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
            if (!_entities.Contains(entity))
                _entities.Add(entity);
        }

        internal void RemoveEntityInternal(CadEntity entity)
        {
            _entities.Remove(entity);
        }

        public void ClearAll()
        {
            _entities.Clear();
            InitializeDefaultLayers();
            UndoRedo.Clear();
            CurrentFilePath = null;
            IsModified = false;
            NotifyDocumentChanged();
            NotifySelectionChanged();
        }

        public void LoadEntitiesDirect(IEnumerable<CadEntity> entities)
        {
            _entities.Clear();
            if (entities != null)
                _entities.AddRange(entities);
            UndoRedo.Clear();
            IsModified = false;
            NotifyDocumentChanged();
            NotifySelectionChanged();
        }

        public List<CadEntity> GetSelectedEntities()
        {
            return _entities.Where(e => e.IsSelected).ToList();
        }

        public void ClearSelection()
        {
            bool anyChanged = false;
            foreach (var e in _entities)
            {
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

            // Son çizilen nesneye öncelik ver
            for (int i = _entities.Count - 1; i >= 0; i--)
            {
                var entity = _entities[i];
                if (_layerMap.TryGetValue(entity.Layer ?? "0", out CadLayer layer) && (!layer.IsVisible || layer.IsLocked))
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
            for (int i = _entities.Count - 1; i >= 0; i--)
            {
                var entity = _entities[i];
                if (_layerMap.TryGetValue(entity.Layer ?? "0", out CadLayer layer) && (!layer.IsVisible || layer.IsLocked))
                    continue;

                if (entity.DistanceTo(worldPoint, out _) <= worldTolerance)
                    hits.Add(entity);
            }
            return hits;
        }

        public int SelectAll()
        {
            int count = 0;
            foreach (var entity in _entities)
            {
                if (_layerMap.TryGetValue(entity.Layer ?? "0", out CadLayer layer) && (!layer.IsVisible || layer.IsLocked))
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

            int count = 0;
            foreach (var entity in _entities)
            {
                if (_layerMap.TryGetValue(entity.Layer ?? "0", out CadLayer layer) && (!layer.IsVisible || layer.IsLocked))
                    continue;

                CadColor entColor = ResolveEntityColor(entity);
                bool match = selected.Any(s =>
                    string.Equals(s.EntityTypeName, entity.EntityTypeName, StringComparison.OrdinalIgnoreCase) &&
                    ResolveEntityColor(s).Equals(entColor));

                if (match)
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

            int count = 0;
            foreach (var entity in _entities)
            {
                if (_layerMap.TryGetValue(entity.Layer ?? "0", out CadLayer layer) && (!layer.IsVisible || layer.IsLocked))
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

            foreach (var e in _entities)
            {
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
                foreach (var e in _entities)
                    e.IsSelected = false;
            }

            int count = 0;
            foreach (var entity in _entities)
            {
                if (_layerMap.TryGetValue(entity.Layer ?? "0", out CadLayer layer) && (!layer.IsVisible || layer.IsLocked))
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
            foreach (var e in _entities)
            {
                if (e.IsSelected)
                    extents.Include(e.GetBounds());
            }
            return extents;
        }

        public BoundingBox2D GetExtents()
        {
            var extents = BoundingBox2D.Empty;
            foreach (var e in _entities)
            {
                extents.Include(e.GetBounds());
            }
            return extents;
        }

        public void NotifyDocumentChanged() => DocumentChanged?.Invoke(this, EventArgs.Empty);
        public void NotifySelectionChanged() => SelectionChanged?.Invoke(this, EventArgs.Empty);
    }
}
