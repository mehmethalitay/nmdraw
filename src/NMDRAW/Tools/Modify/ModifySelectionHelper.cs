using System;
using System.Collections.Generic;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;
using NMDRAW.Rendering;
using SkiaSharp;

namespace NMDRAW.Tools.Modify
{
    public class ModifySelectionHelper
    {
        public const float DragThresholdPixels = 5.0f;
        public const double PickboxRadiusPixels = 8.0;

        private readonly EditorContext _ctx;
        private bool _pendingEmptyPress;
        private bool _isDragBoxActive;
        private bool _isTwoClickBoxActive;
        private bool _boxShiftUnselect;
        private Point2D _boxStartWorld;
        private Point2D _boxCurrentWorld;
        private SKPoint _boxStartScreen;

        private static readonly SKPaint WindowFill = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            Color = new SKColor(0x00, 0x78, 0xD7, 0x28),
            IsAntialias = true
        };

        private static readonly SKPaint WindowBorder = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.3f,
            Color = new SKColor(0x00, 0x78, 0xD7),
            IsAntialias = true
        };

        private static readonly SKPaint CrossingFill = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            Color = new SKColor(0x10, 0x7C, 0x10, 0x28),
            IsAntialias = true
        };

        private static readonly SKPaint CrossingBorder = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.3f,
            Color = new SKColor(0x10, 0x7C, 0x10),
            PathEffect = SKPathEffect.CreateDash(new[] { 6f, 4f }, 0f),
            IsAntialias = true
        };

        private static readonly SKPaint GhostEntityPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.6f,
            Color = new SKColor(0x33, 0xCC, 0xFF, 0xCC),
            PathEffect = SKPathEffect.CreateDash(new[] { 6f, 4f }, 0f),
            IsAntialias = true
        };

        public bool IsBoxSelecting => _isDragBoxActive || _isTwoClickBoxActive;

        public ModifySelectionHelper(EditorContext context)
        {
            _ctx = context;
        }

        public void Reset()
        {
            _pendingEmptyPress = false;
            _isDragBoxActive = false;
            _isTwoClickBoxActive = false;
        }

        public void OnMouseMove(Point2D rawWorld)
        {
            if (_isTwoClickBoxActive)
            {
                _boxCurrentWorld = rawWorld;
                _ctx.RequestRedraw();
                return;
            }

            if (_pendingEmptyPress)
            {
                SKPoint curScreen = _ctx.Camera.WorldToScreen(rawWorld);
                float dx = curScreen.X - _boxStartScreen.X;
                float dy = curScreen.Y - _boxStartScreen.Y;
                if (!_isDragBoxActive && Math.Sqrt(dx * dx + dy * dy) >= DragThresholdPixels)
                {
                    _isDragBoxActive = true;
                }
                if (_isDragBoxActive)
                {
                    _boxCurrentWorld = rawWorld;
                    _ctx.RequestRedraw();
                }
            }
        }

        public bool OnMouseDown(Point2D rawWorld, SKPoint screenPos, int mouseButton, bool isShiftDown)
        {
            if (mouseButton == 1)
            {
                if (IsBoxSelecting || _pendingEmptyPress)
                {
                    Reset();
                    _ctx.RequestRedraw();
                    return false;
                }
                Reset();
                return true;
            }
            if (mouseButton != 0) return false;

            if (_isTwoClickBoxActive)
            {
                _pendingEmptyPress = false;
                FinishBox(rawWorld, screenPos, _boxShiftUnselect || isShiftDown);
                return false;
            }

            double pickTol = PickboxRadiusPixels / Math.Max(_ctx.Camera.ZoomScale, 1e-6);
            var hit = _ctx.Document.FindEntityAt(rawWorld, pickTol);
            if (hit != null)
            {
                Reset();
                hit.IsSelected = !isShiftDown;
                _ctx.Document.NotifySelectionChanged();
                _ctx.RequestRedraw();
                return false;
            }

            _pendingEmptyPress = true;
            _isDragBoxActive = false;
            _isTwoClickBoxActive = false;
            _boxShiftUnselect = isShiftDown;
            _boxStartWorld = rawWorld;
            _boxCurrentWorld = rawWorld;
            _boxStartScreen = screenPos;
            return false;
        }

        public void OnMouseUp(SKPoint screenPos, int mouseButton)
        {
            if (mouseButton != 0 || !_pendingEmptyPress) return;
            _pendingEmptyPress = false;

            float dx = screenPos.X - _boxStartScreen.X;
            float dy = screenPos.Y - _boxStartScreen.Y;
            if (_isDragBoxActive && Math.Sqrt(dx * dx + dy * dy) >= DragThresholdPixels)
            {
                FinishBox(_ctx.Camera.ScreenToWorld(screenPos), screenPos, _boxShiftUnselect);
            }
            else
            {
                _isDragBoxActive = false;
                _isTwoClickBoxActive = true;
                _boxCurrentWorld = _ctx.Camera.ScreenToWorld(screenPos);
                _ctx.RequestRedraw();
            }
        }

        private void FinishBox(Point2D endWorld, SKPoint endScreen, bool unselect)
        {
            _isDragBoxActive = false;
            _isTwoClickBoxActive = false;
            double s1x = _ctx.Camera.WorldToScreen(_boxStartWorld).X;
            bool crossing = endScreen.X < s1x;
            var box = new BoundingBox2D(_boxStartWorld, endWorld);
            _ctx.Document.SelectInBox(box, crossing, additive: true, unselect: unselect);
            _ctx.RequestRedraw();
        }

        public void RenderBoxPreview(SKCanvas canvas, ViewportCamera camera)
        {
            if (!IsBoxSelecting) return;

            camera.WorldToScreenDouble(_boxStartWorld.X, _boxStartWorld.Y, out double s1x, out double s1y);
            camera.WorldToScreenDouble(_boxCurrentWorld.X, _boxCurrentWorld.Y, out double s2x, out double s2y);
            bool crossing = s2x < s1x;

            float left = (float)Math.Max(-2000.0, Math.Min(s1x, s2x));
            float top = (float)Math.Max(-2000.0, Math.Min(s1y, s2y));
            float right = (float)Math.Min(camera.ViewportWidth + 2000.0, Math.Max(s1x, s2x));
            float bottom = (float)Math.Min(camera.ViewportHeight + 2000.0, Math.Max(s1y, s2y));

            var rect = new SKRect(left, top, right, bottom);
            canvas.DrawRect(rect, crossing ? CrossingFill : WindowFill);
            canvas.DrawRect(rect, crossing ? CrossingBorder : WindowBorder);
        }

        public static void RenderGhostEntities(SKCanvas canvas, ViewportCamera camera, IEnumerable<CadEntity> ghosts)
        {
            if (ghosts == null) return;
            foreach (var g in ghosts)
            {
                SkiaCanvasRenderer.DrawSingleEntity(canvas, camera, g, GhostEntityPaint);
            }
        }
    }
}
