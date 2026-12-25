using System.Globalization;
using System.Windows;
using System.Windows.Media;
using DefiladeReconAssistant.Models;
using DefiladeReconAssistant.Services;

namespace DefiladeReconAssistant.Views;

public sealed class OverlayCanvasElement : FrameworkElement
{
    private static readonly Brush TargetFillBrush = new SolidColorBrush(Color.FromArgb(14, 56, 189, 248));
    private static readonly Pen TargetBorderPen = CreateFrozenPen(Color.FromArgb(220, 56, 189, 248), 2.0, new DashStyle([6, 4], 0));

    private static readonly Brush PendingFillBrush = new SolidColorBrush(Color.FromArgb(26, 56, 189, 248));
    private static readonly Pen PendingBorderPen = CreateFrozenPen(Color.FromArgb(165, 125, 211, 252), 1.3);

    private static readonly Brush ActiveFillBrush = new SolidColorBrush(Color.FromArgb(24, 251, 191, 36));
    private static readonly Pen ActiveBorderPen = CreateFrozenPen(Color.FromArgb(245, 251, 191, 36), 2.5);

    private static readonly Brush CompletedFillBrush = new SolidColorBrush(Color.FromArgb(28, 34, 197, 94));
    private static readonly Pen CompletedBorderPen = CreateFrozenPen(Color.FromArgb(170, 74, 222, 128), 1.4);

    private static readonly Brush SkippedFillBrush = new SolidColorBrush(Color.FromArgb(10, 239, 68, 68));
    private static readonly Pen SkippedBorderPen = CreateFrozenPen(Color.FromArgb(230, 239, 68, 68), 2.0, new DashStyle([5, 3], 0));

    private static readonly Brush CalibFillBrush = new SolidColorBrush(Color.FromArgb(42, 16, 185, 129));
    private static readonly Pen CalibBorderPen = CreateFrozenPen(Color.FromArgb(235, 52, 211, 153), 2.0);
    private static readonly Pen CalibBoxPen = CreateFrozenPen(Color.FromArgb(140, 255, 255, 255), 1.0, new DashStyle([4, 4], 0));

    private static readonly Pen RoutePen = CreateFrozenPen(Color.FromArgb(160, 226, 232, 240), 1.4, new DashStyle([4, 4], 0));
    private static readonly Pen CrosshairPen = CreateFrozenPen(Color.FromArgb(200, 255, 255, 255), 1.0);
    private static readonly Pen MenuMarkerPen = CreateFrozenPen(Color.FromArgb(210, 244, 114, 182), 1.8);

    private static readonly Brush BadgeBgBrush = new SolidColorBrush(Color.FromArgb(228, 15, 23, 42));
    private static readonly Pen BadgeBorderPen = CreateFrozenPen(Color.FromArgb(220, 56, 189, 248), 1.2);
    private static readonly Brush BannerBgBrush = new SolidColorBrush(Color.FromArgb(225, 15, 23, 42));
    private static readonly Pen BannerBorderPen = CreateFrozenPen(Color.FromArgb(190, 148, 163, 184), 1.0);

    private static readonly Brush IndexBubblePendingBrush = new SolidColorBrush(Color.FromArgb(210, 15, 23, 42));
    private static readonly Brush IndexBubbleActiveBrush = new SolidColorBrush(Color.FromArgb(245, 245, 158, 11));
    private static readonly Brush IndexBubbleDoneBrush = new SolidColorBrush(Color.FromArgb(210, 22, 101, 52));
    private static readonly Brush IndexBubbleSkippedBrush = new SolidColorBrush(Color.FromArgb(235, 220, 38, 38));
    private static readonly Pen IndexBubblePen = CreateFrozenPen(Color.FromArgb(220, 248, 250, 252), 1.0);

