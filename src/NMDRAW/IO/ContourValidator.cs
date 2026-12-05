using System.Collections.Generic;
using NMDRAW.Core;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;

namespace NMDRAW.IO
{
    public static class ContourValidator
    {
        public const double DefaultTolerance = 0.01;

        private struct EntityEndpoint
        {
            public Point2D Point;
            public CadEntity Owner;
        }

        /// <summary>
        /// SheetCAM / CNC kesim öncesi başka bir nesnenin ucuna tolerans (0.01 mm) dahilinde bağlanmayan
        /// serbest (açık) çizgi, yay ve açık polyline uç noktalarını tespit eder.
        /// </summary>
        public static List<Point2D> FindOpenEndpoints(CadDocument document, double tolerance = DefaultTolerance)
        {
            var openPoints = new List<Point2D>();
            if (document == null) return openPoints;

            var endpoints = new List<EntityEndpoint>();

            foreach (var entity in document.Entities)
            {
                switch (entity)
                {
                    case CadLine line:
                        if (line.Length > 1e-6)
                        {
                            endpoints.Add(new EntityEndpoint { Point = line.Start, Owner = line });
                            endpoints.Add(new EntityEndpoint { Point = line.End, Owner = line });
                        }
                        break;

                    case CadArc arc:
                        if (arc.ArcLength > 1e-6)
                        {
                            endpoints.Add(new EntityEndpoint { Point = arc.StartPoint, Owner = arc });
                            endpoints.Add(new EntityEndpoint { Point = arc.EndPoint, Owner = arc });
                        }
                        break;

                    case CadPolyline poly:
                        if (!poly.IsClosed && poly.Vertices.Count >= 2)
                        {
                            Point2D first = poly.Vertices[0].Position;
                            Point2D last = poly.Vertices[poly.Vertices.Count - 1].Position;
                            // Kendi baş ve son noktası da açık ise her iki ucu havuza ekle
                            if (first.DistanceTo(last) > tolerance)
                            {
                                endpoints.Add(new EntityEndpoint { Point = first, Owner = poly });
                                endpoints.Add(new EntityEndpoint { Point = last, Owner = poly });
                            }
                        }
                        break;
                }
            }

            for (int i = 0; i < endpoints.Count; i++)
            {
                bool connected = false;
                for (int j = 0; j < endpoints.Count; j++)
                {
                    if (i == j) continue;
                    if (endpoints[i].Point.DistanceTo(endpoints[j].Point) <= tolerance)
                    {
                        connected = true;
                        break;
                    }
                }

                if (!connected)
                {
                    openPoints.Add(endpoints[i].Point);
                }
            }

            return openPoints;
        }
    }
}
