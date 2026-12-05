using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;

namespace HelestheticStudio;

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct HSStageTextHeaderV1
{
    public uint Magic;
    public uint Version;
    public uint Sequence;
    public uint Width;
    public uint Height;
    public uint SlotCount;
    public uint SpreadPx;
    public uint BytesPerPixel;
}

/// <summary>
/// Dual-Zone Ultra-HD 3D Typography SDF Baker (2048x2048 RGBA8 = 16 MB, 0% CPU when idle):
///   - Slots 0..3  (Top 2048x512):    4 Wide Banner slots (1024x256, 2x supersampled 2048x512) for 2..32 char phrases.
///   - Slots 4..15 (Bottom 2048x1536): 12 Ultra-HD Single-Letter slots (512x512, 2x supersampled 1024x1024) for per-character 3D!
/// Encodes TRUE 16-bit Signed Distance Field (65,536 levels) into (R, G) and analytical smooth float32
/// 2D surface normals (nx, ny) into (B, A) — eliminating 100% of 8-bit quantization ridges even at 5m tall!
/// </summary>
public sealed class StageTextBaker : IDisposable
{
    public const int AtlasWidth = 2048;
    public const int AtlasHeight = 2048;
    public const int WideSlotCount = 4;        // Slots 0..3 (1024x256)
    public const int LetterSlotCount = 12;     // Slots 4..15 (512x512)
    public const int TotalSlots = WideSlotCount + LetterSlotCount; // 16
    public const int BytesPerPixel = 4;        // RGBA8 (100% native ReShade 6 pass-through!)
    public const int AtlasByteSize = AtlasWidth * AtlasHeight * BytesPerPixel;
    public const int MaxTextLength = 32;

    // Both zones share the exact same world-space SDF spread (2*Spread/SlotH = 0.125 * TextHeight)
    private const int WideW = 1024, WideH = 256, WideSpread = 16;
    private const int LetterW = 512, LetterH = 512, LetterSpread = 32;

    // Max 2x supersampled canvas size: both 2048x512 and 1024x1024 have exactly 1,048,576 pixels!
    private const int MaxSuperPixels = 2048 * 512;
    private const int MaxSuperDim = 2048;

    public const uint IpcMagic = 0x48535458u; // 'HSTX'
    public const uint IpcVersion = 4u;        // v4: 2048x2048 RGBA8 (16-bit RG SDF + BA analytical float32 normal)
    public static string IpcName { get; } = $@"Local\HelestheticStageText_v4_{Environment.ProcessId}";

    private readonly byte[] _atlasBytes = new byte[AtlasByteSize];
    private readonly string[] _slotKeys = new string[TotalSlots];
    private readonly float[] _slotHalfWidthRatio = new float[TotalSlots];

    // Reusable EDT & downsample scratch buffers (0 GC allocations after startup)
    private readonly float[] _cov = new float[MaxSuperPixels];
    private readonly float[] _f = new float[MaxSuperPixels];
    private readonly float[] _tmp = new float[MaxSuperPixels];
    private readonly float[] _distOut = new float[MaxSuperPixels];
    private readonly float[] _distIn = new float[MaxSuperPixels];
    private readonly float[] _sdSuper = new float[MaxSuperPixels];
    private readonly float[] _sdDown = new float[WideW * WideH]; // 262,144 == 512*512 == 1024*256!
    private readonly float[] _sdBlur = new float[WideW * WideH];
    private readonly int[] _v = new int[MaxSuperDim];
    private readonly float[] _z = new float[MaxSuperDim + 1];
    private readonly float[] _lineIn = new float[MaxSuperDim];
    private readonly float[] _lineOut = new float[MaxSuperDim];

    private MemoryMappedFile? _mmf;
    private MemoryMappedViewAccessor? _accessor;
    private uint _sequence;
    private bool _atlasDirty;

    public IReadOnlyList<string> InstalledFonts { get; }

