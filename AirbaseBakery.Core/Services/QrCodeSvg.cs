using System.Text;

namespace AirbaseBakery.Core.Services;

/// <summary>
/// Pure C# QR Code generator (Byte mode, ECC Level L, Versions 1–6) returning an inline SVG.
/// Zero external packages or CDN calls; uses currentColor so it respects the active theme.
/// </summary>
public static class QrCodeSvg
{
    // (Version, TotalDataCodewords, EcCodewordsPerBlock, AlignmentCenters)
    private static readonly (int DataBytes, int EcBytes, int[] Align)[] VersionSpecs =
    [
        (19, 7, []),           // V1: 21x21
        (34, 10, [6, 18]),     // V2: 25x25
        (55, 15, [6, 22]),     // V3: 29x29
        (80, 20, [6, 26]),     // V4: 33x33
        (108, 26, [6, 30]),    // V5: 37x37
        (136, 18, [6, 34])     // V6: 41x41 (2 EC blocks of 18; handled below)
    ];

    private static readonly byte[] GfExp = new byte[512];
    private static readonly byte[] GfLog = new byte[256];

    static QrCodeSvg()
    {
        int x = 1;
        for (int i = 0; i < 255; i++)
        {
            GfExp[i] = (byte)x;
            GfLog[x] = (byte)i;
            x <<= 1;
            if ((x & 0x100) != 0)
            {
                x ^= 0x11d;
            }
        }

        for (int i = 255; i < 512; i++)
        {
            GfExp[i] = GfExp[i - 255];
        }
    }

    public static string Render(string payload, int quietZone = 2, string? ariaLabel = null)
    {
        byte[] data = Encoding.UTF8.GetBytes(payload ?? string.Empty);
        bool[,] modules = Encode(data);
        int n = modules.GetLength(0);
        int total = n + quietZone * 2;

        var path = new StringBuilder(n * n * 4);
        for (int y = 0; y < n; y++)
        {
            int runStart = -1;
            for (int x = 0; x <= n; x++)
            {
                bool dark = x < n && modules[y, x];
                if (dark && runStart < 0)
                {
                    runStart = x;
                }
                else if (!dark && runStart >= 0)
                {
                    path.Append('M').Append(runStart + quietZone).Append(',').Append(y + quietZone)
                        .Append('h').Append(x - runStart).Append("v1h-").Append(x - runStart).Append('z');
                    runStart = -1;
                }
            }
        }

        string label = string.IsNullOrWhiteSpace(ariaLabel)
            ? "Order confirmation QR code"
            : System.Net.WebUtility.HtmlEncode(ariaLabel);
        return $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {total} {total}\" role=\"img\" aria-label=\"{label}\" shape-rendering=\"crispEdges\"><rect width=\"{total}\" height=\"{total}\" fill=\"var(--color-surface, #F5F3EE)\"/><path d=\"{path}\" fill=\"currentColor\"/></svg>";
    }

    public static bool[,] Encode(byte[] data)
    {
        int version = 0;
        for (int v = 1; v <= 6; v++)
        {
            int capacity = VersionSpecs[v - 1].DataBytes - 2; // 4-bit mode + 8-bit length + up to 4-bit terminator
            if (data.Length <= capacity)
            {
                version = v;
                break;
            }
        }

        if (version == 0)
        {
            throw new ArgumentException($"QR payload too long ({data.Length} bytes; max 134 bytes for V6-L).", nameof(data));
        }

        var spec = VersionSpecs[version - 1];
        byte[] codewords = BuildCodewords(version, data, spec.DataBytes, spec.EcBytes);
        int size = 17 + version * 4;

        bool[,] best = null!;
        int bestPenalty = int.MaxValue;
        for (int mask = 0; mask < 8; mask++)
        {
            bool[,] grid = new bool[size, size];
            bool[,] isFunc = new bool[size, size];
            DrawFunctionPatterns(grid, isFunc, version, size, spec.Align);
            DrawCodewords(grid, isFunc, codewords, size);
            ApplyMask(grid, isFunc, mask, size);
            DrawFormatBits(grid, mask, size);
            int penalty = ComputePenalty(grid, size);
            if (penalty < bestPenalty)
            {
                bestPenalty = penalty;
                best = grid;
            }
        }

        return best;
    }

