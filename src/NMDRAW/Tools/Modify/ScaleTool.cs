using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NMDRAW.Core;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;
using NMDRAW.Rendering;
using SkiaSharp;

namespace NMDRAW.Tools.Modify
{
    public enum ScaleAxisLockMode
    {
        /// <summary>X ve Y eksenlerini aynı oranda (orantılı) büyüt/küçült (Standart SCALE).</summary>
        ProportionalXY,
        /// <summary>Yalnızca X eksenini ölçekle, Y ekseni sabit kalsın (Tek Eksen X).</summary>
        SingleAxisX,
        /// <summary>Yalnızca Y eksenini ölçekle, X ekseni sabit kalsın (Tek Eksen Y).</summary>
        SingleAxisY,
        /// <summary>X ve Y eksenlerini birbirinden bağımsız istenen ölçülere getir.</summary>
        IndependentXY
    }

    public enum ScaleDisplayUnit
    {
        Millimeter,
        Centimeter
    }

    /// <summary>
    /// Gelişmiş Hedef Boyutlu (mm / cm) Orantılı SCALE (SC) ve Tek Eksen Ölçekleme (SCX) Aracı:
    /// - SC (Orantılı): Örneğin Hedef X = 140 cm (1400 mm) girildiğinde çizimi orantıyı bozmadan net 140 cm genişliğe büyütür.
    /// - SCX (Tek Eksen): Yalnızca X eksenini (veya yalnızca Y eksenini) diğer ekseni değiştirmeden net hedef boyuta veya çarpana ölçekler.
    /// - F8 (Ortho) ve Shift ile fare sürüklemesinde anlık eksen yönü kilidi desteklenir.
    /// </summary>
    public class ScaleTool : IEditorTool
    {
        private enum Step
        {
            SelectEntities,
            PickBasePoint,
            PickScaleOrOption,
            PickRefFirstOrLength,
            PickRefSecondPoint,
            PickNewLength
        }

        private EditorContext _ctx;
        private ModifySelectionHelper _selHelper;
        private Step _step;
        private List<CadEntity> _targets = new List<CadEntity>();
        private BoundingBox2D _origBounds = BoundingBox2D.Empty;

        private Point2D _basePoint;
        private bool _hasExplicitBasePoint;
        private Point2D _refFirstPoint;
        private double _referenceLength = 1.0;
        private Point2D _previewCursor;
        private Point2D _rawCursor;
        private SKPoint _cursorScreen;

        public ScaleAxisLockMode AxisMode { get; set; }
        public ScaleDisplayUnit DisplayUnit { get; set; } = ScaleDisplayUnit.Millimeter;

        public double ScaleX { get; private set; } = 1.0;
        public double ScaleY { get; private set; } = 1.0;

        public double OriginalWidthMm => _origBounds.IsEmpty ? 0.0 : _origBounds.Width;
        public double OriginalHeightMm => _origBounds.IsEmpty ? 0.0 : _origBounds.Height;
        public double TargetWidthMm => OriginalWidthMm * ScaleX;
        public double TargetHeightMm => OriginalHeightMm * ScaleY;

        public double UnitFactor => DisplayUnit == ScaleDisplayUnit.Centimeter ? 10.0 : 1.0;
        public string UnitSuffix => DisplayUnit == ScaleDisplayUnit.Centimeter ? "cm" : "mm";

        public Action<ScaleTool> OnAttachBar { get; set; }
        public Action OnDetachBar { get; set; }
        public Action OnStatsUpdated { get; set; }

        public ScaleTool(bool singleAxisDefault = false)
        {
            AxisMode = singleAxisDefault ? ScaleAxisLockMode.SingleAxisX : ScaleAxisLockMode.ProportionalXY;
        }

        public string Name => AxisMode == ScaleAxisLockMode.ProportionalXY ? "SCALE" : "SCX";
        public bool IsSingleAxisCommand => AxisMode != ScaleAxisLockMode.ProportionalXY;
        public bool ShowPickbox => _step == Step.SelectEntities && (_selHelper == null || !_selHelper.IsBoxSelecting);

