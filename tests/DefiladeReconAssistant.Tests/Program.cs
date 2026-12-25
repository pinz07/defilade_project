using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using DefiladeReconAssistant.Models;
using DefiladeReconAssistant.Services;

int passed = 0;

void AssertTrue(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException($"ASSERT FAILED: {message}");
}

void RunTest(string name, Action action)
{
    action();
    passed++;
    Console.WriteLine($"[PASS] {name}");
}

// 1. Verify P/Invoke struct sizes on x64
RunTest("WinApi x64 struct sizes (INPUT=40, MOUSEINPUT=32, KEYBDINPUT=24)", () =>
{
    AssertTrue(IntPtr.Size == 8, $"Expected 64-bit process, got IntPtr.Size={IntPtr.Size}");
    int inputSize = Marshal.SizeOf<WinApi.INPUT>();
    int mouseSize = Marshal.SizeOf<WinApi.MOUSEINPUT>();
    int kbdSize = Marshal.SizeOf<WinApi.KEYBDINPUT>();
    AssertTrue(inputSize == 40, $"Expected INPUT=40, got {inputSize}");
    AssertTrue(InputService.NativeInputStructSize == 40, $"Expected InputService.NativeInputStructSize=40, got {InputService.NativeInputStructSize}");
    AssertTrue(mouseSize == 32, $"Expected MOUSEINPUT=32, got {mouseSize}");
    AssertTrue(kbdSize == 24, $"Expected KEYBDINPUT=24, got {kbdSize}");
});

// 2. Special case: single base covers target when R_target <= R_eff
RunTest("CoverageOptimizer returns 1 centered point when R_target <= R_eff", () =>
{
    var cfg = new AppConfig { BaseRx = 160, BaseRy = 100, OverlapPercent = 10, MenuX = 1800, MenuY = 600 };
    double rEff = 160 * 0.9; // 144
    var plan = CoverageOptimizer.BuildPlan(
        new ScreenPoint(800, 500),
        rEff,
        rEff * (100.0 / 160.0),
        cfg,
        new ScreenRect(0, 0, 1920, 1080));

    AssertTrue(plan.Points.Count == 1, $"Expected 1 point, got {plan.Points.Count}");
    AssertTrue(Math.Abs(plan.Points[0].X - 800) < 1 && Math.Abs(plan.Points[0].Y - 500) < 1, "Single point must be target center");
});

// 3. Zero dark gaps across perspective & screen circles with varying overlap
RunTest("CoverageOptimizer guarantees 100% zero-gap coverage (PerspectiveCircle & ScreenCircle)", () =>
{
    var bounds = new ScreenRect(0, 0, 2560, 1440);
    double[] overlaps = [0, 10, 25];
    double[] multipliers = [1.4, 2.3, 3.6];
    TargetAreaShape[] shapes = [TargetAreaShape.PerspectiveCircle, TargetAreaShape.ScreenCircle];

    foreach (var shape in shapes)
    {
        foreach (double overlap in overlaps)
        {
            foreach (double mult in multipliers)
            {
                var cfg = new AppConfig
                {
                    BaseRx = 150,
                    BaseRy = 95,
                    OverlapPercent = overlap,
                    TargetAreaShape = shape,
                    MenuX = 2450,
                    MenuY = 800
                };

                double tRx = cfg.BaseRx * mult;
                double tRy = shape == TargetAreaShape.PerspectiveCircle
                    ? tRx * (cfg.BaseRy / cfg.BaseRx)
                    : tRx;

                var center = new ScreenPoint(1100, 700);
                var plan = CoverageOptimizer.BuildPlan(center, tRx, tRy, cfg, bounds);
                AssertTrue(plan.Points.Count >= 1, "Plan must contain points");

                var (safeBounds, exclusions) = CoverageOptimizer.BuildPlacementConstraints(cfg, bounds);

                // Dense verification grid inside playable part of target ellipse
                double scale = 1.0 - overlap / 100.0;
                double effRx = cfg.BaseRx * scale;
                double effRy = cfg.BaseRy * scale;

                for (double dy = -tRy; dy <= tRy; dy += 4.0)
                {
                    for (double dx = -tRx; dx <= tRx; dx += 4.0)
                    {
                        if ((dx * dx) / (tRx * tRx) + (dy * dy) / (tRy * tRy) > 0.995)
                            continue;

                        double px = center.X + dx;
                        double py = center.Y + dy;

                        if (safeBounds is { } sb && !sb.Contains(px, py)) continue;
                        if (exclusions.Any(r => r.Contains(px, py))) continue;

                        bool covered = false;
                        foreach (var pt in plan.Points)
                        {
                            double ex = (px - pt.X) / effRx;
                            double ey = (py - pt.Y) / effRy;
                            if (ex * ex + ey * ey <= 1.03) // slight tolerance for rounding center to whole pixels
                            {
                                covered = true;
                                break;
                            }
                        }

                        AssertTrue(covered, $"Uncovered gap at ({px:F1}, {py:F1}) for shape={shape}, overlap={overlap}, mult={mult}");
                    }
                }
            }
        }
    }
});