    private static readonly Typeface UiTypeface = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface MonoTypeface = new(new FontFamily("Consolas"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    static OverlayCanvasElement()
    {
        TargetFillBrush.Freeze();
        PendingFillBrush.Freeze();
        ActiveFillBrush.Freeze();
        CompletedFillBrush.Freeze();
        SkippedFillBrush.Freeze();
        CalibFillBrush.Freeze();
        BadgeBgBrush.Freeze();
        BannerBgBrush.Freeze();
        IndexBubblePendingBrush.Freeze();
        IndexBubbleActiveBrush.Freeze();
        IndexBubbleDoneBrush.Freeze();
        IndexBubbleSkippedBrush.Freeze();
    }

    private static Pen CreateFrozenPen(Color color, double thickness, DashStyle? dashStyle = null)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        var pen = new Pen(brush, thickness) { DashStyle = dashStyle ?? DashStyles.Solid };
        pen.Freeze();
        return pen;
    }

    public Window? OwnerOverlay { get; set; }
    public AppMode Mode { get; set; } = AppMode.Ready;
    public ScreenPoint CursorPhysical { get; set; }
    public bool HasCursor { get; set; }

    // Calibration state
    public bool IsDraggingRadius { get; set; }
    public ScreenPoint RadiusCenterPhysical { get; set; }
    public double CalibRxPhysical { get; set; }
    public double CalibRyPhysical { get; set; }

    // Area selection / execution state
    public bool IsDraggingArea { get; set; }
    public TargetAreaShape SelectedShape { get; set; } = TargetAreaShape.PerspectiveCircle;
    public CoveragePlan? CurrentPlan { get; set; }
    public ScreenPoint? CalibratedMenuPoint { get; set; }
    public int RunCurrentIndex { get; set; }
    public int RunTotalCount { get; set; }
    public string StopHotkeyName { get; set; } = "F8";

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (OwnerOverlay is null || ActualWidth <= 0 || ActualHeight <= 0)
            return;

        // 1. Calibrated menu icon reference marker during area selection
        if (Mode is AppMode.SelectingArea or AppMode.AwaitingConfirmation && CalibratedMenuPoint is { } menuPt)
        {
            Point menuDip = MonitorHelper.PhysicalScreenToDip(OwnerOverlay, menuPt);
            if (menuDip.X >= -50 && menuDip.X <= ActualWidth + 50 && menuDip.Y >= -50 && menuDip.Y <= ActualHeight + 50)
            {
                dc.DrawEllipse(null, MenuMarkerPen, menuDip, 8, 8);
                DrawBadge(dc, new Point(menuDip.X + 12, menuDip.Y - 12), "Иконка базы", MenuMarkerPen.Brush);
            }
        }

        // 3. Radius calibration preview
        if (Mode == AppMode.CalibratingRadius && IsDraggingRadius)
        {
            Point centerDip = MonitorHelper.PhysicalScreenToDip(OwnerOverlay, RadiusCenterPhysical);
            Vector radDip = MonitorHelper.PhysicalSizeToDip(OwnerOverlay, CalibRxPhysical, CalibRyPhysical);
            double rxDip = Math.Max(2, radDip.X);
            double ryDip = Math.Max(2, radDip.Y);

            dc.DrawRectangle(null, CalibBoxPen, new Rect(centerDip.X - rxDip, centerDip.Y - ryDip, rxDip * 2, ryDip * 2));
            dc.DrawEllipse(CalibFillBrush, CalibBorderPen, centerDip, rxDip, ryDip);
            dc.DrawEllipse(Brushes.White, null, centerDip, 3.5, 3.5);

            string info = $"Rx: {Math.Round(CalibRxPhysical)} px  |  Ry: {Math.Round(CalibRyPhysical)} px";
            Point cursorDip = MonitorHelper.PhysicalScreenToDip(OwnerOverlay, CursorPhysical);
            DrawCursorBadge(dc, cursorDip, info);
        }

        // 4. Coverage plan (live preview / awaiting confirmation / running)
        if (CurrentPlan is { } plan &&
            Mode is AppMode.SelectingArea or AppMode.AwaitingConfirmation or AppMode.Running)
        {
            DrawCoveragePlan(dc, plan);
        }

        // 5. Crosshair in interactive modes
        if (HasCursor && Mode is AppMode.CalibratingMenu or AppMode.CalibratingRadius or AppMode.SelectingArea)
        {
            Point cDip = MonitorHelper.PhysicalScreenToDip(OwnerOverlay, CursorPhysical);
            dc.DrawLine(CrosshairPen, new Point(cDip.X - 18, cDip.Y), new Point(cDip.X + 18, cDip.Y));
            dc.DrawLine(CrosshairPen, new Point(cDip.X, cDip.Y - 18), new Point(cDip.X, cDip.Y + 18));
        }

        // 6. Top instruction / status banner
        DrawTopBanner(dc);
    }