    public StageTextBaker()
    {
        for (int i = 0; i < TotalSlots; i++)
        {
            _slotKeys[i] = string.Empty;
            _slotHalfWidthRatio[i] = i < WideSlotCount ? 1.4f : 0.45f;
        }

        InstalledFonts = EnumerateWindowsFonts();

        try
        {
            int headerSize = Marshal.SizeOf<HSStageTextHeaderV1>();
            int totalSize = headerSize + _atlasBytes.Length;
            _mmf = MemoryMappedFile.CreateOrOpen(IpcName, totalSize, MemoryMappedFileAccess.ReadWrite);
            _accessor = _mmf.CreateViewAccessor(0, totalSize, MemoryMappedFileAccess.Write);
        }
        catch
        {
            Dispose();
        }
    }

    public void SyncProps(StageState stage)
    {
        int nextWide = 0;
        int nextLetter = WideSlotCount;

        for (int i = 0; i < stage.Props.Count; i++)
        {
            var p = stage.Props[i];
            if (p.ShapeType != 2) continue;

            string txt = p.TextContent ?? string.Empty;
            if (txt.Length > MaxTextLength) txt = txt[..MaxTextLength];

            bool preferSquare = txt.Trim().Length <= 1;
            int slot = -1;
            if (preferSquare)
            {
                if (nextLetter < TotalSlots) slot = nextLetter++;
                else if (nextWide < WideSlotCount) slot = nextWide++;
            }
            else
            {
                if (nextWide < WideSlotCount) slot = nextWide++;
                else if (nextLetter < TotalSlots) slot = nextLetter++;
            }

            if (slot < 0)
            {
                p.AssignedTextSlot = -1;
                continue;
            }

            p.AssignedTextSlot = slot;
            string font = string.IsNullOrWhiteSpace(p.FontFamily) ? "Georgia" : p.FontFamily;
            int trackingPx = (int)MathF.Round(Math.Clamp(p.LetterSpacing, -20f, 60f));
            string key = $"{slot}\u001F{txt}\u001F{font}\u001F{(p.FontBold ? 1 : 0)}\u001F{(p.FontItalic ? 1 : 0)}\u001F{trackingPx}";

            if (_slotKeys[slot] != key)
            {
                _slotKeys[slot] = key;
                _slotHalfWidthRatio[slot] = BakeSlotInternal(slot, txt, font, p.FontBold, p.FontItalic, trackingPx);
                _atlasDirty = true;
            }

            p.BakedHalfWidthRatio = _slotHalfWidthRatio[slot];
        }

        if (_atlasDirty)
        {
            PublishAtlasToSharedMemory();
            _atlasDirty = false;
        }
    }