    private static byte[] BuildCodewords(int version, byte[] data, int dataBytes, int ecBytesPerBlock)
    {
        var bits = new List<bool>(dataBytes * 8);
        AppendBits(bits, 0b0100, 4); // Byte mode
        AppendBits(bits, data.Length, 8); // Versions 1–9 use 8-bit length
        foreach (byte b in data)
        {
            AppendBits(bits, b, 8);
        }

        int totalDataBits = dataBytes * 8;
        AppendBits(bits, 0, Math.Min(4, totalDataBits - bits.Count));
        while (bits.Count % 8 != 0)
        {
            bits.Add(false);
        }

        var dataCw = new byte[dataBytes];
        for (int i = 0; i < bits.Count; i++)
        {
            if (bits[i])
            {
                dataCw[i >> 3] |= (byte)(1 << (7 - (i & 7)));
            }
        }

        byte[] pad = [0xEC, 0x11];
        int padIdx = 0;
        for (int i = bits.Count / 8; i < dataBytes; i++)
        {
            dataCw[i] = pad[padIdx++ & 1];
        }

        // V1-V5 use 1 block for ECC-L; V6 uses 2 equal blocks of 68 data + 18 EC bytes.
        int blocks = version == 6 ? 2 : 1;
        int blockLen = dataBytes / blocks;
        byte[][] dBlocks = new byte[blocks][];
        byte[][] eBlocks = new byte[blocks][];
        byte[] gen = ReedSolomonGenerator(ecBytesPerBlock);

        for (int b = 0; b < blocks; b++)
        {
            dBlocks[b] = new byte[blockLen];
            Array.Copy(dataCw, b * blockLen, dBlocks[b], 0, blockLen);
            eBlocks[b] = ReedSolomonRemainder(dBlocks[b], gen);
        }

        var result = new byte[dataBytes + blocks * ecBytesPerBlock];
        int pos = 0;
        for (int i = 0; i < blockLen; i++)
        {
            for (int b = 0; b < blocks; b++)
            {
                result[pos++] = dBlocks[b][i];
            }
        }

        for (int i = 0; i < ecBytesPerBlock; i++)
        {
            for (int b = 0; b < blocks; b++)
            {
                result[pos++] = eBlocks[b][i];
            }
        }

        return result;
    }

    private static void AppendBits(List<bool> bits, int value, int count)
    {
        for (int i = count - 1; i >= 0; i--)
        {
            bits.Add(((value >> i) & 1) != 0);
        }
    }

    private static byte GfMul(byte a, byte b) =>
        (a == 0 || b == 0) ? (byte)0 : GfExp[GfLog[a] + GfLog[b]];

    private static byte[] ReedSolomonGenerator(int degree)
    {
        byte[] poly = [1];
        for (int i = 0; i < degree; i++)
        {
            var next = new byte[poly.Length + 1];
            byte factor = GfExp[i];
            for (int j = 0; j < poly.Length; j++)
            {
                next[j] ^= poly[j];
                next[j + 1] ^= GfMul(poly[j], factor);
            }

            poly = next;
        }

        return poly;
    }

    private static byte[] ReedSolomonRemainder(byte[] data, byte[] gen)
    {
        int ecLen = gen.Length - 1;
        var rem = new byte[ecLen];
        foreach (byte b in data)
        {
            byte factor = (byte)(b ^ rem[0]);
            Array.Copy(rem, 1, rem, 0, ecLen - 1);
            rem[ecLen - 1] = 0;
            for (int i = 0; i < ecLen; i++)
            {
                rem[i] ^= GfMul(gen[i + 1], factor);
            }
        }

        return rem;
    }

    private static void SetFunc(bool[,] grid, bool[,] isFunc, int x, int y, bool dark)
    {
        grid[y, x] = dark;
        isFunc[y, x] = true;
    }

    private static void DrawFunctionPatterns(bool[,] grid, bool[,] isFunc, int version, int size, int[] align)
    {
        // Timing patterns
        for (int i = 0; i < size; i++)
        {
            SetFunc(grid, isFunc, 6, i, i % 2 == 0);
            SetFunc(grid, isFunc, i, 6, i % 2 == 0);
        }

        // Finder patterns
        DrawFinder(grid, isFunc, 3, 3, size);
        DrawFinder(grid, isFunc, size - 4, 3, size);
        DrawFinder(grid, isFunc, 3, size - 4, size);

        // Alignment patterns
        for (int i = 0; i < align.Length; i++)
        {
            for (int j = 0; j < align.Length; j++)
            {
                bool isFinderCorner = (i == 0 && j == 0) ||
                                      (i == 0 && j == align.Length - 1) ||
                                      (i == align.Length - 1 && j == 0);
                if (!isFinderCorner)
                {
                    DrawAlignment(grid, isFunc, align[i], align[j]);
                }
            }
        }

        // Reserve format info strips
        for (int i = 0; i <= 5; i++) SetFunc(grid, isFunc, 8, i, false);
        SetFunc(grid, isFunc, 8, 7, false);
        SetFunc(grid, isFunc, 8, 8, false);
        SetFunc(grid, isFunc, 7, 8, false);
        for (int i = 9; i < 15; i++) SetFunc(grid, isFunc, 14 - i, 8, false);
        for (int i = 0; i < 8; i++) SetFunc(grid, isFunc, size - 1 - i, 8, false);
        for (int i = 8; i < 15; i++) SetFunc(grid, isFunc, 8, size - 15 + i, false);
        SetFunc(grid, isFunc, 8, size - 8, true); // Dark module

        _ = version;
    }

