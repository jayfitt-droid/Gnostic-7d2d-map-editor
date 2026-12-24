using System.Globalization;

namespace MapEditor.Core.IO;

public static class BackupPickerText
{
    public const string Separator = " \u00b7 ";

    public static string Date(DateTime time, CultureInfo culture) => time.ToString("d", culture);

    public static string Time(DateTime time, CultureInfo culture) => time.ToString("t", culture);

    public static string Size(long? bytes) => bytes is { } known ? WorldBackup.SizeText(known) : "size unknown";

    public static string Saves(int? count, long? bytes) => count switch
    {
        0 => "no saves",
        { } known => SaveCount(known) + Separator + Size(bytes),
        null => "saves unknown",
    };

    public static (string ZipCount, string BeforeCompression, string IncludedSaves) Summarize(
        IReadOnlyList<BackupWorld> selected, bool includeSaves)
    {
        string zipCount = selected.Count == 1 ? "1 ZIP file" : $"{selected.Count} ZIP files";
        var worldSizes = selected.Select(world => world.Bytes);
        if (!includeSaves) return (zipCount, TotalSize(worldSizes) + " before compression", "");

        var saveSizes = selected.Select(world => world.SaveBytes);
        var saveCounts = selected.Select(world => (long?)world.Saves);
        string included = Total(saveCounts, SaveCount) + Separator + TotalSize(saveSizes);
        return (zipCount, TotalSize(worldSizes.Concat(saveSizes)) + " before compression", included);
    }

    internal static string SaveCount(long count) => count == 1 ? "1 save" : $"{count} saves";

    private static string TotalSize(IEnumerable<long?> sizes) => Total(sizes, WorldBackup.SizeText);

    private static string Total(IEnumerable<long?> values, Func<long, string> format)
    {
        long known = 0;
        bool incomplete = false;
        foreach (long? value in values)
        {
            if (value is { } number) known += number;
            else incomplete = true;
        }
        return (incomplete ? "at least " : "") + format(known);
    }
}
