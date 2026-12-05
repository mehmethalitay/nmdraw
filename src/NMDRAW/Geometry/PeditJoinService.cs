using System;
using System.Collections.Generic;
using System.Linq;
using NMDRAW.Core;
using NMDRAW.Core.Entities;

namespace NMDRAW.Geometry
{
    public class PeditJoinResult
    {
        public List<CadEntity> RemovedEntities { get; } = new List<CadEntity>();
        public List<CadPolyline> CreatedPolylines { get; } = new List<CadPolyline>();
        public int JoinedEntityCount => RemovedEntities.Count;
        public int ClosedContourCount => CreatedPolylines.Count(p => p.IsClosed);
    }

    public class PeditJoinService
    {
        public const double DefaultJoinTolerance = 0.01;

        private sealed class DirectedChain
        {
            public List<CadEntity> Sources { get; } = new List<CadEntity>();
            public List<PolylineVertex> Vertices { get; set; } = new List<PolylineVertex>();
            public string Layer { get; set; } = "0";
            public CadColor Color { get; set; } = CadColor.ByLayer;

            public Point2D Head => Vertices[0].Position;
            public Point2D Tail => Vertices[Vertices.Count - 1].Position;

            public void ReverseInPlace()
            {
                int n = Vertices.Count;
                if (n < 2) return;

                var rev = new List<PolylineVertex>(n);
                for (int k = 0; k < n - 1; k++)
                {
                    // İleri yöndeki V_{n-2-k} -> V_{n-1-k} segmentinin tersi: bulge negatiflenir
                    Point2D pos = Vertices[n - 1 - k].Position;
                    double negBulge = -Vertices[n - 2 - k].Bulge;
                    rev.Add(new PolylineVertex(pos, negBulge));
                }
                rev.Add(new PolylineVertex(Vertices[0].Position, 0.0));
                Vertices = rev;
            }
        }

        public PeditJoinResult JoinEntities(IEnumerable<CadEntity> candidates, double tolerance = DefaultJoinTolerance)
        {
            var result = new PeditJoinResult();
            if (candidates == null) return result;

            double tol = Math.Max(1e-6, tolerance);
            double closeTol = Math.Max(tol, DefaultJoinTolerance);

            var pool = new List<DirectedChain>();
            foreach (var ent in candidates)
            {
                var chain = ToChain(ent);
                if (chain != null)
                    pool.Add(chain);
            }

            if (pool.Count == 0)
                return result;

            // Açgözlü en-yakın-uç birleştirme döngüsü
            while (pool.Count > 0)
            {
                DirectedChain active = pool[0];
                pool.RemoveAt(0);

                bool mergedAny = true;
                while (mergedAny && pool.Count > 0)
                {
                    mergedAny = false;
                    int bestIdx = -1;
                    int bestCase = -1; // 0: Tail-Head, 1: Tail-Tail, 2: Head-Tail, 3: Head-Head
                    double bestDist = tol;

                    for (int i = 0; i < pool.Count; i++)
                    {
                        var other = pool[i];

                        double dTailHead = active.Tail.DistanceTo(other.Head);
                        if (dTailHead <= bestDist)
                        {
                            bestDist = dTailHead;
                            bestIdx = i;
                            bestCase = 0;
                        }

                        double dTailTail = active.Tail.DistanceTo(other.Tail);
                        if (dTailTail <= bestDist)
                        {
                            bestDist = dTailTail;
                            bestIdx = i;
                            bestCase = 1;
                        }

                        double dHeadTail = active.Head.DistanceTo(other.Tail);
                        if (dHeadTail <= bestDist)
                        {
                            bestDist = dHeadTail;
                            bestIdx = i;
                            bestCase = 2;
                        }

                        double dHeadHead = active.Head.DistanceTo(other.Head);
                        if (dHeadHead <= bestDist)
                        {
                            bestDist = dHeadHead;
                            bestIdx = i;
                            bestCase = 3;
                        }
                    }

                    if (bestIdx >= 0)
                    {
                        var match = pool[bestIdx];
                        pool.RemoveAt(bestIdx);

                        switch (bestCase)
                        {
                            case 0: // active.Tail == match.Head
                                AppendChain(active, match);
                                break;

                            case 1: // active.Tail == match.Tail
                                match.ReverseInPlace();
                                AppendChain(active, match);
                                break;

                            case 2: // active.Head == match.Tail
                                PrependChain(match, active);
                                break;

                            case 3: // active.Head == match.Head
                                match.ReverseInPlace(); // artık match.Tail == active.Head
                                PrependChain(match, active);
                                break;
                        }

                        mergedAny = true;
                    }
                }

                // Başlangıç ve bitiş noktaları tolerans içinde buluşuyorsa kapalı kontur yap
                bool isClosed = false;
                if (active.Vertices.Count >= 3 && active.Head.DistanceTo(active.Tail) <= closeTol)
                {
                    bool hasCurvedSeg = active.Vertices.Take(active.Vertices.Count - 1).Any(v => Math.Abs(v.Bulge) > 1e-6);
                    // Düz poligon için en az 3 kenar (4 nokta), yaylı kontur için en az 2 kenar (3 nokta: örn. D-profili veya 2 yarım yay)
                    if (active.Vertices.Count >= 4 || (active.Vertices.Count >= 3 && hasCurvedSeg))
                    {
                        Point2D midClosure = Point2D.Midpoint(active.Head, active.Tail);
                        active.Vertices[0] = new PolylineVertex(midClosure, active.Vertices[0].Bulge);
                        active.Vertices.RemoveAt(active.Vertices.Count - 1);
                        isClosed = true;
                    }
                }

                // Birden fazla parça birleştiyse veya tekil açık nesne kapandıysa ya da tekil Line/Arc polyline'a çevrildiyse kaydet
                if (active.Sources.Count >= 2 || isClosed || !(active.Sources[0] is CadPolyline))
                {
                    // Tekil birleşmemiş Line/Arc varsa yalnızca seçili grupta tek başına seçilmişse veya dönüşüm isteniyorsa dönüştür;
                    // birden çok nesne seçilmişse yalnızca gerçekten birleşenleri veya kapananları dönüştürmek kafa karışıklığını önler.
                    if (active.Sources.Count >= 2 || isClosed)
                    {
                        var poly = new CadPolyline(active.Vertices, isClosed)
                        {
                            Layer = active.Layer,
                            Color = active.Color
                        };
                        result.RemovedEntities.AddRange(active.Sources);
                        result.CreatedPolylines.Add(poly);
                    }
                }
            }

            return result;
        }