    private void DrawCoveragePlan(DrawingContext dc, CoveragePlan plan)
    {
        if (OwnerOverlay is null) return;

        Point targetCenterDip = MonitorHelper.PhysicalScreenToDip(OwnerOverlay, plan.TargetCenter);
        Vector targetRadDip = MonitorHelper.PhysicalSizeToDip(OwnerOverlay, plan.TargetRx, plan.TargetRy);
        Vector baseRadDip = MonitorHelper.PhysicalSizeToDip(OwnerOverlay, plan.BaseRx, plan.BaseRy);

        double tRxDip = Math.Max(2, targetRadDip.X);
        double tRyDip = Math.Max(2, targetRadDip.Y);
        double bRxDip = Math.Max(2, baseRadDip.X);
        double bRyDip = Math.Max(2, baseRadDip.Y);

        // Target outline
        if (plan.Shape == TargetAreaShape.Rectangle)
        {
            dc.DrawRectangle(
                TargetFillBrush,
                TargetBorderPen,
                new Rect(targetCenterDip.X - tRxDip, targetCenterDip.Y - tRyDip, tRxDip * 2, tRyDip * 2));
        }
        else
        {
            dc.DrawEllipse(TargetFillBrush, TargetBorderPen, targetCenterDip, tRxDip, tRyDip);
        }

        // Base ellipses
        var dipCenters = new List<Point>(plan.Points.Count);
        foreach (var pt in plan.Points)
        {
            Point cDip = MonitorHelper.PhysicalScreenToDip(OwnerOverlay, new ScreenPoint(pt.X, pt.Y));
            dipCenters.Add(cDip);

            (Brush fill, Pen border) = pt.Status switch
            {
                PlacementStatus.Active => (ActiveFillBrush, ActiveBorderPen),
                PlacementStatus.Completed => (CompletedFillBrush, CompletedBorderPen),
                PlacementStatus.Skipped => (SkippedFillBrush, SkippedBorderPen),
                _ => (PendingFillBrush, PendingBorderPen)
            };

            dc.DrawEllipse(fill, border, cDip, bRxDip, bRyDip);
        }

        // Route polyline
        if (dipCenters.Count > 1)
        {
            var geom = new StreamGeometry();
            using (var ctx = geom.Open())
            {
                ctx.BeginFigure(dipCenters[0], false, false);
                for (int i = 1; i < dipCenters.Count; i++)
                {
                    ctx.LineTo(dipCenters[i], true, false);
                }
            }
            geom.Freeze();
            dc.DrawGeometry(null, RoutePen, geom);
        }

        // Numbered base centers (for Active point, keep center transparent so screen ghost probe stays unobstructed)
        double dpiScale = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        for (int i = 0; i < plan.Points.Count; i++)
        {
            var pt = plan.Points[i];
            Point cDip = MonitorHelper.PhysicalScreenToDip(OwnerOverlay, new ScreenPoint(pt.X, pt.Y));

            if (pt.Status == PlacementStatus.Active)
            {
                dc.DrawEllipse(null, ActiveBorderPen, cDip, 22, 22);

                var ftActive = new FormattedText(
                    pt.Index.ToString(CultureInfo.InvariantCulture),
                    CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight,
                    MonoTypeface,
                    11,
                    Brushes.Black,
                    dpiScale);

                Point badgePos = new(cDip.X, cDip.Y - 33);
                dc.DrawEllipse(IndexBubbleActiveBrush, IndexBubblePen, badgePos, 11, 11);
                dc.DrawText(ftActive, new Point(badgePos.X - ftActive.Width / 2.0, badgePos.Y - ftActive.Height / 2.0));
                continue;
            }

            Brush bubbleFill = pt.Status switch
            {
                PlacementStatus.Completed => IndexBubbleDoneBrush,
                PlacementStatus.Skipped => IndexBubbleSkippedBrush,
                _ => IndexBubblePendingBrush
            };

            dc.DrawEllipse(bubbleFill, IndexBubblePen, cDip, 9.5, 9.5);

            var ft = new FormattedText(
                pt.Index.ToString(CultureInfo.InvariantCulture),
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                MonoTypeface,
                9.5,
                Brushes.White,
                dpiScale);

            dc.DrawText(ft, new Point(cDip.X - ft.Width / 2.0, cDip.Y - ft.Height / 2.0));
        }

        // Info badge near cursor during live drag
        if (Mode == AppMode.SelectingArea && IsDraggingArea && HasCursor)
        {
            Point cursorDip = MonitorHelper.PhysicalScreenToDip(OwnerOverlay, CursorPhysical);
            string info = plan.Points.Count == 0
                ? "Баз: 0  |  Нет доступных мест для постройки"
                : $"Баз: {plan.Points.Count}  |  Оценка времени: ~{plan.EstimatedDurationSeconds:F1} сек";
            DrawCursorBadge(dc, cursorDip, info);
        }
    }

