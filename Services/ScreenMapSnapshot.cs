using System.Runtime.InteropServices;
using DefiladeReconAssistant.Models;

namespace DefiladeReconAssistant.Services;

/// <summary>
/// Fast coarse-grid snapshot of the active monitor captured when the user starts dragging on the overlay.
/// Filters out unbuildable terrain (rivers, cliffs, non-green roads/sand) during live placement planning.
/// </summary>
public sealed class ScreenMapSnapshot
{
    public const int CellSize = 12;

    private readonly struct CellStats
    {
        public readonly byte GreenSq;
        public readonly byte GreenWire;
        public readonly byte GreenGround;
        public readonly byte River;
        public readonly byte BrownSand;
        public readonly byte Blocked;
        public readonly byte AvgLum;

        public CellStats(byte greenSq, byte greenWire, byte greenGround, byte river, byte brownSand, byte blocked, byte avgLum)
        {
            GreenSq = greenSq;
            GreenWire = greenWire;
            GreenGround = greenGround;
            River = river;
            BrownSand = brownSand;
            Blocked = blocked;
            AvgLum = avgLum;
        }
    }

    private readonly ScreenRect _bounds;
    private readonly int _cols;
    private readonly int _rows;
    private readonly CellStats[] _cells;

    private ScreenMapSnapshot(ScreenRect bounds, int cols, int rows, CellStats[] cells)
    {
        _bounds = bounds;
        _cols = cols;
        _rows = rows;
        _cells = cells;
    }

    public static ScreenMapSnapshot? CaptureMonitor(ScreenRect monitorBounds)
    {
        if (monitorBounds.Width <= 0 || monitorBounds.Height <= 0)
            return null;

        byte[]? bgra = CaptureScreenRectBgra(monitorBounds.Left, monitorBounds.Top, monitorBounds.Width, monitorBounds.Height);
        if (bgra is null)
            return null;

        return FromBgraBuffer(monitorBounds, bgra);
    }

    internal static ScreenMapSnapshot? FromBgraBuffer(ScreenRect bounds, byte[] bgra)
    {
        int width = bounds.Width;
        int height = bounds.Height;
        int cols = Math.Max(1, width / CellSize);
        int rows = Math.Max(1, height / CellSize);
        var cells = new CellStats[cols * rows];
        int buildableCells = 0;

        for (int gy = 0; gy < rows; gy++)
        {
            int y0 = gy * CellSize;
            for (int gx = 0; gx < cols; gx++)
            {
                int x0 = gx * CellSize;
                int greenSq = 0, greenWire = 0, greenGround = 0, river = 0, brownSand = 0, blocked = 0;
                double lumSum = 0;
                int samples = 0;

                for (int dy = 1; dy < CellSize; dy += 2)
                {
                    int py = y0 + dy;
                    if (py >= height) break;
                    int rowOffset = py * width * 4;

                    for (int dx = 1; dx < CellSize; dx += 2)
                    {
                        int px = x0 + dx;
                        if (px >= width) break;
                        int i = rowOffset + px * 4;

                        byte b = bgra[i];
                        byte g = bgra[i + 1];
                        byte r = bgra[i + 2];

                        samples++;
                        lumSum += 0.299 * r + 0.587 * g + 0.114 * b;

                        int max = Math.Max(r, Math.Max(g, b));
                        int min = Math.Min(r, Math.Min(g, b));

                        if (g >= 135 && b >= 135 && r < 115 && g - b <= 18)
                        {
                            river++;
                            continue;
                        }

                        if ((r >= 172 && r <= 206 && g >= 172 && g <= 206 && b >= 174 && b <= 210 && (max - min) <= 12) ||
                            (r >= 195 && g >= 180 && b >= 85 && b <= 145 && Math.Abs(r - g) <= 30 && (r - b) >= 75 && (g - b) >= 60) ||
                            (r >= 195 && g >= 95 && g <= 165 && b >= 85 && b <= 155 && (r - g) >= 60 && (r - b) >= 70 && Math.Abs(g - b) <= 35))
                        {
                            blocked++;
                        }

                        if (g >= 180 && g - r >= 30 && g - b >= 18 && r >= 105)
                        {
                            greenSq++;
                        }
                        else if (g >= 150 && g - r >= 22 && g - b >= 15)
                        {
                            greenWire++;
                        }
                        else if (g >= 110 && g - r >= -2 && g - b >= 38)
                        {
                            greenGround++;
                        }
                        else if (r >= 100 && r - g >= 22 && r >= g * 1.24)
                        {
                            brownSand++;
                        }
                    }
                }

                byte avgLum = samples > 0 ? (byte)Math.Clamp(Math.Round(lumSum / samples), 0, 255) : (byte)0;
                if (greenSq + greenWire + greenGround >= 4 || avgLum >= 165)
                {
                    buildableCells++;
                }

                cells[gy * cols + gx] = new CellStats(
                    (byte)greenSq,
                    (byte)greenWire,
                    (byte)greenGround,
                    (byte)river,
                    (byte)brownSand,
                    (byte)blocked,
                    avgLum);
            }
        }

        // If no buildable/lit pixels exist (e.g. exclusive fullscreen black frame or menu wasn't open), disable pre-filter safely
        if (buildableCells < 15)
            return null;

        return new ScreenMapSnapshot(bounds, cols, rows, cells);
    }