        private static void AppendChain(DirectedChain target, DirectedChain suffix)
        {
            int lastIdx = target.Vertices.Count - 1;
            Point2D weldPos = Point2D.Midpoint(target.Vertices[lastIdx].Position, suffix.Vertices[0].Position);
            // Eklenen zincirin ilk segment bulge değerini birleşim köşesine aktar
            target.Vertices[lastIdx] = new PolylineVertex(weldPos, suffix.Vertices[0].Bulge);

            for (int i = 1; i < suffix.Vertices.Count; i++)
                target.Vertices.Add(suffix.Vertices[i]);

            target.Sources.AddRange(suffix.Sources);
        }

        private static void PrependChain(DirectedChain prefix, DirectedChain target)
        {
            int pLast = prefix.Vertices.Count - 1;
            Point2D weldPos = Point2D.Midpoint(prefix.Vertices[pLast].Position, target.Vertices[0].Position);

            var combined = new List<PolylineVertex>(prefix.Vertices.Count + target.Vertices.Count - 1);
            for (int i = 0; i < pLast; i++)
                combined.Add(prefix.Vertices[i]);

            combined.Add(new PolylineVertex(weldPos, target.Vertices[0].Bulge));
            for (int i = 1; i < target.Vertices.Count; i++)
                combined.Add(target.Vertices[i]);

            target.Vertices = combined;
            target.Sources.InsertRange(0, prefix.Sources);
        }

        private static DirectedChain ToChain(CadEntity entity)
        {
            switch (entity)
            {
                case CadLine line:
                    if (line.Length <= 1e-6) return null;
                    var lineChain = new DirectedChain
                    {
                        Layer = line.Layer,
                        Color = line.Color
                    };
                    lineChain.Sources.Add(line);
                    lineChain.Vertices.Add(new PolylineVertex(line.Start, 0.0));
                    lineChain.Vertices.Add(new PolylineVertex(line.End, 0.0));
                    return lineChain;

                case CadArc arc:
                    if (arc.ArcLength <= 1e-6) return null;
                    // CadArc tanımı gereği StartPoint -> EndPoint yönünde CCW ilerler:
                    // bulge = +tan(sweepRad / 4.0)  (ters çevrilirse ReverseInPlace içinde negatif olur)
                    double sweepRad = arc.SweepAngle * Math.PI / 180.0;
                    double bulge = Math.Tan(sweepRad * 0.25);

                    var arcChain = new DirectedChain
                    {
                        Layer = arc.Layer,
                        Color = arc.Color
                    };
                    arcChain.Sources.Add(arc);
                    arcChain.Vertices.Add(new PolylineVertex(arc.StartPoint, bulge));
                    arcChain.Vertices.Add(new PolylineVertex(arc.EndPoint, 0.0));
                    return arcChain;

                case CadPolyline poly:
                    if (poly.IsClosed || poly.Vertices.Count < 2) return null;
                    var polyChain = new DirectedChain
                    {
                        Layer = poly.Layer,
                        Color = poly.Color
                    };
                    polyChain.Sources.Add(poly);
                    for (int i = 0; i < poly.Vertices.Count; i++)
                    {
                        double b = (i == poly.Vertices.Count - 1) ? 0.0 : poly.Vertices[i].Bulge;
                        polyChain.Vertices.Add(new PolylineVertex(poly.Vertices[i].Position, b));
                    }
                    return polyChain;

                default:
                    return null;
            }
        }
    }
}
