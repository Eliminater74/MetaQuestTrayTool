using System.Runtime.InteropServices;

namespace MetaQuestTrayTool.Overlay;

/// <summary>Opaque RGBA pixels for the existing OpenVR raw-texture path.</summary>
internal sealed class OverlaySurface(byte[] pixels, int width, int height)
{
    public void Fill(int x, int y, int w, int h, uint color)
    {
        var left = Math.Clamp(x, 0, width);
        var right = Math.Clamp(x + w, left, width);
        var bottom = Math.Min(y + h, height);
        var words = MemoryMarshal.Cast<byte, uint>(pixels);
        for (var row = Math.Max(y, 0); row < bottom; row++)
            words.Slice(row * width + left, right - left).Fill(color);
    }

    public void Text(int x, int y, string text, uint color, int scale = 2, int maxWidth = int.MaxValue)
    {
        var end = x + Math.Min(width - x, maxWidth);
        foreach (var ch in text)
        {
            if (x + 5 * scale > end)
                break;

            DrawGlyph(x, y, char.ToUpperInvariant(ch), color, scale);
            x += 6 * scale;
        }
    }

    private void DrawGlyph(int x, int y, char ch, uint color, int scale)
    {
        if (!Glyphs.TryGetValue(ch, out var rows))
        {
            rows = Glyphs['?'];
        }

        for (var row = 0; row < rows.Length; row++)
        {
            var bits = rows[row];
            for (var col = 0; col < 5; col++)
            {
                if ((bits & (1 << (4 - col))) == 0)
                {
                    continue;
                }

                Fill(x + col * scale, y + row * scale, scale, scale, color);
            }
        }
    }

    private static readonly Dictionary<char, byte[]> Glyphs = Build();

    private static Dictionary<char, byte[]> Build()
    {
        var map = new Dictionary<char, byte[]>();
        void Add(char ch, string rows) => map[ch] = rows.Split('/').Select(row => Convert.ToByte(row, 2)).ToArray();
        Add(' ', "00000/00000/00000/00000/00000/00000/00000");
        Add('0', "01110/10001/10011/10101/11001/10001/01110");
        Add('1', "00100/01100/00100/00100/00100/00100/01110");
        Add('2', "01110/10001/00001/00010/00100/01000/11111");
        Add('3', "11110/00001/00001/01110/00001/00001/11110");
        Add('4', "00010/00110/01010/10010/11111/00010/00010");
        Add('5', "11111/10000/11110/00001/00001/10001/01110");
        Add('6', "00110/01000/10000/11110/10001/10001/01110");
        Add('7', "11111/00001/00010/00100/01000/01000/01000");
        Add('8', "01110/10001/10001/01110/10001/10001/01110");
        Add('9', "01110/10001/10001/01111/00001/00010/01100");
        Add('A', "01110/10001/10001/11111/10001/10001/10001");
        Add('B', "11110/10001/10001/11110/10001/10001/11110");
        Add('C', "01110/10001/10000/10000/10000/10001/01110");
        Add('D', "11110/10001/10001/10001/10001/10001/11110");
        Add('E', "11111/10000/10000/11110/10000/10000/11111");
        Add('F', "11111/10000/10000/11110/10000/10000/10000");
        Add('G', "01110/10001/10000/10111/10001/10001/01111");
        Add('H', "10001/10001/10001/11111/10001/10001/10001");
        Add('I', "01110/00100/00100/00100/00100/00100/01110");
        Add('J', "00111/00010/00010/00010/10010/10010/01100");
        Add('K', "10001/10010/10100/11000/10100/10010/10001");
        Add('L', "10000/10000/10000/10000/10000/10000/11111");
        Add('M', "10001/11011/10101/10101/10001/10001/10001");
        Add('N', "10001/11001/10101/10011/10001/10001/10001");
        Add('O', "01110/10001/10001/10001/10001/10001/01110");
        Add('P', "11110/10001/10001/11110/10000/10000/10000");
        Add('Q', "01110/10001/10001/10001/10101/10010/01101");
        Add('R', "11110/10001/10001/11110/10100/10010/10001");
        Add('S', "01111/10000/10000/01110/00001/00001/11110");
        Add('T', "11111/00100/00100/00100/00100/00100/00100");
        Add('U', "10001/10001/10001/10001/10001/10001/01110");
        Add('V', "10001/10001/10001/10001/10001/01010/00100");
        Add('W', "10001/10001/10001/10101/10101/10101/01010");
        Add('X', "10001/10001/01010/00100/01010/10001/10001");
        Add('Y', "10001/10001/01010/00100/00100/00100/00100");
        Add('Z', "11111/00001/00010/00100/01000/10000/11111");
        Add('%', "11001/11010/00010/00100/01000/01011/10011");
        Add('.', "00000/00000/00000/00000/00000/01100/01100");
        Add(':', "00000/01100/01100/00000/01100/01100/00000");
        Add('-', "00000/00000/00000/11111/00000/00000/00000");
        Add('/', "00001/00010/00010/00100/01000/01000/10000");
        Add('+', "00000/00100/00100/11111/00100/00100/00000");
        Add('(', "00010/00100/01000/01000/01000/00100/00010");
        Add(')', "01000/00100/00010/00010/00010/00100/01000");
        Add('_', "00000/00000/00000/00000/00000/00000/11111");
        Add('?', "01110/10001/00001/00010/00100/00000/00100");
        Add('>', "10000/01000/00100/00010/00100/01000/10000");
        return map;
    }
}