        public IEnumerable<Point2D> GetExtraSnapPoints()
        {
            if (_step == Step.PickRefSecondPoint) return new[] { _refFirstPoint };
            if (_step == Step.PickScaleOrOption || _step == Step.PickNewLength) return new[] { _basePoint };
            return null;
        }

        public Point2D? GetDynamicBasePoint()
        {
            if (_step == Step.PickRefSecondPoint) return _refFirstPoint;
            if (_step == Step.PickScaleOrOption || _step == Step.PickNewLength) return _basePoint;
            return null;
        }

        public void OnActivate(EditorContext context)
        {
            _ctx = context;
            _selHelper = new ModifySelectionHelper(context);
            _hasExplicitBasePoint = false;
            ScaleX = 1.0;
            ScaleY = 1.0;

            _ctx.LogMessage(IsSingleAxisCommand
                ? "Komut: SCX (Tek Eksende Net Ölçekleme — X veya Y Ekseni)"
                : "Komut: SCALE (Orantılı veya Net Hedef Ölçülü Ölçekleme — Örn: X=140cm)");

            var preSelected = _ctx.Document.GetSelectedEntities();
            if (preSelected.Count > 0)
            {
                _targets = preSelected;
                EnterReadyWithTargets();
            }
            else
            {
                _targets.Clear();
                _origBounds = BoundingBox2D.Empty;
                _step = Step.SelectEntities;
                _ctx.SetPrompt(string.Format("{0} — Ölçeklenecek nesneleri seçin (Enter / Sağ Tık):", Name));
            }
        }

        public void OnCancel()
        {
            _targets.Clear();
            _selHelper?.Reset();
            OnDetachBar?.Invoke();
        }

        private void EnterReadyWithTargets()
        {
            _origBounds = BoundingBox2D.Empty;
            foreach (var e in _targets)
                _origBounds.Include(e.GetBounds());

            // Kullanıcı baz nokta tıklamadan doğrudan üst çubuktan "140 cm" girerse sol-alt köşeyi baz al!
            _basePoint = _origBounds.IsEmpty
                ? Point2D.Zero
                : new Point2D(_origBounds.MinX, _origBounds.MinY);
            _previewCursor = _basePoint;
            _hasExplicitBasePoint = false;
            ScaleX = 1.0;
            ScaleY = 1.0;

            _step = Step.PickBasePoint;
            OnAttachBar?.Invoke(this);
            OnStatsUpdated?.Invoke();
            UpdateStepPrompt();
            _ctx.RequestRedraw();
        }

        public void BeginRepickBasePoint()
        {
            if (_targets.Count == 0) return;
            _step = Step.PickBasePoint;
            _hasExplicitBasePoint = false;
            UpdateStepPrompt();
            _ctx.RequestRedraw();
        }

        public void SetTargetWidthMmFromUi(double targetWidthMm)
        {
            if (OriginalWidthMm <= 1e-6 || targetWidthMm <= 1e-4) return;
            double sx = targetWidthMm / OriginalWidthMm;
            ApplyComputedFactors(sx, AxisMode == ScaleAxisLockMode.ProportionalXY ? sx : (AxisMode == ScaleAxisLockMode.SingleAxisX ? 1.0 : ScaleY));
        }

        public void SetTargetHeightMmFromUi(double targetHeightMm)
        {
            if (OriginalHeightMm <= 1e-6 || targetHeightMm <= 1e-4) return;
            double sy = targetHeightMm / OriginalHeightMm;
            if (AxisMode == ScaleAxisLockMode.SingleAxisX)
                AxisMode = ScaleAxisLockMode.SingleAxisY;

            ApplyComputedFactors(AxisMode == ScaleAxisLockMode.ProportionalXY ? sy : (AxisMode == ScaleAxisLockMode.SingleAxisY ? 1.0 : ScaleX), sy);
        }

        public void SetUniformOrAxisFactorFromUi(double factor)
        {
            if (factor <= 1e-5) return;
            if (AxisMode == ScaleAxisLockMode.SingleAxisX)
                ApplyComputedFactors(factor, 1.0);
            else if (AxisMode == ScaleAxisLockMode.SingleAxisY)
                ApplyComputedFactors(1.0, factor);
            else
                ApplyComputedFactors(factor, factor);
        }

