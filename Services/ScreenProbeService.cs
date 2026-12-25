using System.Runtime.InteropServices;

namespace DefiladeReconAssistant.Services;

public enum GhostProbeResult
{
    Valid,
    Blocked,
    Unknown
}

public sealed class ScreenProbeService
{
    private const int PatchSize = 48;

    /// <summary>
    /// Captures a 48x48 physical pixel patch centered at (physicalX, physicalY)
    /// and classifies Defilade's placement indicator (green ground/diamond/building vs gray/yellow/red blocked).
    /// </summary>
    public GhostProbeResult ProbePlacementGhost(double physicalX, double physicalY)
    {
        byte[]? bgra = CapturePatch(physicalX, physicalY);
        if (bgra is null)
            return GhostProbeResult.Unknown;

        return ClassifyPatchPixels(bgra, PatchSize, PatchSize);
    }

    public byte[]? CapturePatch(double physicalX, double physicalY)
    {
        int left = (int)Math.Round(physicalX) - PatchSize / 2;
        int top = (int)Math.Round(physicalY) - PatchSize / 2;
        return CaptureScreenPatchBgra(left, top, PatchSize, PatchSize);
    }

    /// <summary>
    /// Returns true if the patch contains a Gray (invalid terrain), Yellow (obstacle),
    /// or Salmon-Red (enemy base nearby) placement diamond.
    /// </summary>
    internal static bool ContainsBlockedDiamond(ReadOnlySpan<byte> bgra, int minPixels = 350)
    {
        int grayCount = 0;
        int yellowCount = 0;
        int redCount = 0;

        for (int i = 0; i + 3 < bgra.Length; i += 4)
        {
            byte b = bgra[i];
            byte g = bgra[i + 1];
            byte r = bgra[i + 2];

            ClassifyBlockedPixel(r, g, b, ref grayCount, ref yellowCount, ref redCount);
        }

        return grayCount >= minPixels || yellowCount >= minPixels || redCount >= minPixels;
    }

    /// <summary>
    /// Verifies that clicking to place a base actually changed the screen around (X, Y)
    /// and did not leave a blocked placement diamond active.
    /// </summary>
    internal static bool DidPlacementOccur(ReadOnlySpan<byte> beforeBgra, ReadOnlySpan<byte> afterBgra)
    {
        if (beforeBgra.IsEmpty || afterBgra.IsEmpty || beforeBgra.Length != afterBgra.Length)
            return true;

        if (ContainsBlockedDiamond(afterBgra, minPixels: 350))
            return false;

        int nonZeroBefore = 0;
        int changedPixels = 0;

        for (int i = 0; i + 3 < beforeBgra.Length; i += 4)
        {
            byte b1 = beforeBgra[i], g1 = beforeBgra[i + 1], r1 = beforeBgra[i + 2];
            byte b2 = afterBgra[i], g2 = afterBgra[i + 1], r2 = afterBgra[i + 2];

            if ((r1 | g1 | b1) != 0) nonZeroBefore++;

            int diff = Math.Abs(r1 - r2) + Math.Abs(g1 - g2) + Math.Abs(b1 - b2);
            if (diff >= 45)
            {
                changedPixels++;
            }
        }

        if (nonZeroBefore == 0)
            return true;

        return changedPixels >= 60;
    }

