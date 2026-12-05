using System;
using System.Collections.Generic;
using System.Globalization;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;
using NMDRAW.Rendering;
using SkiaSharp;

namespace NMDRAW.Tools.Modify
{
    /// <summary>
    /// Noktadan Böl (Break at Point — BR): Çizgi, yay veya kapalı konturu seçilen tam noktadan
    /// iki ayrı parçaya böler veya kapalı konturun CNC tel/bıçak giriş noktasını o noktadan açar.
    /// </summary>
    public class BreakAtPointTool : IEditorTool
    {
        private enum Step { SelectEntity, PickBreakPoint }

        private static readonly SKPaint SplitCrossPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 2.4f,
            Color = new SKColor(0xFF, 0x45, 0x00),
            IsAntialias = true
        };

        private EditorContext _ctx;
        private Step _step;
        private CadEntity _targetEntity;
        private Point2D? _projectedBreakPt;

        public string Name => "BREAK";
        public bool ShowPickbox => _step == Step.SelectEntity;
        public IEnumerable<Point2D> GetExtraSnapPoints() => null;
        public Point2D? GetDynamicBasePoint() => null;

        public void OnActivate(EditorContext context)
        {
            _ctx = context;
            _targetEntity = null;
            _projectedBreakPt = null;
            _ctx.LogMessage("Komut: BR (Break at Point — Noktadan Böl)");

            var pre = _ctx.Document.GetSelectedEntities();
            if (pre.Count == 1 && IsBreakable(pre[0]))
            {
                _targetEntity = pre[0];
                _step = Step.PickBreakPoint;
                _ctx.SetPrompt("BREAK — Nesneyi böleceğiniz noktayı tıklayın (OSNAP aktif):");
            }
            else
            {
                _ctx.Document.ClearSelection();
                _step = Step.SelectEntity;
                _ctx.SetPrompt("BREAK — Bölünecek çizgi, yay veya konturu seçin:");
            }
        }

        private static bool IsBreakable(CadEntity e)
        {
            return e is CadLine || e is CadArc || e is CadPolyline || e is CadCircle;
        }

        public void OnCancel()
        {
            _targetEntity = null;
            _projectedBreakPt = null;
        }

        public void OnMouseMove(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, bool hasSnap)
        {
            if (_step == Step.PickBreakPoint && _targetEntity != null)
            {
                Point2D query = hasSnap ? snappedOrConstrainedWorld : rawWorld;
                _targetEntity.DistanceTo(query, out Point2D closest);
                _projectedBreakPt = closest;
                _ctx.RequestRedraw();
            }
        }

        public void OnMouseDown(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, int mouseButton, bool isShiftDown, bool hasSnap)
        {
            if (mouseButton == 1)
            {
                _ctx.ReturnToDefaultTool();
                return;
            }
            if (mouseButton != 0) return;

            if (_step == Step.SelectEntity)
            {
                double pickTol = 7.5 / Math.Max(_ctx.Camera.ZoomScale, 1e-6);
                var hit = _ctx.Document.FindEntityAt(rawWorld, pickTol);
                if (hit != null && IsBreakable(hit))
                {
                    _ctx.Document.ClearSelection();
                    hit.IsSelected = true;
                    _ctx.Document.NotifySelectionChanged();
                    _targetEntity = hit;
                    _step = Step.PickBreakPoint;
                    _ctx.SetPrompt("BREAK — Bölme / CNC giriş noktasını tıklayın:");
                    _ctx.RequestRedraw();
                }
                return;
            }

            if (_step == Step.PickBreakPoint && _targetEntity != null)
            {
                Point2D query = hasSnap ? snappedOrConstrainedWorld : rawWorld;
                _targetEntity.DistanceTo(query, out Point2D splitPt);
                ExecuteBreakAt(_targetEntity, splitPt);
            }
        }

        public void OnMouseUp(Point2D snappedOrConstrainedWorld, SKPoint screenPos, int mouseButton) { }

        public bool OnCommandInput(string input)
        {
            string trimmed = (input ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                _ctx.ReturnToDefaultTool();
                return true;
            }

            if (_step == Step.PickBreakPoint && _targetEntity != null &&
                CommandInputParser.TryParsePointOrDistance(trimmed, null, Point2D.Zero, false, out Point2D pt))
            {
                _targetEntity.DistanceTo(pt, out Point2D splitPt);
                ExecuteBreakAt(_targetEntity, splitPt);
                return true;
            }
            return false;
        }