        public void SetAxisModeFromUi(ScaleAxisLockMode newMode)
        {
            AxisMode = newMode;
            if (AxisMode == ScaleAxisLockMode.ProportionalXY)
                ScaleY = ScaleX;
            else if (AxisMode == ScaleAxisLockMode.SingleAxisX)
                ScaleY = 1.0;
            else if (AxisMode == ScaleAxisLockMode.SingleAxisY)
                ScaleX = 1.0;

            OnStatsUpdated?.Invoke();
            UpdateStepPrompt();
            _ctx?.RequestRedraw();
        }

        private void ApplyComputedFactors(double sx, double sy)
        {
            ScaleX = Math.Max(1e-5, Math.Min(1e5, sx));
            ScaleY = Math.Max(1e-5, Math.Min(1e5, sy));
            OnStatsUpdated?.Invoke();
            UpdateStepPrompt();
            _ctx?.RequestRedraw();
        }

        private void UpdateStepPrompt()
        {
            if (_ctx == null) return;

            if (_step == Step.PickBasePoint)
            {
                _ctx.SetPrompt(string.Format(
                    CultureInfo.InvariantCulture,
                    "{0} [Mevcut: {1:0.##}x{2:0.##} mm] — Baz noktayı tıklayın veya doğrudan X=140cm / Y=80cm / üst çubuktan hedef boyut girin:",
                    Name,
                    OriginalWidthMm,
                    OriginalHeightMm));
            }
            else if (_step == Step.PickScaleOrOption)
            {
                _ctx.SetPrompt(string.Format(
                    CultureInfo.InvariantCulture,
                    "{0} [Yeni: {1:0.##}x{2:0.##} mm] — Fareyle ölçekleyin, çarpan yazın, X=140cm / Y=80cm veya [R: Referans] girin (F8/Shift: Eksen Kilidi):",
                    Name,
                    TargetWidthMm,
                    TargetHeightMm));
            }
        }

        public void OnMouseMove(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, bool hasSnap)
        {
            _rawCursor = rawWorld;
            _cursorScreen = screenPos;

            if (_step == Step.SelectEntities)
            {
                _selHelper.OnMouseMove(rawWorld);
                return;
            }

            if (_step == Step.PickScaleOrOption)
            {
                Point2D constrained = _ctx.ApplyConstraint(_basePoint, snappedOrConstrainedWorld, hasSnap, rawWorld);
                _previewCursor = constrained;

                double refSpanX = Math.Max(10.0, OriginalWidthMm * 0.5);
                double refSpanY = Math.Max(10.0, OriginalHeightMm * 0.5);
                double dx = Math.Abs(constrained.X - _basePoint.X);
                double dy = Math.Abs(constrained.Y - _basePoint.Y);
                double dist = _basePoint.DistanceTo(constrained);

                if (AxisMode == ScaleAxisLockMode.SingleAxisX)
                {
                    ScaleX = Math.Max(0.02, (dx > 1e-4 ? dx : dist) / refSpanX);
                    ScaleY = 1.0;
                }
                else if (AxisMode == ScaleAxisLockMode.SingleAxisY)
                {
                    ScaleX = 1.0;
                    ScaleY = Math.Max(0.02, (dy > 1e-4 ? dy : dist) / refSpanY);
                }
                else if (AxisMode == ScaleAxisLockMode.IndependentXY)
                {
                    if (_ctx.IsEffectiveOrtho)
                    {
                        if (Math.Abs(rawWorld.X - _basePoint.X) >= Math.Abs(rawWorld.Y - _basePoint.Y))
                        {
                            ScaleX = Math.Max(0.02, dx / refSpanX);
                            ScaleY = 1.0;
                        }
                        else
                        {
                            ScaleX = 1.0;
                            ScaleY = Math.Max(0.02, dy / refSpanY);
                        }
                    }
                    else
                    {
                        ScaleX = Math.Max(0.02, dx / refSpanX);
                        ScaleY = Math.Max(0.02, dy / refSpanY);
                    }
                }
                else
                {
                    double refDiag = Math.Max(15.0, Math.Sqrt(refSpanX * refSpanX + refSpanY * refSpanY));
                    double f = Math.Max(0.02, dist / refDiag);
                    ScaleX = f;
                    ScaleY = f;
                }

                OnStatsUpdated?.Invoke();
                _ctx.RequestRedraw();
            }
            else if (_step == Step.PickNewLength && _referenceLength > 1e-6)
            {
                Point2D constrained = _ctx.ApplyConstraint(_basePoint, snappedOrConstrainedWorld, hasSnap, rawWorld);
                _previewCursor = constrained;
                double newDist = _basePoint.DistanceTo(constrained);
                if (newDist > 1e-6)
                {
                    double f = newDist / _referenceLength;
                    SetUniformOrAxisFactorFromUi(f);
                }
                _ctx.RequestRedraw();
            }
        }