    public bool IsBuildable(double physicalX, double physicalY)
    {
        if (!IsCoreBuildable(physicalX, physicalY, out bool isBuildingWireframe))
            return false;

        // City garrisonable buildings have narrow footprints; don't require extra open-ground margin around them
        if (isBuildingWireframe)
            return true;

        // Require clearance around the base diamond (~24 px horizontal, ~18 px vertical)
        // so bases are not placed right on cliff/river/border edges.
        return IsCoreBuildable(physicalX - 24, physicalY, out _) &&
               IsCoreBuildable(physicalX + 24, physicalY, out _) &&
               IsCoreBuildable(physicalX, physicalY - 18, out _) &&
               IsCoreBuildable(physicalX, physicalY + 18, out _);
    }

    private bool IsCoreBuildable(double physicalX, double physicalY, out bool isBuildingWireframe)
    {
        isBuildingWireframe = false;
        if (!_bounds.Contains(physicalX, physicalY))
            return false;

        int gxCenter = Math.Clamp((int)((physicalX - _bounds.Left) / CellSize), 0, _cols - 1);
        int gyCenter = Math.Clamp((int)((physicalY - _bounds.Top) / CellSize), 0, _rows - 1);

        int xMin = Math.Max(0, gxCenter - 2);
        int xMax = Math.Min(_cols - 1, gxCenter + 1);
        int yMin = Math.Max(0, gyCenter - 2);
        int yMax = Math.Min(_rows - 1, gyCenter + 1);

        int greenSq = 0, greenWire = 0, greenGround = 0, river = 0, brownSand = 0, blocked = 0;
        int innerSand = 0;
        int lumSum = 0;
        int cellCount = 0;

        for (int gy = yMin; gy <= yMax; gy++)
        {
            bool isInnerY = gy >= gyCenter - 1 && gy <= gyCenter;
            int rowIdx = gy * _cols;
            for (int gx = xMin; gx <= xMax; gx++)
            {
                ref readonly CellStats c = ref _cells[rowIdx + gx];
                greenSq += c.GreenSq * 4;
                greenWire += c.GreenWire * 4;
                greenGround += c.GreenGround * 4;
                river += c.River * 4;
                brownSand += c.BrownSand * 4;
                blocked += c.Blocked * 4;
                lumSum += c.AvgLum;
                cellCount++;
                if (isInnerY && gx >= gxCenter - 1 && gx <= gxCenter)
                {
                    innerSand += c.BrownSand * 4;
                }
            }
        }

        if (blocked >= 120)
            return false;

        if (river >= 140 && greenSq < 250)
            return false;

        if (brownSand >= 280 && greenSq < 60 && greenWire < 35 && greenGround < 200)
            return false;

        double avgLum = cellCount > 0 ? lumSum / (double)cellCount : 0;
        int totalBrightGreen = greenSq + greenWire;
        if (totalBrightGreen >= 70 && brownSand < 900)
        {
            isBuildingWireframe = true;
            return true;
        }

        return greenSq >= 80 ||
               ((greenGround + greenWire) >= 360 && innerSand < 25) ||
               (avgLum >= 165 && river < 120 && brownSand < 260);
    }

    private static byte[]? CaptureScreenRectBgra(int x, int y, int width, int height)
    {
        IntPtr screenDc = WinApi.GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero) return null;

        IntPtr memDc = IntPtr.Zero;
        IntPtr hBitmap = IntPtr.Zero;
        IntPtr oldObj = IntPtr.Zero;

        try
        {
            memDc = WinApi.CreateCompatibleDC(screenDc);
            if (memDc == IntPtr.Zero) return null;

            var bmi = new WinApi.BITMAPINFO
            {
                bmiHeader = new WinApi.BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<WinApi.BITMAPINFOHEADER>(),
                    biWidth = width,
                    biHeight = -height,
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0
                }
            };

            hBitmap = WinApi.CreateDIBSection(memDc, ref bmi, WinApi.DIB_RGB_COLORS, out IntPtr bits, IntPtr.Zero, 0);
            if (hBitmap == IntPtr.Zero || bits == IntPtr.Zero) return null;

            oldObj = WinApi.SelectObject(memDc, hBitmap);
            if (!WinApi.BitBlt(memDc, 0, 0, width, height, screenDc, x, y, WinApi.SRCCOPY))
                return null;

            byte[] buffer = new byte[width * height * 4];
            Marshal.Copy(bits, buffer, 0, buffer.Length);
            return buffer;
        }
        finally
        {
            if (oldObj != IntPtr.Zero && memDc != IntPtr.Zero) WinApi.SelectObject(memDc, oldObj);
            if (hBitmap != IntPtr.Zero) WinApi.DeleteObject(hBitmap);
            if (memDc != IntPtr.Zero) WinApi.DeleteDC(memDc);
            WinApi.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }
}