    internal static GhostProbeResult ClassifyPatchPixels(ReadOnlySpan<byte> bgra, int width = PatchSize, int height = PatchSize)
    {
        int greenSquareCount = 0;
        int greenWireCount = 0;
        int greenGroundCount = 0;
        int riverCount = 0;
        int orangeSandCount = 0;
        int innerSandCount = 0;

        int grayCount = 0;
        int yellowCount = 0;
        int redCount = 0;
        int nonZeroPixels = 0;

        int halfW = width / 2;
        int halfH = height / 2;

        for (int y = 0; y < height; y++)
        {
            bool inY = y >= halfH - 14 && y < halfH + 14;
            int rowOffset = y * width * 4;

            for (int x = 0; x < width; x++)
            {
                int i = rowOffset + x * 4;
                if (i + 3 >= bgra.Length) break;

                byte b = bgra[i];
                byte g = bgra[i + 1];
                byte r = bgra[i + 2];

                if ((r | g | b) != 0) nonZeroPixels++;

                bool inner = inY && x >= halfW - 14 && x < halfW + 14;

                // 1. River / water
                if (g >= 135 && b >= 135 && r < 115 && g - b <= 18)
                {
                    riverCount++;
                    continue;
                }

                // 2. Blocked placement diamonds (Gray / Yellow / Salmon-Red)
                ClassifyBlockedPixel(r, g, b, ref grayCount, ref yellowCount, ref redCount);

                // 3. Valid green diamond / wireframe / buildable ground
                if (g >= 180 && g - r >= 30 && g - b >= 18 && r >= 105)
                {
                    greenSquareCount++;
                }
                else if (g >= 150 && g - r >= 22 && g - b >= 15)
                {
                    greenWireCount++;
                }
                else if (g >= 110 && g - r >= -2 && g - b >= 38)
                {
                    greenGroundCount++;
                }
                else if (r >= 100 && r - g >= 22 && r >= g * 1.24)
                {
                    orangeSandCount++;
                    if (inner) innerSandCount++;
                }
            }
        }

        if (nonZeroPixels == 0)
            return GhostProbeResult.Unknown;

        // 1. Explicit blocked indicators: Gray/Yellow/Red placement diamonds, river water, or unbuildable sand/road
        if (grayCount >= 120 || yellowCount >= 120 || redCount >= 120)
            return GhostProbeResult.Blocked;

        if (riverCount >= 220 && greenSquareCount < 250)
            return GhostProbeResult.Blocked;

        if (orangeSandCount >= 450 && greenSquareCount < 60 && greenWireCount < 35 && greenGroundCount < 180)
            return GhostProbeResult.Blocked;

        // 2. Explicit valid green indicators: mint-green diamond, green building wireframe, or clean green buildable ground
        int totalBrightGreen = greenSquareCount + greenWireCount;
        bool isValid =
            greenSquareCount >= 80 ||
            (totalBrightGreen >= 65 && orangeSandCount < 1000) ||
            ((greenGroundCount + greenWireCount) >= 380 && innerSandCount < 35);

        if (isValid)
            return GhostProbeResult.Valid;

        // 3. Ambiguous (e.g. dark shadow / tooltip): let caller try placing and verify post-click
        return GhostProbeResult.Unknown;
    }

    private static void ClassifyBlockedPixel(byte r, byte g, byte b, ref int grayCount, ref int yellowCount, ref int redCount)
    {
        int max = Math.Max(r, Math.Max(g, b));
        int min = Math.Min(r, Math.Min(g, b));

        // Gray diamond (~187, 187, 191)
        if (r >= 172 && r <= 206 && g >= 172 && g <= 206 && b >= 174 && b <= 210 && (max - min) <= 12)
        {
            grayCount++;
        }
        // Yellow obstacle diamond (~221, 204, 114)
        else if (r >= 195 && g >= 180 && b >= 85 && b <= 145 && Math.Abs(r - g) <= 30 && (r - b) >= 75 && (g - b) >= 60)
        {
            yellowCount++;
        }
        // Salmon-red enemy base diamond (~224, 135, 117) or darker red
        else if ((r >= 195 && g >= 95 && g <= 165 && b >= 85 && b <= 155 && (r - g) >= 60 && (r - b) >= 70 && Math.Abs(g - b) <= 35) ||
                 (r >= 130 && (r - g) >= 60 && (r - b) >= 60 && r > g * 1.75))
        {
            redCount++;
        }
    }

    private static byte[]? CaptureScreenPatchBgra(int x, int y, int width, int height)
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
            if (!WinApi.BitBlt(memDc, 0, 0, width, height, screenDc, x, y, WinApi.SRCCOPY | WinApi.CAPTUREBLT))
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