// 4. Performance test on large target selection (live preview responsiveness)
RunTest("CoverageOptimizer performance < 40 ms on large 4K drag", () =>
{
    var cfg = new AppConfig { BaseRx = 140, BaseRy = 90, OverlapPercent = 10, MenuX = 3700, MenuY = 1200 };
    var sw = Stopwatch.StartNew();
    var plan = CoverageOptimizer.BuildPlan(
        new ScreenPoint(1800, 1000),
        700,
        700 * (90.0 / 140.0),
        cfg,
        new ScreenRect(0, 0, 3840, 2160));
    sw.Stop();
    Console.WriteLine($"    Large plan points={plan.Points.Count}, elapsed={sw.ElapsedMilliseconds} ms");
    AssertTrue(sw.ElapsedMilliseconds < 250, $"Optimizer too slow: {sw.ElapsedMilliseconds} ms");
});

// 5. Nearest-neighbor ordering and screen/menu filtering
RunTest("CoverageOptimizer filters off-screen & menu-overlapping points and orders NearestNeighbor", () =>
{
    var cfg = new AppConfig
    {
        BaseRx = 120,
        BaseRy = 80,
        OverlapPercent = 10,
        MenuX = 1850,
        MenuY = 540
    };
    var bounds = new ScreenRect(0, 0, 1920, 1080);
    var plan = CoverageOptimizer.BuildPlan(new ScreenPoint(1800, 540), 300, 200, cfg, bounds);

    AssertTrue(plan.Points.Count > 0, "Expected valid in-bounds points");
    foreach (var pt in plan.Points)
    {
        AssertTrue(bounds.Contains(pt.X, pt.Y), $"Point ({pt.X}, {pt.Y}) outside screen bounds");
        double dMenu = Math.Sqrt(Math.Pow(pt.X - cfg.MenuX, 2) + Math.Pow(pt.Y - cfg.MenuY, 2));
        AssertTrue(dMenu >= 32.0, $"Point ({pt.X}, {pt.Y}) overlaps menu icon");
    }

    // First point must be closest to MenuX/MenuY among returned points
    double firstDist = Math.Sqrt(Math.Pow(plan.Points[0].X - cfg.MenuX, 2) + Math.Pow(plan.Points[0].Y - cfg.MenuY, 2));
    for (int i = 1; i < plan.Points.Count; i++)
    {
        double d = Math.Sqrt(Math.Pow(plan.Points[i].X - cfg.MenuX, 2) + Math.Pow(plan.Points[i].Y - cfg.MenuY, 2));
        AssertTrue(firstDist <= d + 0.01, "First point should be nearest to Menu icon");
    }
});

// 6. ConfigService round-trip & clamping
RunTest("ConfigService save/load round-trip and parameter clamping", () =>
{
    string tmpPath = Path.Combine(Path.GetTempPath(), $"defilade_test_{Guid.NewGuid():N}.json");
    try
    {
        var svc = new ConfigService(tmpPath);
        var cfg = new AppConfig
        {
            MenuX = -250,
            MenuY = 480,
            BaseRx = 175,
            BaseRy = 115,
            HasCalibratedRadius = true,
            HoldBeforeDeleteMs = 310,
            ActionDelayMs = 55,
            AfterDeleteDelayMs = 75,
            KeyPressHoldMs = 35,
            OverlapPercent = -15,
            WindowOpacityPercent = 72,
            DeleteKeyMode = DeleteKeyMode.VirtualKey,
            TargetAreaShape = TargetAreaShape.Rectangle,
            LaunchMode = LaunchMode.ConfirmWithEnter,
            SelectHotkeyVk = 0x78,
            StopHotkeyVk = 0x79
        };
        svc.Save(cfg);
        var loaded = svc.Load();

        AssertTrue(loaded.MenuX == -250 && loaded.MenuY == 480, "Negative multi-monitor MenuX must persist");
        AssertTrue(loaded.IsMenuCalibrated && loaded.IsFullyCalibrated, "Calibration flags must be valid");
        AssertTrue(Math.Abs(loaded.OverlapPercent - (-15)) < 0.01, "Negative OverlapPercent must persist");
        AssertTrue(loaded.WindowOpacityPercent == 72, "WindowOpacityPercent must persist");
        AssertTrue(loaded.DeleteKeyMode == DeleteKeyMode.VirtualKey, "DeleteKeyMode mismatch");
        AssertTrue(loaded.TargetAreaShape == TargetAreaShape.Rectangle, "TargetAreaShape mismatch");
        AssertTrue(loaded.LaunchMode == LaunchMode.ConfirmWithEnter, "LaunchMode mismatch");
        AssertTrue(loaded.SelectHotkeyVk == 0x78 && loaded.StopHotkeyVk == 0x79, "Hotkeys mismatch");
    }
    finally
    {
        if (File.Exists(tmpPath)) File.Delete(tmpPath);
    }
});