        public void OnMouseDown(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, int mouseButton, bool isShiftDown, bool hasSnap)
        {
            if (_step == Step.SelectEntities)
            {
                if (_selHelper.OnMouseDown(rawWorld, screenPos, mouseButton, isShiftDown))
                    TryAdvanceFromSelection();
                return;
            }

            if (mouseButton == 1)
            {
                if (HasMeaningfulScaleChange())
                    CommitCurrentScaleAndFinish();
                else
                {
                    OnDetachBar?.Invoke();
                    _ctx.ReturnToDefaultTool();
                }
                return;
            }
            if (mouseButton != 0) return;

            switch (_step)
            {
                case Step.PickBasePoint:
                    _basePoint = snappedOrConstrainedWorld;
                    _previewCursor = _basePoint;
                    _hasExplicitBasePoint = true;
                    _step = Step.PickScaleOrOption;
                    UpdateStepPrompt();
                    _ctx.RequestRedraw();
                    break;

                case Step.PickScaleOrOption:
                    CommitCurrentScaleAndFinish();
                    break;

                case Step.PickRefFirstOrLength:
                    _refFirstPoint = snappedOrConstrainedWorld;
                    _step = Step.PickRefSecondPoint;
                    _ctx.SetPrompt(string.Format("{0} (Referans) — Referans 2. noktayı tıklayın:", Name));
                    break;

                case Step.PickRefSecondPoint:
                    Point2D rp2 = _ctx.ApplyConstraint(_refFirstPoint, snappedOrConstrainedWorld, hasSnap, rawWorld);
                    double rLen = _refFirstPoint.DistanceTo(rp2);
                    if (rLen > 1e-6)
                    {
                        _referenceLength = rLen;
                        _step = Step.PickNewLength;
                        _ctx.SetPrompt(string.Format(CultureInfo.InvariantCulture, "{0} (Referans={1:F3} mm) — Yeni uzunluğu girin (örn. 140cm veya 1400) ya da tıklayın:", Name, _referenceLength));
                    }
                    break;

                case Step.PickNewLength:
                    Point2D np = _ctx.ApplyConstraint(_basePoint, snappedOrConstrainedWorld, hasSnap, rawWorld);
                    double nLen = _basePoint.DistanceTo(np);
                    if (nLen > 1e-6 && _referenceLength > 1e-6)
                    {
                        SetUniformOrAxisFactorFromUi(nLen / _referenceLength);
                        CommitCurrentScaleAndFinish();
                    }
                    break;
            }
        }

        public void OnMouseUp(Point2D snappedOrConstrainedWorld, SKPoint screenPos, int mouseButton)
        {
            if (_step == Step.SelectEntities)
                _selHelper.OnMouseUp(screenPos, mouseButton);
        }