    private void DrawTopBanner(DrawingContext dc)
    {
        string? text = Mode switch
        {
            AppMode.CalibratingMenu => "Кликните по иконке 'Передовая база' в меню игры (Esc — отмена)",
            AppMode.CalibratingRadius => "Зажмите ЛКМ в центре поставленной базы и растяните эллипс по границе света (Esc — отмена)",
            AppMode.SelectingArea => IsDraggingArea
                ? "Отпустите ЛКМ для фиксации области (Esc / ПКМ — отмена)"
                : SelectedShape == TargetAreaShape.Rectangle
                    ? "Зажмите ЛКМ в углу области и протяните прямоугольник к противоположному углу (Esc / ПКМ — отмена)"
                    : "Зажмите ЛКМ в центре нужного участка и потяните наружу (Esc / ПКМ — отмена)",
            AppMode.AwaitingConfirmation when CurrentPlan is not null =>
                $"Область готова: {CurrentPlan.Points.Count} баз (~{CurrentPlan.EstimatedDurationSeconds:F1} сек)  •  Enter / Space — Старт  •  ЛКМ — перевыбрать  •  Esc / ПКМ — отмена",
            AppMode.Running => $"Выполнение: {RunCurrentIndex} из {RunTotalCount}  •  {StopHotkeyName} / Esc — экстренная остановка",
            _ => null
        };

        if (string.IsNullOrEmpty(text)) return;

        double dpiScale = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var ft = new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            UiTypeface,
            13.5,
            Brushes.White,
            dpiScale);

        double padX = 16;
        double padY = 8;
        double w = ft.Width + padX * 2;
        double h = ft.Height + padY * 2;
        double x = (ActualWidth - w) / 2.0;
        double y = 18;

        dc.DrawRoundedRectangle(BannerBgBrush, BannerBorderPen, new Rect(x, y, w, h), 8, 8);
        dc.DrawText(ft, new Point(x + padX, y + padY));
    }

    private void DrawCursorBadge(DrawingContext dc, Point cursorDip, string text)
    {
        double dpiScale = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var ft = new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            UiTypeface,
            13,
            Brushes.White,
            dpiScale);

        double padX = 10;
        double padY = 6;
        double w = ft.Width + padX * 2;
        double h = ft.Height + padY * 2;

        double x = cursorDip.X + 18;
        double y = cursorDip.Y + 18;
        if (x + w > ActualWidth - 8) x = cursorDip.X - w - 16;
        if (y + h > ActualHeight - 8) y = cursorDip.Y - h - 16;
        x = Math.Max(8, x);
        y = Math.Max(8, y);

        dc.DrawRoundedRectangle(BadgeBgBrush, BadgeBorderPen, new Rect(x, y, w, h), 6, 6);
        dc.DrawText(ft, new Point(x + padX, y + padY));
    }

    private void DrawBadge(DrawingContext dc, Point pos, string text, Brush accentBrush)
    {
        double dpiScale = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var ft = new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            UiTypeface,
            11.5,
            accentBrush,
            dpiScale);

        double padX = 7;
        double padY = 3;
        double w = ft.Width + padX * 2;
        double h = ft.Height + padY * 2;
        dc.DrawRoundedRectangle(BadgeBgBrush, null, new Rect(pos.X, pos.Y, w, h), 4, 4);
        dc.DrawText(ft, new Point(pos.X + padX, pos.Y + padY));
    }
}
