using System.Buffers.Binary;
using System.Text.Json.Serialization;
using MapEditor.Core.IO;

namespace MapEditor.Core.Ops;

/// <summary>A project picture placed over the map as a guide for drawing land.</summary>
public sealed class LandGuide
{
    public const int MaxImageBytes = 64 << 20;
    public const int MaxPixelSide = 16384;

    /// <summary>The original image bytes, shared by copies and treated as immutable.</summary>
    [JsonIgnore]
    public byte[] Image { get; internal set; } = [];
    public string Format { get; set; } = "";
    public int PixelWidth { get; set; }
    public int PixelHeight { get; set; }

    /// <summary>The bottom-left corner and width in metres, with Z measured from the south.</summary>
    public double X0 { get; set; }
    public double Z0 { get; set; }
    public double Width { get; set; } = 1;
    public int Opacity { get; set; } = 50;
    public bool Visible { get; set; } = true;

    [JsonIgnore]
    public double Height => Width * ((double)PixelHeight / PixelWidth);

    /// <summary>Copies the placement and display settings, sharing the original bytes.</summary>
    public LandGuide Clone() => (LandGuide)MemberwiseClone();

    /// <summary>Centres the whole picture inside the map and keeps its aspect ratio.</summary>
    public void FitToMap(int worldSize)
    {
        Width = worldSize * Math.Min(1, (double)PixelWidth / PixelHeight);
        X0 = (worldSize - Width) / 2;
        Z0 = (worldSize - Height) / 2;
    }

    /// <summary>Reads a PNG or JPEG within the guide size limits.</summary>
    public static LandGuide FromFile(string path)
    {
        using var stream = File.OpenRead(path);
        CheckLength(stream.Length);
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return FromBytes(bytes);
    }

    /// <summary>Reads the image dimensions and checks the size limits without decoding pixels.</summary>
    public static LandGuide FromBytes(byte[] bytes)
    {
        CheckLength(bytes.Length);
        ReadOnlySpan<byte> data = bytes;
        int width, height;
        string format;
        if (Png.HeaderSize(data) is { } png)
        {
            (width, height) = png;
            format = "png";
        }
        else if (JpegSize(data) is { } jpeg)
        {
            (width, height) = jpeg;
            format = "jpg";
        }
        else throw new InvalidDataException("The picture must be a valid PNG or JPEG.");

        if (width <= 0 || height <= 0 || width > MaxPixelSide || height > MaxPixelSide)
            throw new InvalidDataException("The picture must have between 1 and 16384 pixels on each side.");
        return new() { Image = bytes, Format = format, PixelWidth = width, PixelHeight = height };
    }

    private static void CheckLength(long length)
    {
        if (length > MaxImageBytes) throw new InvalidDataException("The picture must be 64 MB or smaller.");
    }

    private static (int Width, int Height)? JpegSize(ReadOnlySpan<byte> data)
    {
        if (data.Length < 2 || data[0] != 0xff || data[1] != 0xd8) return null;
        int at = 2;
        while (at < data.Length && data[at++] == 0xff)
        {
            while (at < data.Length && data[at] == 0xff) at++;
            if (at >= data.Length) break;
            byte marker = data[at++];
            if (marker is 0 or 0xd8 or 0xd9 or 0xda or >= 0xd0 and <= 0xd7) break;
            if (marker == 1) continue;
            if (data.Length - at < 2) break;
            int length = BinaryPrimitives.ReadUInt16BigEndian(data[at..]);
            if (length < 2 || length > data.Length - at) break;
            if (marker is >= 0xc0 and <= 0xcf and not (0xc4 or 0xc8 or 0xcc))
            {
                if (length < 11 || data[at + 7] == 0 || length != 8 + 3 * data[at + 7]) break;
                return (BinaryPrimitives.ReadUInt16BigEndian(data[(at + 5)..]),
                    BinaryPrimitives.ReadUInt16BigEndian(data[(at + 3)..]));
            }
            at += length;
        }
        return null;
    }
}