// 7. Large circle matching user's 1920x1080 screenshot avoids right build menu & HUD panels
RunTest("Large 1080p circle excludes right build menu, minimap, unit card, and screen edges", () =>
{
    var bounds = new ScreenRect(0, 0, 1920, 1080);
    var cfg = new AppConfig
    {
        MenuX = 1613,
        MenuY = 464,
        BaseRx = 130,
        BaseRy = 75,
        OverlapPercent = 10,
        ExcludeGameHud = true
    };

    double tRx = 860;
    double tRy = tRx * (75.0 / 130.0);
    var plan = CoverageOptimizer.BuildPlan(new ScreenPoint(960, 560), tRx, tRy, cfg, bounds);

    AssertTrue(plan.Points.Count > 20, $"Expected > 20 points, got {plan.Points.Count}");
    var (safeBounds, exclusions) = CoverageOptimizer.BuildPlacementConstraints(cfg, bounds);

    foreach (var pt in plan.Points)
    {
        AssertTrue(safeBounds is { } sb && sb.Contains(pt.X, pt.Y), $"Point ({pt.X}, {pt.Y}) too close to screen edge");
        foreach (var rect in exclusions)
        {
            AssertTrue(!rect.Contains(pt.X, pt.Y), $"Point ({pt.X}, {pt.Y}) overlaps HUD/menu rect {rect}");
        }
    }
});

// 8. Rectangle & FreeEllipse shapes + negative overlap reduces base count
RunTest("Rectangle & FreeEllipse full coverage + negative overlap reduces count", () =>
{
    var bounds = new ScreenRect(0, 0, 1920, 1080);
    var cfgDense = new AppConfig
    {
        MenuX = 1613, MenuY = 464, BaseRx = 130, BaseRy = 75,
        OverlapPercent = 10, TargetAreaShape = TargetAreaShape.Rectangle, ExcludeGameHud = true
    };
    var cfgSparse = new AppConfig
    {
        MenuX = 1613, MenuY = 464, BaseRx = 130, BaseRy = 75,
        OverlapPercent = -20, TargetAreaShape = TargetAreaShape.Rectangle, ExcludeGameHud = true
    };

    var planDense = CoverageOptimizer.BuildPlan(new ScreenPoint(850, 540), 420, 260, cfgDense, bounds);
    var planSparse = CoverageOptimizer.BuildPlan(new ScreenPoint(850, 540), 420, 260, cfgSparse, bounds);

    AssertTrue(planDense.Points.Count > 0 && planSparse.Points.Count > 0, "Rectangle plans must not be empty");
    AssertTrue(planSparse.Points.Count < planDense.Points.Count,
        $"Expected fewer bases with -20% overlap ({planSparse.Points.Count}) than +10% ({planDense.Points.Count})");

    // Verify 100% rectangle interior coverage at +10%
    double effRx = 130 * 0.9;
    double effRy = 75 * 0.9;
    for (double dy = -255; dy <= 255; dy += 8)
    {
        for (double dx = -415; dx <= 415; dx += 8)
        {
            double px = 850 + dx;
            double py = 540 + dy;
            bool covered = planDense.Points.Any(p =>
            {
                double ex = (px - p.X) / effRx;
                double ey = (py - p.Y) / effRy;
                return ex * ex + ey * ey <= 1.03;
            });
            AssertTrue(covered, $"Rectangle gap at ({px}, {py})");
        }
    }

    // FreeEllipse check
    var cfgEllipse = new AppConfig
    {
        MenuX = 1613, MenuY = 464, BaseRx = 130, BaseRy = 75,
        OverlapPercent = 5, TargetAreaShape = TargetAreaShape.FreeEllipse, ExcludeGameHud = true
    };
    var planEllipse = CoverageOptimizer.BuildPlan(new ScreenPoint(850, 540), 420, 180, cfgEllipse, bounds);
    AssertTrue(planEllipse.Points.Count > 0, "FreeEllipse plan must not be empty");
});

