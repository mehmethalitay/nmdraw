using System;
using System.Collections.Generic;
using System.IO;
using NMDRAW.Geometry;
using NMDRAW.Rendering;

namespace NMDRAW.Core
{
    /// <summary>
    /// AutoCAD tarzı her çizim sekmesinin kendi bağımsız belgesini (CadDocument),
    /// kamera yakınlaştırma/kaydırma konumunu (ViewportCamera) ve açık kontur işaretlerini tutan oturum nesnesi.
    /// </summary>
    public class WorkspaceTabSession
    {
        public Guid Id { get; } = Guid.NewGuid();
        public int UntitledNumber { get; }
        public CadDocument Document { get; }
        public ViewportCamera Camera { get; }
        public List<Point2D> OpenContourMarkers { get; } = new List<Point2D>();
        public List<Point2D> BranchContourMarkers { get; } = new List<Point2D>();

        public WorkspaceTabSession(int untitledNumber)
        {
            UntitledNumber = Math.Max(1, untitledNumber);
            Document = new CadDocument();
            Camera = new ViewportCamera();
        }

        public string ShortName
        {
            get
            {
                return string.IsNullOrWhiteSpace(Document.CurrentFilePath)
                    ? ("Çizim " + UntitledNumber)
                    : Path.GetFileName(Document.CurrentFilePath);
            }
        }

        public string DisplayTitle => Document.IsModified ? (ShortName + " *") : ShortName;

        public string ToolTipPath => string.IsNullOrWhiteSpace(Document.CurrentFilePath)
            ? (ShortName + " (Henüz kaydedilmedi)")
            : Document.CurrentFilePath;

        public bool IsBlankUnmodified =>
            Document.Entities.Count == 0 &&
            !Document.IsModified &&
            string.IsNullOrWhiteSpace(Document.CurrentFilePath);
    }
}