    private static void DrawFinder(bool[,] grid, bool[,] isFunc, int cx, int cy, int size)
    {
        for (int dy = -4; dy <= 4; dy++)
        {
            for (int dx = -4; dx <= 4; dx++)
            {
                int x = cx + dx;
                int y = cy + dy;
                if (x < 0 || x >= size || y < 0 || y >= size) continue;
                int dist = Math.Max(Math.Abs(dx), Math.Abs(dy));
                bool dark = dist is 0 or 1 or 3;
                SetFunc(grid, isFunc, x, y, dark);
            }
        }
    }

    private static void DrawAlignment(bool[,] grid, bool[,] isFunc, int cx, int cy)
    {
        for (int dy = -2; dy <= 2; dy++)
        {
            for (int dx = -2; dx <= 2; dx++)
            {
                int dist = Math.Max(Math.Abs(dx), Math.Abs(dy));
                SetFunc(grid, isFunc, cx + dx, cy + dy, dist != 1);
            }
        }
    }

    private static void DrawCodewords(bool[,] grid, bool[,] isFunc, byte[] data, int size)
    {
        int bitIndex = 0;
        int totalBits = data.Length * 8;
        for (int right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (int vert = 0; vert < size; vert++)
            {
                for (int j = 0; j < 2; j++)
                {
                    int x = right - j;
                    bool upward = ((right + 1) & 2) == 0;
                    int y = upward ? size - 1 - vert : vert;
                    if (!isFunc[y, x] && bitIndex < totalBits)
                    {
                        grid[y, x] = ((data[bitIndex >> 3] >> (7 - (bitIndex & 7))) & 1) != 0;
                        bitIndex++;
                    }
                }
            }
        }
    }

    private static void ApplyMask(bool[,] grid, bool[,] isFunc, int mask, int size)
    {
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                if (isFunc[y, x]) continue;
                bool invert = mask switch
                {
                    0 => (x + y) % 2 == 0,
                    1 => y % 2 == 0,
                    2 => x % 3 == 0,
                    3 => (x + y) % 3 == 0,
                    4 => (x / 3 + y / 2) % 2 == 0,
                    5 => (x * y) % 2 + (x * y) % 3 == 0,
                    6 => ((x * y) % 2 + (x * y) % 3) % 2 == 0,
                    7 => ((x + y) % 2 + (x * y) % 3) % 2 == 0,
                    _ => false
                };
                if (invert)
                {
                    grid[y, x] = !grid[y, x];
                }
            }
        }
    }

    private static void DrawFormatBits(bool[,] grid, int mask, int size)
    {
        // ECC Level L = 0b01
        int data = (0b01 << 3) | mask;
        int rem = data;
        for (int i = 0; i < 10; i++)
        {
            rem = (rem << 1) ^ (((rem >> 9) & 1) * 0x537);
        }

        int bits = ((data << 10) | rem) ^ 0x5412;

        for (int i = 0; i <= 5; i++) grid[i, 8] = Bit(bits, i);
        grid[7, 8] = Bit(bits, 6);
        grid[8, 8] = Bit(bits, 7);
        grid[8, 7] = Bit(bits, 8);
        for (int i = 9; i < 15; i++) grid[8, 14 - i] = Bit(bits, i);

        for (int i = 0; i < 8; i++) grid[8, size - 1 - i] = Bit(bits, i);
        for (int i = 8; i < 15; i++) grid[size - 15 + i, 8] = Bit(bits, i);
    }

    private static bool Bit(int value, int index) => ((value >> index) & 1) != 0;

    private static int ComputePenalty(bool[,] grid, int size)
    {
        int penalty = 0;
        for (int y = 0; y < size; y++)
        {
            int run = 1;
            for (int x = 1; x < size; x++)
            {
                if (grid[y, x] == grid[y, x - 1]) run++;
                else { if (run >= 5) penalty += 3 + (run - 5); run = 1; }
            }
            if (run >= 5) penalty += 3 + (run - 5);
        }

        for (int x = 0; x < size; x++)
        {
            int run = 1;
            for (int y = 1; y < size; y++)
            {
                if (grid[y, x] == grid[y - 1, x]) run++;
                else { if (run >= 5) penalty += 3 + (run - 5); run = 1; }
            }
            if (run >= 5) penalty += 3 + (run - 5);
        }

        for (int y = 0; y < size - 1; y++)
        {
            for (int x = 0; x < size - 1; x++)
            {
                bool c = grid[y, x];
                if (c == grid[y, x + 1] && c == grid[y + 1, x] && c == grid[y + 1, x + 1])
                {
                    penalty += 3;
                }
            }
        }

        return penalty;
    }
}