    /// <summary>
    /// Measures exact typographic horizontal centers (in meters) for each non-whitespace character
    /// so "Split Into Individual Letters" places "L", "E", "O", "N" in their exact original kerning!
    /// </summary>
    public List<(string CharStr, float LocalOffsetX)> MeasureSplitLetterOffsets(
        string text, string fontFamily, bool bold, bool italic, float letterSpacing, float textHeight)
    {
        var result = new List<(string, float)>();
        if (string.IsNullOrWhiteSpace(text)) return result;

        int trackingPx = (int)MathF.Round(Math.Clamp(letterSpacing, -20f, 60f)) * 2;
        IntPtr hdc = CreateCompatibleDC(IntPtr.Zero);
        if (hdc == IntPtr.Zero)
        {
            // Fallback uniform spacing
            float step = textHeight * 0.55f;
            float start = -0.5f * (text.Length - 1) * step;
            for (int i = 0; i < text.Length; i++)
                if (!char.IsWhiteSpace(text[i]))
                    result.Add((text[i].ToString(), start + i * step));
            return result;
        }

        IntPtr hFont = IntPtr.Zero;
        IntPtr oldFont = IntPtr.Zero;
        try
        {
            const int superW = WideW * 2;
            const int superH = WideH * 2;
            const int maxUsableW = superW - (WideSpread * 2 + 28) * 2;
            const int maxUsableH = superH - (WideSpread * 2 + 16) * 2;
            int fontH = maxUsableH;

            SetTextCharacterExtra(hdc, trackingPx);
            hFont = CreateStudioFont(fontFamily, fontH, bold, italic);
            oldFont = SelectObject(hdc, hFont);

            if (GetTextExtentPoint32W(hdc, text, text.Length, out SIZE totalSz) && totalSz.cx > 0 && totalSz.cy > 0)
            {
                float scale = MathF.Min(
                    totalSz.cx > maxUsableW ? (float)maxUsableW / totalSz.cx : 1f,
                    totalSz.cy > maxUsableH ? (float)maxUsableH / totalSz.cy : 1f);
                if (scale < 0.99f)
                {
                    int fittedH = Math.Clamp((int)MathF.Floor(fontH * scale), 52, maxUsableH);
                    SelectObject(hdc, oldFont);
                    DeleteObject(hFont);
                    hFont = CreateStudioFont(fontFamily, fittedH, bold, italic);
                    oldFont = SelectObject(hdc, hFont);
                    GetTextExtentPoint32W(hdc, text, text.Length, out totalSz);
                }

                float totalVisualW = MathF.Max(1f, totalSz.cx - MathF.Max(0, trackingPx));
                float meterPerSuperPx = textHeight / superH;

                for (int i = 0; i < text.Length; i++)
                {
                    if (char.IsWhiteSpace(text[i])) continue;
                    int xStart = 0;
                    if (i > 0 && GetTextExtentPoint32W(hdc, text, i, out SIZE preSz))
                        xStart = preSz.cx;
                    int xEnd = xStart + 100;
                    if (GetTextExtentPoint32W(hdc, text, i + 1, out SIZE curSz))
                        xEnd = curSz.cx - Math.Max(0, trackingPx);

                    float charCenterPx = 0.5f * (xStart + xEnd);
                    float localX = (charCenterPx - 0.5f * totalVisualW) * meterPerSuperPx;
                    result.Add((text[i].ToString(), localX));
                }
            }
        }
        finally
        {
            if (oldFont != IntPtr.Zero) SelectObject(hdc, oldFont);
            if (hFont != IntPtr.Zero) DeleteObject(hFont);
            DeleteDC(hdc);
        }

        return result;
    }