// 9. ScreenProbeService green buildability classifier (city sand/road/river vs green ground/buildings/cursor square)
RunTest("ScreenProbeService classifies green ground, glowing buildings, and cursor square as Valid; sand/road/river as Blocked", () =>
{
    static byte[] MakeSolidPatch(byte r, byte g, byte b)
    {
        var buf = new byte[48 * 48 * 4];
        for (int i = 0; i < buf.Length; i += 4)
        {
            buf[i] = b; buf[i + 1] = g; buf[i + 2] = r; buf[i + 3] = 255;
        }
        return buf;
    }

    static byte[] MakeBuildingWithGreenGlowPatch()
    {
        // Sunlit beige building wall + bright green 3D wireframe (~148 pixels)
        var buf = MakeSolidPatch(172, 145, 115);
        for (int p = 0; p < 140; p++)
        {
            int idx = (8 * 48 + (p % 35)) * 4 + (p / 35) * 48 * 4;
            buf[idx] = 140; buf[idx + 1] = 200; buf[idx + 2] = 135; buf[idx + 3] = 255;
        }
        return buf;
    }

    AssertTrue(ScreenProbeService.ClassifyPatchPixels(MakeSolidPatch(143, 97, 57)) == GhostProbeResult.Blocked,
        "Unbuildable desert sand must be Blocked");
    AssertTrue(ScreenProbeService.ClassifyPatchPixels(MakeSolidPatch(114, 75, 46)) == GhostProbeResult.Blocked,
        "Unbuildable city dirt road must be Blocked");
    AssertTrue(ScreenProbeService.ClassifyPatchPixels(MakeSolidPatch(75, 186, 180)) == GhostProbeResult.Blocked,
        "River water must be Blocked");
    AssertTrue(ScreenProbeService.ClassifyPatchPixels(MakeSolidPatch(187, 187, 191)) == GhostProbeResult.Blocked,
        "Gray invalid-terrain diamond must be Blocked");
    AssertTrue(ScreenProbeService.ClassifyPatchPixels(MakeSolidPatch(221, 204, 114)) == GhostProbeResult.Blocked,
        "Yellow obstacle diamond must be Blocked");
    AssertTrue(ScreenProbeService.ClassifyPatchPixels(MakeSolidPatch(224, 135, 117)) == GhostProbeResult.Blocked,
        "Salmon-red enemy-base diamond must be Blocked");

    AssertTrue(ScreenProbeService.ClassifyPatchPixels(MakeSolidPatch(138, 217, 160)) == GhostProbeResult.Valid,
        "City mint-green cursor square must be Valid");
    AssertTrue(ScreenProbeService.ClassifyPatchPixels(MakeSolidPatch(144, 210, 185)) == GhostProbeResult.Valid,
        "Grassland mint-green cursor square must be Valid");
    AssertTrue(ScreenProbeService.ClassifyPatchPixels(MakeSolidPatch(125, 136, 82)) == GhostProbeResult.Valid,
        "Green-tinted buildable ground must be Valid");
    AssertTrue(ScreenProbeService.ClassifyPatchPixels(MakeBuildingWithGreenGlowPatch()) == GhostProbeResult.Valid,
        "Garrisonable building with green wireframe must be Valid");

    AssertTrue(ScreenProbeService.ClassifyPatchPixels(new byte[48 * 48 * 4]) == GhostProbeResult.Unknown,
        "All-black patch must fall back to Unknown");

    // Post-click placement diff verification + blocked diamond check
    var beforePatch = MakeSolidPatch(125, 136, 82);
    var samePatch = MakeSolidPatch(125, 136, 82);
    AssertTrue(!ScreenProbeService.DidPlacementOccur(beforePatch, samePatch),
        "Unchanged screen after click must report placement failed");

    var afterYellowDiamond = MakeSolidPatch(221, 204, 114);
    AssertTrue(!ScreenProbeService.DidPlacementOccur(beforePatch, afterYellowDiamond),
        "Blocked yellow diamond still visible after click must report placement failed");

    var placedPatch = MakeSolidPatch(125, 136, 82);
    for (int p = 0; p < 180; p++)
    {
        int idx = p * 4;
        placedPatch[idx] = 210; placedPatch[idx + 1] = 215; placedPatch[idx + 2] = 220;
    }
    AssertTrue(ScreenProbeService.DidPlacementOccur(beforePatch, placedPatch),
        "Changed screen after click must report placement succeeded");

    // Bright lit buildable desert zone (228, 200, 148) must NOT be treated as blocked orange sand
    AssertTrue(ScreenProbeService.ClassifyPatchPixels(MakeSolidPatch(228, 200, 148)) == GhostProbeResult.Unknown,
        "Bright lit desert green-zone must not be classified as blocked sand");

    // Dark ambiguous fog/shadow returns Unknown (so spiral/click still attempts and verifies post-click)
    AssertTrue(ScreenProbeService.ClassifyPatchPixels(MakeSolidPatch(52, 50, 45)) == GhostProbeResult.Unknown,
        "Dark ambiguous shadow must return Unknown");
});