        public bool OnCommandInput(string input)
        {
            string trimmed = (input ?? string.Empty).Trim();

            if (_step == Step.SelectEntities)
            {
                if (string.IsNullOrEmpty(trimmed))
                {
                    TryAdvanceFromSelection();
                    return true;
                }
                return false;
            }

            if (string.IsNullOrEmpty(trimmed))
            {
                if (HasMeaningfulScaleChange())
                    CommitCurrentScaleAndFinish();
                else
                {
                    OnDetachBar?.Invoke();
                    _ctx.ReturnToDefaultTool();
                }
                return true;
            }

            // Her adımda doğrudan "X=140cm", "X=1400", "Y=80cm", "Y800" hedef boyut ifadelerini yakala!
            if (TryApplyDirectDimensionExpression(trimmed))
            {
                CommitCurrentScaleAndFinish();
                return true;
            }

            // SCX modunda doğrudan birim son-ekli "140cm" veya "1400mm" yazıldıysa aktif eksenin hedef boyutu kabul et!
            if (IsSingleAxisCommand && HasExplicitUnitSuffix(trimmed) &&
                CommandInputParser.TryParseLengthMm(trimmed, out double explicitTargetMm, UnitFactor) &&
                explicitTargetMm > 0.01)
            {
                if (AxisMode == ScaleAxisLockMode.SingleAxisY)
                    SetTargetHeightMmFromUi(explicitTargetMm);
                else
                    SetTargetWidthMmFromUi(explicitTargetMm);

                CommitCurrentScaleAndFinish();
                return true;
            }

            switch (_step)
            {
                case Step.PickBasePoint:
                    if (string.Equals(trimmed, "X", StringComparison.OrdinalIgnoreCase))
                    {
                        SetAxisModeFromUi(ScaleAxisLockMode.SingleAxisX);
                        return true;
                    }
                    if (string.Equals(trimmed, "Y", StringComparison.OrdinalIgnoreCase))
                    {
                        SetAxisModeFromUi(ScaleAxisLockMode.SingleAxisY);
                        return true;
                    }
                    if (CommandInputParser.TryParsePointOrDistance(trimmed, null, _rawCursor, false, out Point2D bp))
                    {
                        _basePoint = bp;
                        _previewCursor = bp;
                        _hasExplicitBasePoint = true;
                        _step = Step.PickScaleOrOption;
                        UpdateStepPrompt();
                        _ctx.RequestRedraw();
                        return true;
                    }
                    // Kullanıcı baz nokta tıklamadan doğrudan ölçek katsayısı girdiyse (örn. 2.0) sol-alt köşeden uygula!
                    if (CommandInputParser.TryParseDouble(trimmed, out double quickFactor) && quickFactor > 1e-5)
                    {
                        SetUniformOrAxisFactorFromUi(quickFactor);
                        CommitCurrentScaleAndFinish();
                        return true;
                    }
                    return true;

                case Step.PickScaleOrOption:
                    if (string.Equals(trimmed, "R", StringComparison.OrdinalIgnoreCase))
                    {
                        _step = Step.PickRefFirstOrLength;
                        _ctx.SetPrompt(string.Format("{0} (Referans) — Referans uzunluğu girin veya 1. noktayı tıklayın:", Name));
                        return true;
                    }
                    if (string.Equals(trimmed, "X", StringComparison.OrdinalIgnoreCase))
                    {
                        SetAxisModeFromUi(ScaleAxisLockMode.SingleAxisX);
                        return true;
                    }
                    if (string.Equals(trimmed, "Y", StringComparison.OrdinalIgnoreCase))
                    {
                        SetAxisModeFromUi(ScaleAxisLockMode.SingleAxisY);
                        return true;
                    }
                    if (HasExplicitUnitSuffix(trimmed) &&
                        CommandInputParser.TryParseLengthMm(trimmed, out double targetLenMm, UnitFactor) &&
                        targetLenMm > 0.01)
                    {
                        if (AxisMode == ScaleAxisLockMode.SingleAxisY)
                            SetTargetHeightMmFromUi(targetLenMm);
                        else
                            SetTargetWidthMmFromUi(targetLenMm);

                        CommitCurrentScaleAndFinish();
                        return true;
                    }
                    if (CommandInputParser.TryParseDouble(trimmed, out double factor) && factor > 1e-6)
                    {
                        SetUniformOrAxisFactorFromUi(factor);
                        CommitCurrentScaleAndFinish();
                        return true;
                    }
                    _ctx.LogMessage("Geçersiz değer. Örn: 2.0 (çarpan), X=140cm, Y=800mm veya R (Referans) girin.");
                    return true;

                case Step.PickRefFirstOrLength:
                    if (CommandInputParser.TryParseLengthMm(trimmed, out double refVal, 1.0) && refVal > 1e-6 && !trimmed.Contains(","))
                    {
                        _referenceLength = refVal;
                        _step = Step.PickNewLength;
                        _ctx.SetPrompt(string.Format(CultureInfo.InvariantCulture, "{0} (Referans={1:F3} mm) — Yeni uzunluğu girin (örn. 140cm veya 1400):", Name, _referenceLength));
                        return true;
                    }
                    if (CommandInputParser.TryParsePointOrDistance(trimmed, null, _rawCursor, false, out Point2D rp1))
                    {
                        _refFirstPoint = rp1;
                        _step = Step.PickRefSecondPoint;
                        _ctx.SetPrompt(string.Format("{0} (Referans) — Referans 2. noktayı tıklayın:", Name));
                        return true;
                    }
                    return true;

                case Step.PickRefSecondPoint:
                    if (CommandInputParser.TryParsePointOrDistance(trimmed, _refFirstPoint, _rawCursor, _ctx.IsEffectiveOrtho, out Point2D rp2))
                    {
                        double rLen = _refFirstPoint.DistanceTo(rp2);
                        if (rLen > 1e-6)
                        {
                            _referenceLength = rLen;
                            _step = Step.PickNewLength;
                            _ctx.SetPrompt(string.Format(CultureInfo.InvariantCulture, "{0} (Referans={1:F3} mm) — Yeni uzunluğu girin (örn. 140cm veya 1400):", Name, _referenceLength));
                        }
                    }
                    return true;

                case Step.PickNewLength:
                    if (CommandInputParser.TryParseLengthMm(trimmed, out double newLenMm, UnitFactor) && newLenMm > 1e-6)
                    {
                        SetUniformOrAxisFactorFromUi(newLenMm / _referenceLength);
                        CommitCurrentScaleAndFinish();
                        return true;
                    }
                    _ctx.LogMessage("Geçersiz yeni uzunluk değeri. Örn: 140cm veya 1400");
                    return true;
            }

            return false;
        }