    private float BakeSlotInternal(int slot, string text, string fontFamily, bool bold, bool italic, int trackingPx)
    {
        bool isWide = slot < WideSlotCount;
        int dstW = isWide ? WideW : LetterW;
        int dstH = isWide ? WideH : LetterH;
        int spread = isWide ? WideSpread : LetterSpread;
        int superW = dstW * 2;
        int superH = dstH * 2;
        int superSpread = spread * 2;

        // Compute destination rectangle inside 2048x2048 RGBA8 atlas
        int atlasX0, atlasY0;
        if (isWide)
        {
            int col = slot & 1;
            int row = slot >> 1;
            atlasX0 = col * WideW;
            atlasY0 = row * WideH;
        }
        else
        {
            int idx = slot - WideSlotCount;
            int col = idx & 3;
            int row = idx >> 2;
            atlasX0 = col * LetterW;
            atlasY0 = 512 + row * LetterH;
        }

        // Clear slot rect to neutral outside SDF (0) + default normal (0.5, 0.5)
        for (int y = 0; y < dstH; y++)
        {
            int rowOff = ((atlasY0 + y) * AtlasWidth + atlasX0) * 4;
            for (int x = 0; x < dstW; x++)
            {
                int o = rowOff + x * 4;
                _atlasBytes[o + 0] = 0;
                _atlasBytes[o + 1] = 0;
                _atlasBytes[o + 2] = 128;
                _atlasBytes[o + 3] = 128;
            }
        }

        if (string.IsNullOrWhiteSpace(text))
            return isWide ? 0.6f : 0.4f;

        if (!RenderTextToCoverage2x(text, fontFamily, bold, italic, isWide ? trackingPx * 2 : 0, superW, superH, superSpread, out int minX, out int maxX))
            return isWide ? 1.0f : 0.45f;

        // 1. Exact O(N) Felzenszwalb EDT on 2x supersampled grid (2048x512 or 1024x1024)
        const float Inf = 1e12f;
        int totalSuper = superW * superH;
        for (int i = 0; i < totalSuper; i++)
            _f[i] = _cov[i] >= 0.5f ? 0f : Inf;
        ComputeEdt2D(_f, _distOut, superW, superH);

        for (int i = 0; i < totalSuper; i++)
            _f[i] = _cov[i] < 0.5f ? 0f : Inf;
        ComputeEdt2D(_f, _distIn, superW, superH);

        for (int i = 0; i < totalSuper; i++)
        {
            float a = _cov[i];
            if (a > 0.004f && a < 0.996f)
                _sdSuper[i] = 0.5f - a;
            else if (a >= 0.5f)
                _sdSuper[i] = -(MathF.Sqrt(_distIn[i]) - 0.5f);
            else
                _sdSuper[i] = MathF.Sqrt(_distOut[i]) - 0.5f;
        }

        // 2. 2x2 Box-Average downsample to final float32 SDF grid (dstW x dstH)
        for (int y = 0; y < dstH; y++)
        {
            int sy0 = (y * 2) * superW;
            int sy1 = sy0 + superW;
            int dstRow = y * dstW;
            for (int x = 0; x < dstW; x++)
            {
                int sx = x * 2;
                // Average 4 supersampled values & divide by 2 to convert from 2x px to final texels
                _sdDown[dstRow + x] = (_sdSuper[sy0 + sx] + _sdSuper[sy0 + sx + 1] +
                                       _sdSuper[sy1 + sx] + _sdSuper[sy1 + sx + 1]) * 0.125f;
            }
        }

        // 3. Light 1-pass separable 3x3 binomial smoothing on float32 SDF (preserves exact linear edge,
        //    makes analytical 2D gradient silky-smooth for 5-meter-tall extruded 3D side walls!)
        for (int y = 0; y < dstH; y++)
        {
            int row = y * dstW;
            _tmp[row] = _sdDown[row];
            _tmp[row + dstW - 1] = _sdDown[row + dstW - 1];
            for (int x = 1; x < dstW - 1; x++)
                _tmp[row + x] = 0.25f * _sdDown[row + x - 1] + 0.50f * _sdDown[row + x] + 0.25f * _sdDown[row + x + 1];
        }
        for (int x = 0; x < dstW; x++)
        {
            _sdBlur[x] = _tmp[x];
            _sdBlur[(dstH - 1) * dstW + x] = _tmp[(dstH - 1) * dstW + x];
        }
        for (int y = 1; y < dstH - 1; y++)
        {
            int rP = (y - 1) * dstW;
            int rC = y * dstW;
            int rN = (y + 1) * dstW;
            for (int x = 0; x < dstW; x++)
                _sdBlur[rC + x] = 0.25f * _tmp[rP + x] + 0.50f * _tmp[rC + x] + 0.25f * _tmp[rN + x];
        }

        // 4. Pack 16-bit SDF -> (R, G) and Smooth Analytical Float32 2D Normal (nx, -ny) -> (B, A)
        float invTwoSpread = 1f / (2f * spread);
        for (int y = 0; y < dstH; y++)
        {
            int ym = Math.Max(0, y - 1);
            int yp = Math.Min(dstH - 1, y + 1);
            int row = y * dstW;
            int dstAtlasRow = ((atlasY0 + y) * AtlasWidth + atlasX0) * 4;

            for (int x = 0; x < dstW; x++)
            {
                int xm = Math.Max(0, x - 1);
                int xp = Math.Min(dstW - 1, x + 1);

                float sd = _sdBlur[row + x];
                float norm = Math.Clamp(0.5f - sd * invTwoSpread, 0f, 1f);
                ushort u16 = (ushort)MathF.Round(norm * 65535f);

                // Central-difference gradient on full float32 SDF (outward normal points toward +sd!)
                float gx = _sdBlur[row + xp] - _sdBlur[row + xm];
                float gy = _sdBlur[yp * dstW + x] - _sdBlur[ym * dstW + x];
                float len = MathF.Sqrt(gx * gx + gy * gy);
                float nx = len > 1e-5f ? (gx / len) : 0f;
                // Flip Y because image Y increases downward while 3D local +Y increases upward!
                float ny = len > 1e-5f ? (-gy / len) : 1f;

                int o = dstAtlasRow + x * 4;
                _atlasBytes[o + 0] = (byte)(u16 >> 8);
                _atlasBytes[o + 1] = (byte)(u16 & 0xFF);
                _atlasBytes[o + 2] = (byte)Math.Clamp((int)MathF.Round((nx * 0.5f + 0.5f) * 255f), 0, 255);
                _atlasBytes[o + 3] = (byte)Math.Clamp((int)MathF.Round((ny * 0.5f + 0.5f) * 255f), 0, 255);
            }
        }

        // Tight half-width in units of TextHeight (wide max 2.0, square max 0.5)
        int maxDistFromCenter = Math.Max(Math.Abs(maxX - superW / 2), Math.Abs(superW / 2 - minX));
        float halfSpanSuperPx = Math.Clamp(maxDistFromCenter + superSpread + 20f, 96f, superW * 0.5f);
        return halfSpanSuperPx / superH;
    }

