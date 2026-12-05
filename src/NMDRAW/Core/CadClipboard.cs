using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;

namespace NMDRAW.Core
{
    /// <summary>
    /// Uygulama içi ve sistem panosuyla senkronize CAD Pano (Ctrl+C, Ctrl+Shift+C, Ctrl+X, Ctrl+V, Ctrl+Shift+V) yöneticisi.
    /// </summary>
    public static class CadClipboard
    {
        private const string InternalFormatName = "NMDRAW.InternalCadClipboard";

        [DllImport("user32.dll")]
        private static extern uint GetClipboardSequenceNumber();

        private static readonly List<CadEntity> _items = new List<CadEntity>();
        private static uint _lastInternalClipboardSeq;

        public static Point2D BasePoint { get; private set; } = Point2D.Zero;
        public static bool HasItems => _items.Count > 0;
        public static int Count => _items.Count;

        /// <summary>
        /// Son pano kopyalama işleminin NMDRAW içinden mi yoksa dışarıdan (AutoCAD, ekran alıntısı, tarayıcı, Explorer) mı yapıldığını belirler.
        /// </summary>
        public static bool IsLatestFromInternalCopy()
        {
            if (_items.Count == 0)
                return false;

            try
            {
                uint curSeq = GetClipboardSequenceNumber();
                if (curSeq != 0 && _lastInternalClipboardSeq != 0)
                    return curSeq == _lastInternalClipboardSeq;

                return Clipboard.ContainsData(InternalFormatName);
            }
            catch
            {
                return true;
            }
        }

        public static int Copy(IEnumerable<CadEntity> entities, Point2D? customBasePoint = null, bool markAsInternalSystemCopy = true)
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

            if (markAsInternalSystemCopy)
            {
                try
                {
                    var dataObj = new DataObject();
                    dataObj.SetData(InternalFormatName, "NMDRAW:" + _items.Count);
                    Clipboard.SetDataObject(dataObj, false);
                    _lastInternalClipboardSeq = GetClipboardSequenceNumber();
                }
                catch
                {
                    _lastInternalClipboardSeq = GetClipboardSequenceNumber();
                }
            }

            return _items.Count;
        }

        /// <summary>
        /// Dış kaynaktan (AutoCAD, SVG, Pano Görseli) okunan varlıkları sistem panosunu ezmeden imleçle yapıştırmaya hazırlar.
        /// </summary>
        public static int StageExternalItemsForPaste(IEnumerable<CadEntity> entities)
        {
            int count = Copy(entities, customBasePoint: null, markAsInternalSystemCopy: false);
            try
            {
                // Aynı dış pano içeriği tekrar Ctrl+V yapıldığında sistem panosu değişmediyse bile doğru algılansın
                _lastInternalClipboardSeq = 0;
            }
            catch { }
            return count;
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
