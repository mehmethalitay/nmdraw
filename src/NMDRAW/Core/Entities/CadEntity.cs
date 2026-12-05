using System;
using NMDRAW.Geometry;

namespace NMDRAW.Core.Entities
{
    public abstract class CadEntity
    {
        public Guid Id { get; } = Guid.NewGuid();
        public string Layer { get; set; } = "0";
        public CadColor Color { get; set; } = CadColor.ByLayer;
        public string LineType { get; set; } = "Continuous";
        public bool IsSelected { get; set; }

        internal int DrawOrderIndex;
        internal int SpatialQueryStamp;

        public virtual void InvalidateCache() { }

        public abstract string EntityTypeName { get; }

        public abstract BoundingBox2D GetBounds();

        public abstract double DistanceTo(Point2D point, out Point2D closestPoint);

        public virtual bool HitTestWindow(BoundingBox2D selectionBox, bool crossing)
        {
            var bounds = GetBounds();
            if (bounds.IsEmpty) return false;

            if (!crossing)
                return selectionBox.Contains(bounds);

            return selectionBox.Intersects(bounds);
        }

        public abstract CadEntity Clone();

        protected void CopyBaseTo(CadEntity target)
        {
            target.Layer = Layer;
            target.Color = Color;
            target.LineType = LineType;
        }
    }
}
