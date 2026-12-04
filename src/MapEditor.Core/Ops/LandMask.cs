using System.Text;

namespace MapEditor.Core.Ops;

/// <summary>A run-length encoded drawing layer in south-to-north cell order.</summary>
public sealed record LandMask(int Order, int Width, string Cells)
{
    /// <summary>Encodes cells with values 1 for land, -1 for water and 0 for no change.</summary>
    public static LandMask FromCells(sbyte[] cells, int width)
    {
        if (width <= 0 || (long)width * width != cells.Length)
            throw new ArgumentException("The cells must fill a square of the given width.", nameof(cells));

        var encoded = new StringBuilder();
        for (int start = 0; start < cells.Length;)
        {
            sbyte value = cells[start];
            int end = start + 1;
            while (end < cells.Length && cells[end] == value) end++;
            encoded.Append(value switch
            {
                0 => 'n', 1 => 'L', -1 => 'W',
                _ => throw new ArgumentException("Invalid land mask cell.", nameof(cells)),
            }).Append(end - start);
            start = end;
        }
        return new(0, width, encoded.ToString());
    }

    /// <summary>Returns the cells, or null if the runs do not match the declared square.</summary>
    public sbyte[]? Decode()
    {
        if (!HasValidRuns()) return null;
        var cells = new sbyte[Width * Width];
        ReadRuns(cells.Length, cells);
        return cells;
    }

    internal bool HasValidRuns() => Width > 0 && (long)Width * Width <= Array.MaxLength
        && ReadRuns(Width * Width, Span<sbyte>.Empty);

    private bool ReadRuns(int length, Span<sbyte> cells)
    {
        if (string.IsNullOrEmpty(Cells)) return false;
        int written = 0;
        for (int i = 0; i < Cells.Length;)
        {
            sbyte value = Cells[i++] switch { 'n' => 0, 'L' => 1, 'W' => -1, _ => 2 };
            if (value == 2) return false;
            long count = 0;
            while (i < Cells.Length && char.IsAsciiDigit(Cells[i]))
            {
                count = count * 10 + Cells[i++] - '0';
                if (count > length - written) return false;
            }
            if (count == 0) return false;
            if (!cells.IsEmpty) cells.Slice(written, (int)count).Fill(value);
            written += (int)count;
        }
        return written == length;
    }
}
