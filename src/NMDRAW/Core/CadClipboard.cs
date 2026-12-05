using System.Collections.Generic;
using System.Linq;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;

namespace NMDRAW.Core
{
    /// <summary>
    /// Uygulama içi CAD Pano (Ctrl+C, Ctrl+Shift+C, Ctrl+X, Ctrl+V, Ctrl+Shift+V) yöneticisi.
    /// </summary>
    public static class CadClipboard
    {
        private static readonly List<CadEntity> _items = new List<CadEntity>();

        public static Point2D BasePoint { get; private set; } = Point2D.Zero;
        public static bool HasItems => _items.Count > 0;
        public static int Count => _items.Count;

        public static int Copy(IEnumerable<CadEntity> entities, Point2D? customBasePoint = null)
        {
            _items.Clear();
            if (entities == null) return 0;

            var extents = BoundingBox2D.Empty;
            foreach (var ent in entities)
            {
                if (ent == null) continue;
                var clone = ent.Clone();
                clone.IsSelected = false;
                _items.Add(clone);
                extents.Include(clone.GetBounds());
            }

            if (_items.Count == 0)
                return 0;

            if (customBasePoint.HasValue)
            {
                BasePoint = customBasePoint.Value;
            }
            else if (!extents.IsEmpty)
            {
                BasePoint = new Point2D(extents.MinX, extents.MinY);
            }
            else
            {
                BasePoint = Point2D.Zero;
            }

            return _items.Count;
        }

        public static List<CadEntity> GetClonesAtTarget(Point2D targetPoint)
        {
            double dx = targetPoint.X - BasePoint.X;
            double dy = targetPoint.Y - BasePoint.Y;
            return _items.Select(e => EntityTransformService.TranslateClone(e, dx, dy)).ToList();
        }

        public static List<CadEntity> GetClonesAtOriginalCoordinates()
        {
            return _items.Select(e => e.Clone()).ToList();
        }
    }
}