        private void ExecuteBreakAt(CadEntity entity, Point2D splitPt)
        {
            List<CadEntity> resultParts = new List<CadEntity>();

            if (entity is CadCircle circle)
            {
                // Çemberi seçilen giriş noktasından ve karşı (180°) noktasından iki yarım yaya böl
                double ang = circle.Center.AngleToDegrees(splitPt);
                double opp = GeometryMath.NormalizeAngleDegrees(ang + 180.0);
                resultParts.Add(new CadArc(circle.Center, circle.Radius, ang, opp) { Layer = circle.Layer, Color = circle.Color, LineType = circle.LineType });
                resultParts.Add(new CadArc(circle.Center, circle.Radius, opp, ang) { Layer = circle.Layer, Color = circle.Color, LineType = circle.LineType });
            }
            else if (entity is CadPolyline poly && poly.IsClosed)
            {
                // Kapalı konturu tam seçilen noktadan açarak CNC tel giriş/çıkış başlangıcı yap
                var opened = OpenClosedPolylineAtPoint(poly, splitPt);
                if (opened != null)
                    resultParts.Add(opened);
            }
            else if (entity is CadPolyline openPoly && !openPoly.IsClosed)
            {
                resultParts = SplitOpenPolylineIntoTwo(openPoly, splitPt);
            }
            else
            {
                resultParts = IntersectionSolver.SplitEntityAtPoints(entity, new[] { splitPt }, 1e-6);
            }

            if (resultParts.Count >= 2 || (entity is CadPolyline cp && cp.IsClosed && resultParts.Count == 1))
            {
                _ctx.Document.ClearSelection();
                _ctx.Document.ApplyBatchEditWithUndo(new[] { entity }, resultParts, "Noktadan Böl (Break)");
                _ctx.LogMessage(string.Format(
                    CultureInfo.InvariantCulture,
                    "Nesne ({0:F3}, {1:F3}) noktasından bölündü ({2} parça).",
                    splitPt.X,
                    splitPt.Y,
                    resultParts.Count));
            }
            else
            {
                _ctx.LogMessage("Uç nokta seçildi; bölmek için nesnenin iç kısmından bir nokta tıklayın.");
            }

            _ctx.ReturnToDefaultTool();
        }

        private static CadPolyline OpenClosedPolylineAtPoint(CadPolyline poly, Point2D splitPt)
        {
            int segCount = poly.SegmentCount;
            int hitSeg = -1;
            double bestD = double.PositiveInfinity;

            for (int s = 0; s < segCount; s++)
            {
                poly.GetSegment(s, out Point2D p1, out Point2D p2, out double bulge);
                double d = Math.Abs(bulge) > 1e-6 && GeometryMath.TryBulgeToArc(p1, p2, bulge, out Point2D c, out double r, out double sd, out double ed)
                    ? GeometryMath.DistancePointToArc(splitPt, c, r, sd, ed, out _)
                    : GeometryMath.DistancePointToSegment(splitPt, p1, p2, out _);

                if (d < bestD)
                {
                    bestD = d;
                    hitSeg = s;
                }
            }

            if (hitSeg < 0) return null;

            var newVerts = new List<PolylineVertex>();
            newVerts.Add(new PolylineVertex(splitPt, 0.0));

            int n = poly.Vertices.Count;
            for (int step = 1; step <= n; step++)
            {
                int vIdx = (hitSeg + step) % n;
                double b = (step == n) ? 0.0 : poly.Vertices[vIdx].Bulge;
                if (poly.Vertices[vIdx].Position.DistanceTo(newVerts[newVerts.Count - 1].Position) > 1e-6)
                    newVerts.Add(new PolylineVertex(poly.Vertices[vIdx].Position, b));
            }

            if (newVerts[newVerts.Count - 1].Position.DistanceTo(splitPt) > 1e-6)
                newVerts.Add(new PolylineVertex(splitPt, 0.0));

            return new CadPolyline(newVerts, isClosed: false)
            {
                Layer = poly.Layer,
                Color = poly.Color,
                LineType = poly.LineType
            };
        }

        private static List<CadEntity> SplitOpenPolylineIntoTwo(CadPolyline poly, Point2D splitPt)
        {
            int segCount = poly.SegmentCount;
            int hitSeg = -1;
            double bestD = double.PositiveInfinity;

            for (int s = 0; s < segCount; s++)
            {
                poly.GetSegment(s, out Point2D p1, out Point2D p2, out _);
                double d = GeometryMath.DistancePointToSegment(splitPt, p1, p2, out _);
                if (d < bestD) { bestD = d; hitSeg = s; }
            }

            if (hitSeg < 0) return new List<CadEntity>();

            var firstVerts = new List<PolylineVertex>();
            for (int i = 0; i <= hitSeg; i++)
            {
                double b = (i == hitSeg) ? 0.0 : poly.Vertices[i].Bulge;
                firstVerts.Add(new PolylineVertex(poly.Vertices[i].Position, b));
            }
            if (firstVerts[firstVerts.Count - 1].Position.DistanceTo(splitPt) > 1e-6)
                firstVerts.Add(new PolylineVertex(splitPt, 0.0));

            var secondVerts = new List<PolylineVertex> { new PolylineVertex(splitPt, 0.0) };
            for (int i = hitSeg + 1; i < poly.Vertices.Count; i++)
            {
                if (poly.Vertices[i].Position.DistanceTo(secondVerts[secondVerts.Count - 1].Position) > 1e-6)
                    secondVerts.Add(poly.Vertices[i]);
            }

            var outList = new List<CadEntity>();
            if (firstVerts.Count >= 2)
                outList.Add(new CadPolyline(firstVerts, false) { Layer = poly.Layer, Color = poly.Color, LineType = poly.LineType });
            if (secondVerts.Count >= 2)
                outList.Add(new CadPolyline(secondVerts, false) { Layer = poly.Layer, Color = poly.Color, LineType = poly.LineType });
            return outList;
        }

        public void RenderPreview(SKCanvas canvas, ViewportCamera camera)
        {
            if (_step == Step.PickBreakPoint && _projectedBreakPt.HasValue)
            {
                camera.WorldToScreenDouble(_projectedBreakPt.Value.X, _projectedBreakPt.Value.Y, out double sx, out double sy);
                float fx = (float)sx;
                float fy = (float)sy;
                canvas.DrawLine(fx - 7f, fy - 7f, fx + 7f, fy + 7f, SplitCrossPaint);
                canvas.DrawLine(fx - 7f, fy + 7f, fx + 7f, fy - 7f, SplitCrossPaint);
            }
        }
    }
}