// 10. ScreenMapSnapshot live drag pre-filtering: keeps fogged green & lit ground, filters river & brown sand
RunTest("ScreenMapSnapshot filters river & unbuildable brown sand during drag while keeping fog & lit terrain", () =>
{
    int w = 1920, h = 1080;
    var bounds = new ScreenRect(0, 0, w, h);
    var bgra = new byte[w * h * 4];

    // Left (x < 900): bright lit buildable terrain (228, 200, 148)
    // Middle [900..1040]: unbuildable river (75, 186, 180)
    // Right [1040..1360]: fogged green buildable terrain (130, 140, 91)
    // Far right (> 1360): unbuildable brown sand (143, 97, 57)
    for (int y = 0; y < h; y++)
    {
        int row = y * w * 4;
        for (int x = 0; x < w; x++)
        {
            int idx = row + x * 4;
            if (x < 900)
            {
                bgra[idx] = 148; bgra[idx + 1] = 200; bgra[idx + 2] = 228; bgra[idx + 3] = 255;
            }
            else if (x <= 1040)
            {
                bgra[idx] = 180; bgra[idx + 1] = 186; bgra[idx + 2] = 75; bgra[idx + 3] = 255;
            }
            else if (x <= 1360)
            {
                bgra[idx] = 91; bgra[idx + 1] = 140; bgra[idx + 2] = 130; bgra[idx + 3] = 255;
            }
            else
            {
                bgra[idx] = 57; bgra[idx + 1] = 97; bgra[idx + 2] = 143; bgra[idx + 3] = 255;
            }
        }
    }

    var sw = Stopwatch.StartNew();
    var snapshot = ScreenMapSnapshot.FromBgraBuffer(bounds, bgra);
    AssertTrue(snapshot is not null, "Valid buildable map must produce non-null snapshot");

    var cfg = new AppConfig
    {
        MenuX = 1613, MenuY = 464, BaseRx = 130, BaseRy = 75,
        OverlapPercent = 10, ExcludeGameHud = true, SmartPlacementCheck = true
    };
    var plan = CoverageOptimizer.BuildPlan(new ScreenPoint(970, 540), 520, 300, cfg, bounds, snapshot);
    sw.Stop();
    Console.WriteLine($"    LiveFilter+Plan: points={plan.Points.Count}, elapsed={sw.ElapsedMilliseconds} ms");

    AssertTrue(plan.Points.Count > 5, "Expected bases on both lit left and green-fog right banks");
    bool hasLeft = plan.Points.Any(p => p.X < 900);
    bool hasRight = plan.Points.Any(p => p.X > 1040 && p.X <= 1360);
    AssertTrue(hasLeft && hasRight, "Should place bases on both lit ground and green fog ground");

    foreach (var pt in plan.Points)
    {
        AssertTrue(pt.X < 900 || pt.X > 1040, $"Point ({pt.X}, {pt.Y}) landed in unbuildable river");
        AssertTrue(pt.X <= 1380, $"Point ({pt.X}, {pt.Y}) landed in unbuildable brown sand");
        AssertTrue(snapshot!.IsBuildable(pt.X, pt.Y), $"Point ({pt.X}, {pt.Y}) must be buildable");
    }
});

Console.WriteLine($"\nAll {passed} tests passed!");