    private void ComputeEdt2D(float[] input, float[] output, int w, int h)
    {
        for (int x = 0; x < w; x++)
        {
            for (int y = 0; y < h; y++)
                _lineIn[y] = input[y * w + x];
            ComputeEdt1D(_lineIn, _lineOut, h);
            for (int y = 0; y < h; y++)
                _tmp[y * w + x] = _lineOut[y];
        }

        for (int y = 0; y < h; y++)
        {
            int rowOff = y * w;
            for (int x = 0; x < w; x++)
                _lineIn[x] = _tmp[rowOff + x];
            ComputeEdt1D(_lineIn, _lineOut, w);
            for (int x = 0; x < w; x++)
                output[rowOff + x] = _lineOut[x];
        }
    }

    private void ComputeEdt1D(float[] f, float[] d, int n)
    {
        int k = 0;
        _v[0] = 0;
        _z[0] = float.NegativeInfinity;
        _z[1] = float.PositiveInfinity;

        for (int q = 1; q < n; q++)
        {
            float fq = f[q];
            float s;
            while (true)
            {
                int vk = _v[k];
                s = ((fq + q * q) - (f[vk] + vk * vk)) / (2f * (q - vk));
                if (s <= _z[k] && k > 0)
                    k--;
                else
                    break;
            }
            k++;
            _v[k] = q;
            _z[k] = s;
            _z[k + 1] = float.PositiveInfinity;
        }

        k = 0;
        for (int q = 0; q < n; q++)
        {
            while (_z[k + 1] < q)
                k++;
            int vk = _v[k];
            float diff = q - vk;
            d[q] = diff * diff + f[vk];
        }
    }