        private bool TryApplyDirectDimensionExpression(string trimmed)
        {
            // "X=140cm", "X:1400", "X 140cm", "X140cm" veya "Y=80cm" formatlarını destekler
            if (trimmed.Length < 2) return false;
            char axisChar = char.ToUpperInvariant(trimmed[0]);
            if (axisChar != 'X' && axisChar != 'Y')
                return false;

            string rest = trimmed.Substring(1).TrimStart(' ', '=', ':');
            if (string.IsNullOrEmpty(rest))
                return false;

            if (!CommandInputParser.TryParseLengthMm(rest, out double targetMm, UnitFactor) || targetMm <= 0.01)
                return false;

            if (axisChar == 'X')
            {
                if (OriginalWidthMm <= 1e-6) return false;
                double sx = targetMm / OriginalWidthMm;
                if (AxisMode == ScaleAxisLockMode.ProportionalXY)
                    ApplyComputedFactors(sx, sx);
                else
                {
                    if (AxisMode == ScaleAxisLockMode.SingleAxisY)
                        AxisMode = ScaleAxisLockMode.IndependentXY;
                    ApplyComputedFactors(sx, AxisMode == ScaleAxisLockMode.SingleAxisX ? 1.0 : ScaleY);
                }
                return true;
            }
            else
            {
                if (OriginalHeightMm <= 1e-6) return false;
                double sy = targetMm / OriginalHeightMm;
                if (AxisMode == ScaleAxisLockMode.ProportionalXY)
                    ApplyComputedFactors(sy, sy);
                else
                {
                    if (AxisMode == ScaleAxisLockMode.SingleAxisX)
                        AxisMode = ScaleAxisLockMode.SingleAxisY;
                    ApplyComputedFactors(AxisMode == ScaleAxisLockMode.SingleAxisY ? 1.0 : ScaleX, sy);
                }
                return true;
            }
        }

        private static bool HasExplicitUnitSuffix(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            string s = text.Trim();
            return s.EndsWith("cm", StringComparison.OrdinalIgnoreCase) ||
                   s.EndsWith("mm", StringComparison.OrdinalIgnoreCase) ||
                   (s.Length > 1 && s.EndsWith("m", StringComparison.OrdinalIgnoreCase) && char.IsDigit(s[s.Length - 2]));
        }

