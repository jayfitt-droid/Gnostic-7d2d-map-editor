using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using MapEditor.Core.Localization;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class LocalizationResourceTests
{
    private static readonly string SourceFolder = FindSourceFolder();
    private static readonly string ResourceFolder = Path.Combine(SourceFolder, "MapEditor.Core", "Localization");
    private static readonly KeyValuePair<string, string>[] EnglishEntries = Read(Path.Combine(ResourceFolder, "Strings.resx"));
    private static readonly Regex PluralKey = new(@"^(.+)_(zero|one|two|few|many|other)$");
    private static readonly Regex Placeholder = new(@"(?<!\{)\{\d+(?:,-?\d+)?(?::[^{}]+)?\}(?!\})");

    [Fact]
    public void EnglishKeysAreSortedUniqueAndHaveText()
    {
        var keys = EnglishEntries.Select(entry => entry.Key).ToArray();

        Assert.Equal(keys.Distinct().Order(StringComparer.Ordinal), keys);
        Assert.All(EnglishEntries, entry =>
        {
            Assert.Matches(@"^[A-Z][A-Za-z0-9]*_[A-Z][A-Za-z0-9]*(?:_(zero|one|two|few|many|other))?$", entry.Key);
            Assert.False(string.IsNullOrWhiteSpace(entry.Value), entry.Key);
            CompositeFormat.Parse(entry.Value);
        });
    }

    [Fact]
    public void EveryEnglishPluralHasOneAndOther()
    {
        var keys = EnglishEntries.Select(entry => entry.Key).ToHashSet();
        var plurals = keys.Select(key => PluralKey.Match(key)).Where(match => match.Success)
            .Select(match => match.Groups[1].Value).Distinct().ToArray();

        Assert.NotEmpty(plurals);
        Assert.All(plurals, key =>
        {
            Assert.Contains(key + "_one", keys);
            Assert.Contains(key + "_other", keys);
        });
    }

    [Fact]
    public void SourceReferencesExistingEnglishKeys()
    {
        var keys = EnglishEntries.Select(entry => entry.Key).ToHashSet();
        var xamlUse = new Regex(@"\{local:Text\s+(\w+)\}");
        var codeUse = new Regex(@"\.(Get|Format|Plural)\(\s*""([A-Z]\w+_\w+)""\s*[,)]");
        int xamlCount = 0, codeCount = 0;
        foreach (string directory in (string[])["MapEditor.App", "MapEditor.Core"])
        {
            string project = Path.Combine(SourceFolder, directory);
            var files = Directory.EnumerateFiles(project, "*.*", SearchOption.AllDirectories)
                .Where(file => !Path.GetRelativePath(project, file).Split(Path.DirectorySeparatorChar).Any(part => part is "obj" or "bin"));
            foreach (string file in files)
            {
                if (Path.GetExtension(file) == ".xaml")
                {
                    foreach (Match match in xamlUse.Matches(File.ReadAllText(file)))
                    {
                        Assert.Contains(match.Groups[1].Value, keys);
                        xamlCount++;
                    }
                }
                else if (Path.GetExtension(file) == ".cs")
                {
                    foreach (Match match in codeUse.Matches(File.ReadAllText(file)))
                    {
                        string key = match.Groups[2].Value;
                        Assert.Contains(match.Groups[1].Value == "Plural" ? key + "_one" : key, keys);
                        codeCount++;
                    }
                }
            }
        }

        Assert.True(xamlCount > 0);
        Assert.True(codeCount > 0);
    }

    [Fact]
    public void TranslationsUseOnlyEnglishKeysAndKeepTheirPlaceholders()
    {
        var english = EnglishEntries.ToDictionary();
        var files = Directory.GetFiles(ResourceFolder, "Strings.*.resx");
        Assert.NotEmpty(files);
        foreach (string path in files)
        {
            var translated = Read(path).ToDictionary();
            foreach (var (key, value) in translated)
            {
                string? source = EnglishFor(key, english);
                Assert.True(source is not null, $"{Path.GetFileName(path)}: {key}");
                if (value.Length == 0) continue;
                CompositeFormat.Parse(value);
                Assert.Equal(Placeholders(source), Placeholders(value));
            }

            if (Path.GetFileName(path) == "Strings.qps-Ploc.resx")
                Assert.DoesNotContain("Erode_Weather", translated.Keys);
        }
    }

    [Fact]
    public void ATranslationCanHavePluralFormsThatEnglishDoesNotHave()
    {
        var english = EnglishEntries.ToDictionary();
        Assert.Equal("{0} results", EnglishFor("Settings_Results_few", english));
        Assert.Null(EnglishFor("Settings_Unknown_few", english));
        Assert.Null(EnglishFor("Erode_Title_few", english));
    }

    /// <summary>The English text that a translated key belongs to. A form such as "_few" belongs to the English "_other".</summary>
    private static string? EnglishFor(string key, Dictionary<string, string> english) =>
        english.GetValueOrDefault(key) ??
        (PluralKey.Match(key) is { Success: true } form ? english.GetValueOrDefault(form.Groups[1].Value + "_other") : null);

    [Fact]
    public void PickerLabelsKeepAllOriginalEnumValuesAndEnglishText()
    {
        CheckChoices<EdgeStyle>();
        CheckChoices<MapEdge>();
        CheckChoices<BrushShape>();
        CheckChoices<BrushFalloff>();

        foreach (RoadType road in Enum.GetValues<RoadType>())
            Assert.Equal(road.ToString().ToLowerInvariant() + " road", LocalizedText.Shared.Get("RoadSurface_" + road));
        Assert.Equal("Asphalt road", LocalizedText.Shared.Get("RoadPicker_Asphalt"));
        Assert.Equal("Gravel road", LocalizedText.Shared.Get("RoadPicker_Gravel"));
    }

    private static void CheckChoices<T>() where T : struct, Enum
    {
        var choices = EnumChoice<T>.All;
        Assert.Equal(Enum.GetValues<T>(), choices.Select(choice => choice.Value));
        Assert.All(choices, choice =>
        {
            Assert.Equal(choice.Value.ToString(), choice.Label);
            Assert.Equal(choice.Label, choice.ToString());
        });
    }

    private static IEnumerable<string> Placeholders(string text) =>
        Placeholder.Matches(text).Select(match => match.Value).Distinct().Order(StringComparer.Ordinal);

    private static KeyValuePair<string, string>[] Read(string path) => XDocument.Load(path).Root!.Elements("data")
        .Select(entry => KeyValuePair.Create(entry.Attribute("name")!.Value, entry.Element("value")!.Value)).ToArray();

    private static string FindSourceFolder()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            string source = Path.Combine(folder.FullName, "src");
            if (Directory.Exists(Path.Combine(source, "MapEditor.App"))) return source;
        }
        throw new DirectoryNotFoundException("Cannot find the repository's src folder.");
    }
}