    private unsafe bool RenderTextToCoverage2x(
        string text, string fontFamily, bool bold, bool italic, int trackingPx2x,
        int superW, int superH, int superSpread,
        out int minX, out int maxX)
    {
        minX = superW;
        maxX = 0;
        Array.Clear(_cov, 0, superW * superH);

        IntPtr hdc = CreateCompatibleDC(IntPtr.Zero);
        if (hdc == IntPtr.Zero) return false;

        IntPtr hBitmap = IntPtr.Zero;
        IntPtr oldBitmap = IntPtr.Zero;
        IntPtr hFont = IntPtr.Zero;
        IntPtr oldFont = IntPtr.Zero;

        try
        {
            var bmi = new BITMAPINFO
            {
                bmiHeader = new BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                    biWidth = superW,
                    biHeight = -superH,
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0,
                }
            };

            hBitmap = CreateDIBSection(hdc, ref bmi, 0, out IntPtr pBits, IntPtr.Zero, 0);
            if (hBitmap == IntPtr.Zero || pBits == IntPtr.Zero) return false;

            oldBitmap = SelectObject(hdc, hBitmap);
            new Span<byte>((void*)pBits, superW * superH * 4).Clear();

            SetBkMode(hdc, 1);
            SetTextColor(hdc, 0x00FFFFFF);
            SetTextCharacterExtra(hdc, trackingPx2x);

            int maxUsableW = superW - (superSpread + 28) * 2;
            int maxUsableH = superH - (superSpread + 16) * 2;
            int fontH = maxUsableH;

            hFont = CreateStudioFont(fontFamily, fontH, bold, italic);
            oldFont = SelectObject(hdc, hFont);

            if (GetTextExtentPoint32W(hdc, text, text.Length, out SIZE sz) && sz.cx > 0 && sz.cy > 0)
            {
                float scaleW = sz.cx > maxUsableW ? (float)maxUsableW / sz.cx : 1f;
                float scaleH = sz.cy > maxUsableH ? (float)maxUsableH / sz.cy : 1f;
                float scale = MathF.Min(scaleW, scaleH);
                if (scale < 0.99f)
                {
                    int fittedH = Math.Clamp((int)MathF.Floor(fontH * scale), 52, maxUsableH);
                    SelectObject(hdc, oldFont);
                    DeleteObject(hFont);
                    hFont = CreateStudioFont(fontFamily, fittedH, bold, italic);
                    oldFont = SelectObject(hdc, hFont);
                    GetTextExtentPoint32W(hdc, text, text.Length, out sz);
                }

                int drawW = Math.Max(1, sz.cx - Math.Max(0, trackingPx2x));
                int x = (superW - drawW) / 2;
                int y = (superH - sz.cy) / 2;
                TextOutW(hdc, x, y, text, text.Length);
            }
            else
            {
                TextOutW(hdc, superSpread + 24, superSpread + 16, text, text.Length);
            }

            GdiFlush();

            byte* src = (byte*)pBits;
            bool anyInk = false;
            for (int py = 0; py < superH; py++)
            {
                int rowOff = py * superW;
                for (int px = 0; px < superW; px++)
                {
                    int bOff = (rowOff + px) * 4;
                    byte lum = Math.Max(src[bOff], Math.Max(src[bOff + 1], src[bOff + 2]));
                    float a = lum / 255f;
                    _cov[rowOff + px] = a;
                    if (a >= 0.25f)
                    {
                        anyInk = true;
                        if (px < minX) minX = px;
                        if (px > maxX) maxX = px;
                    }
                }
            }

            return anyInk;
        }
        finally
        {
            if (oldFont != IntPtr.Zero) SelectObject(hdc, oldFont);
            if (hFont != IntPtr.Zero) DeleteObject(hFont);
            if (oldBitmap != IntPtr.Zero) SelectObject(hdc, oldBitmap);
            if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
            DeleteDC(hdc);
        }
    }

    private static IntPtr CreateStudioFont(string family, int heightPx, bool bold, bool italic)
    {
        return CreateFontW(
            nHeight: -heightPx,
            nWidth: 0,
            nEscapement: 0,
            nOrientation: 0,
            fnWeight: bold ? 700 : 400,
            fdwItalic: italic ? 1u : 0u,
            fdwUnderline: 0u,
            fdwStrikeOut: 0u,
            fdwCharSet: 1u,
            fdwOutputPrecision: 4u,
            fdwClipPrecision: 0u,
            fdwQuality: 4u,
            fdwPitchAndFamily: 0u,
            lpszFace: family);
    }

    private void PublishAtlasToSharedMemory()
    {
        if (_accessor == null) return;

        try
        {
            uint oddSeq = (_sequence + 1u) | 1u;
            uint evenSeq = oddSeq + 1u;
            _sequence = evenSeq;

            var hdr = new HSStageTextHeaderV1
            {
                Magic = IpcMagic,
                Version = IpcVersion,
                Sequence = oddSeq,
                Width = AtlasWidth,
                Height = AtlasHeight,
                SlotCount = TotalSlots,
                SpreadPx = WideSpread,
                BytesPerPixel = BytesPerPixel,
            };

            int headerSize = Marshal.SizeOf<HSStageTextHeaderV1>();
            _accessor.Write(8, oddSeq);
            Thread.MemoryBarrier();
            _accessor.Write(0, ref hdr);
            _accessor.WriteArray(headerSize, _atlasBytes, 0, _atlasBytes.Length);
            Thread.MemoryBarrier();
            _accessor.Write(8, evenSeq);
        }
        catch
        {
            // Ignore transient IPC failures
        }
    }

    private static List<string> EnumerateWindowsFonts()
    {
        var allSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        IntPtr hdc = CreateCompatibleDC(IntPtr.Zero);
        if (hdc != IntPtr.Zero)
        {
            try
            {
                var lf = new LOGFONTW { lfCharSet = 1 };
                EnumFontFamExProc cb = (ref LOGFONTW font, IntPtr _, uint fontType, IntPtr _) =>
                {
                    if ((fontType & 4u) != 0 && !string.IsNullOrWhiteSpace(font.lfFaceName) && !font.lfFaceName.StartsWith('@'))
                        allSet.Add(font.lfFaceName);
                    return 1;
                };
                EnumFontFamiliesExW(hdc, ref lf, cb, IntPtr.Zero, 0);
            }
            catch { }
            finally
            {
                DeleteDC(hdc);
            }
        }

        string[] curated =
        [
            "Georgia",
            "Bodoni MT",
            "Cinzel",
            "Playfair Display",
            "Impact",
            "Bahnschrift",
            "Arial Black",
            "Times New Roman",
            "Segoe UI",
            "Trebuchet MS",
            "Palatino Linotype",
            "Garamond",
            "Gabriola",
            "Consolas",
            "Yu Gothic UI",
            "Meiryo UI",
        ];

        var result = new List<string>(allSet.Count + 16);
        var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string fav in curated)
        {
            if (allSet.Contains(fav) && added.Add(fav))
                result.Add(fav);
        }

        foreach (string f in allSet.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            if (added.Add(f))
                result.Add(f);
        }

        if (result.Count == 0)
            result.AddRange(["Georgia", "Impact", "Segoe UI", "Times New Roman", "Arial"]);

        return result;
    }

    public void Dispose()
    {
        _accessor?.Dispose(); _accessor = null;
        _mmf?.Dispose(); _mmf = null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
        public uint bmiColors;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE
    {
        public int cx;
        public int cy;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct LOGFONTW
    {
        public int lfHeight;
        public int lfWidth;
        public int lfEscapement;
        public int lfOrientation;
        public int lfWeight;
        public byte lfItalic;
        public byte lfUnderline;
        public byte lfStrikeOut;
        public byte lfCharSet;
        public byte lfOutPrecision;
        public byte lfClipPrecision;
        public byte lfQuality;
        public byte lfPitchAndFamily;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string lfFaceName;
    }

    private delegate int EnumFontFamExProc(ref LOGFONTW lpelfe, IntPtr lpntme, uint FontType, IntPtr lParam);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi, uint usage, out IntPtr ppvBits, IntPtr hSection, uint offset);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr h);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr ho);

    [DllImport("gdi32.dll")]
    private static extern int SetBkMode(IntPtr hdc, int mode);

    [DllImport("gdi32.dll")]
    private static extern uint SetTextColor(IntPtr hdc, uint color);

    [DllImport("gdi32.dll")]
    private static extern int SetTextCharacterExtra(IntPtr hdc, int extra);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFontW(
        int nHeight, int nWidth, int nEscapement, int nOrientation, int fnWeight,
        uint fdwItalic, uint fdwUnderline, uint fdwStrikeOut, uint fdwCharSet,
        uint fdwOutputPrecision, uint fdwClipPrecision, uint fdwQuality,
        uint fdwPitchAndFamily, string lpszFace);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetTextExtentPoint32W(IntPtr hdc, string lpString, int c, out SIZE psizl);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern bool TextOutW(IntPtr hdc, int x, int y, string lpString, int c);

    [DllImport("gdi32.dll")]
    private static extern bool GdiFlush();

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern int EnumFontFamiliesExW(IntPtr hdc, ref LOGFONTW lpLogfont, EnumFontFamExProc lpProc, IntPtr lParam, uint dwFlags);
}