        private bool HasMeaningfulScaleChange()
        {
            return Math.Abs(ScaleX - 1.0) > 1e-6 || Math.Abs(ScaleY - 1.0) > 1e-6;
        }

        private void TryAdvanceFromSelection()
        {
            _targets = _ctx.Document.GetSelectedEntities();
            if (_targets.Count == 0)
            {
                _ctx.LogMessage("Hiçbir nesne seçilmedi.");
                _ctx.ReturnToDefaultTool();
                return;
            }
            EnterReadyWithTargets();
        }

        public void CommitCurrentScaleAndFinish()
        {
            if (_targets == null || _targets.Count == 0)
                return;

            if (!HasMeaningfulScaleChange())
            {
                OnDetachBar?.Invoke();
                _ctx.ReturnToDefaultTool();
                return;
            }

            var scaled = _targets
                .Select(e => EntityTransformService.ScaleNonUniformClone(e, _basePoint, ScaleX, ScaleY))
                .Where(e => e != null)
                .ToList();

            string actionTitle = Math.Abs(ScaleX - ScaleY) <= 1e-6 ? "Ölçekle (Scale)" : "Tek Eksen Ölçekle (SCX)";
            _ctx.Document.ApplyBatchEditWithUndo(_targets, scaled, actionTitle);

            foreach (var s in scaled)
                s.IsSelected = true;
            _ctx.Document.NotifySelectionChanged();

            _ctx.LogMessage(string.Format(
                CultureInfo.InvariantCulture,
                "{0}: {1} nesne ölçeklendi (Ölçek X={2:F4}x, Y={3:F4}x -> Yeni Boyut: {4:0.##} x {5:0.##} mm / {6:0.##} x {7:0.##} cm).",
                actionTitle,
                scaled.Count,
                ScaleX,
                ScaleY,
                TargetWidthMm,
                TargetHeightMm,
                TargetWidthMm / 10.0,
                TargetHeightMm / 10.0));

            OnDetachBar?.Invoke();
            _ctx.ReturnToDefaultTool();
        }

        public void RenderPreview(SKCanvas canvas, ViewportCamera camera)
        {
            if (_step == Step.SelectEntities)
            {
                _selHelper.RenderBoxPreview(canvas, camera);
                return;
            }

            if (_targets.Count == 0)
                return;

            bool showScaledGhost = _step == Step.PickScaleOrOption ||
                                   _step == Step.PickNewLength ||
                                   HasMeaningfulScaleChange();

            if (showScaledGhost && ScaleX > 1e-5 && ScaleY > 1e-5)
            {
                var ghosts = _targets.Select(t => EntityTransformService.ScaleNonUniformClone(t, _basePoint, ScaleX, ScaleY));
                ModifySelectionHelper.RenderGhostEntities(canvas, camera, ghosts);

                if (_step == Step.PickScaleOrOption || _step == Step.PickNewLength)
                {
                    var dash = ToolPreviewHelper.GetDashedPaint(CadColor.Yellow);
                    SkiaCanvasRenderer.DrawClippedWorldSegment(canvas, camera, _basePoint, _previewCursor, dash);
                }

                string badge = Math.Abs(ScaleX - ScaleY) <= 1e-5
                    ? string.Format(CultureInfo.InvariantCulture, "{0:F3}x  |  X={1:0.##} mm ({2:0.##} cm)  Y={3:0.##} mm", ScaleX, TargetWidthMm, TargetWidthMm / 10.0, TargetHeightMm)
                    : string.Format(CultureInfo.InvariantCulture, "SCX  |  X={0:0.##} mm ({1:0.##} cm)  Y={2:0.##} mm ({3:0.##} cm)", TargetWidthMm, TargetWidthMm / 10.0, TargetHeightMm, TargetHeightMm / 10.0);

                SKPoint badgeAnchor = (_step == Step.PickBasePoint && !_hasExplicitBasePoint)
                    ? camera.WorldToScreen(new Point2D(_basePoint.X, _basePoint.Y + TargetHeightMm))
                    : _cursorScreen;

                ToolPreviewHelper.DrawDimensionBadge(canvas, badgeAnchor, badge, suppressIfDynamicHud: false);
            }
        }
    }
}
