namespace JolieMiroir;

// Superpose des images de maquillage du jeu. Ces images n'ont qu'une intensité, la couleur vient de l'apparence.
public static class PaintImage
{
    public const int Side = 512;
    private const int Head = 80, OneTone = 0x6120, Colours = 0x3420;

    // files : images à superposer. frame : une image du jeu de 512 de côté, dont l'en-tête est repris tel quel.
    public static byte[] Blend(IEnumerable<byte[]> files, byte[] frame)
    {
        if (BitConverter.ToInt32(frame, 4) != OneTone || BitConverter.ToUInt16(frame, 8) != Side || BitConverter.ToUInt16(frame, 10) != Side) throw new InvalidDataException("Image de départ inattendue");
        var all = new byte[Side * Side];
        foreach (var file in files)
        {
            var (one, width, height) = Read(file);
            for (var y = 0; y < Side; y++)
            for (var x = 0; x < Side; x++)
            {
                // Les images de 256 sont agrandies en douceur.
                var (fx, fy) = (MathF.Max(0, (x + 0.5f) * width / Side - 0.5f), MathF.Max(0, (y + 0.5f) * height / Side - 0.5f));
                var (x0, y0) = ((int)fx, (int)fy);
                var (x1, y1) = (Math.Min(x0 + 1, width - 1), Math.Min(y0 + 1, height - 1));
                var (tx, ty) = (fx - x0, fy - y0);
                var value = (one[y0 * width + x0] * (1 - tx) + one[y0 * width + x1] * tx) * (1 - ty) + (one[y1 * width + x0] * (1 - tx) + one[y1 * width + x1] * tx) * ty;
                ref var under = ref all[y * Side + x];
                under = (byte)MathF.Round(255 - (255 - under) * (255 - value) / 255);
            }
        }

        // Même fichier que l'original : l'image, puis ses versions réduites de moitié à chaque fois.
        var result = new byte[frame.Length];
        frame.AsSpan(0, Head).CopyTo(result);
        var at = Head;
        for (var side = Side; at < result.Length; side = Math.Max(1, side / 2))
        {
            Write(all, side, result, ref at);
            if (side == 1) break;
            var half = side / 2;
            var small = new byte[half * half];
            for (var i = 0; i < small.Length; i++)
            {
                var from = i / half * 2 * side + i % half * 2;
                small[i] = (byte)((all[from] + all[from + 1] + all[from + side] + all[from + side + 1] + 2) / 4);
            }

            all = small;
        }

        return result;
    }

    // Intensité de chaque point, de 0 à 255.
    public static (byte[] One, int Width, int Height) Read(byte[] file)
    {
        var format = BitConverter.ToInt32(file, 4);
        if (format is not (OneTone or Colours)) throw new InvalidDataException($"Format de maquillage inconnu : {format:X}");
        int width = BitConverter.ToUInt16(file, 8), height = BitConverter.ToUInt16(file, 10), start = BitConverter.ToInt32(file, 28);
        var one = new byte[width * height];
        Span<byte> tones = stackalloc byte[8];
        for (var block = 0; block < width * height / 16; block++)
        {
            var at = start + block * 8;
            ulong picks;
            int bits;
            if (format == OneTone)
            {
                Tones(file[at], file[at + 1], tones);
                (picks, bits) = (BitConverter.ToUInt64(file, at) >> 16, 3);
            }
            else
            {
                int a = BitConverter.ToUInt16(file, at), b = BitConverter.ToUInt16(file, at + 2);
                int ra = (a >> 11) * 255 / 31, rb = (b >> 11) * 255 / 31;
                tones[0] = (byte)ra;
                tones[1] = (byte)rb;
                tones[2] = (byte)(a > b ? (2 * ra + rb) / 3 : (ra + rb) / 2);
                tones[3] = (byte)(a > b ? (ra + 2 * rb) / 3 : 0);
                (picks, bits) = (BitConverter.ToUInt32(file, at + 4), 2);
            }

            var corner = block / (width / 4) * 4 * width + block % (width / 4) * 4;
            for (var i = 0; i < 16; i++) one[corner + i / 4 * width + i % 4] = tones[(int)(picks >> (i * bits)) & (1 << bits) - 1];
        }

        return (one, width, height);
    }

    private static void Tones(int a, int b, Span<byte> tones)
    {
        tones[0] = (byte)a;
        tones[1] = (byte)b;
        if (a > b) for (var i = 1; i < 7; i++) tones[i + 1] = (byte)(((7 - i) * a + i * b) / 7);
        else
        {
            for (var i = 1; i < 5; i++) tones[i + 1] = (byte)(((5 - i) * a + i * b) / 5);
            tones[6] = 0;
            tones[7] = 255;
        }
    }

    // Par carrés de 4 sur 4 : la valeur la plus forte, la plus faible, et 16 numéros de nuance.
    private static void Write(byte[] one, int side, byte[] to, ref int at)
    {
        Span<byte> tones = stackalloc byte[8];
        var blocks = Math.Max(1, side / 4);
        for (var by = 0; by < blocks; by++)
        for (var bx = 0; bx < blocks; bx++)
        {
            byte Point(int i) => one[Math.Min(side - 1, by * 4 + i / 4) * side + Math.Min(side - 1, bx * 4 + i % 4)];
            byte high = 0, low = 255;
            for (var i = 0; i < 16; i++) (high, low) = (Math.Max(high, Point(i)), Math.Min(low, Point(i)));
            ulong picks = 0;
            Tones(high, low, tones);
            for (var i = 0; high > low && i < 16; i++)
            {
                var (best, near) = (0, 256);
                for (var k = 0; k < 8; k++) if (Math.Abs(tones[k] - Point(i)) is var far && far < near) (best, near) = (k, far);
                picks |= (ulong)best << (i * 3);
            }

            BitConverter.TryWriteBytes(to.AsSpan(at, 8), high | (ulong)low << 8 | picks << 16);
            at += 8;
        }
    }
}
