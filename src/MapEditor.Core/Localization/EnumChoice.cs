namespace MapEditor.Core.Localization;

/// <summary>A picker item with a localized label and the original enum value.</summary>
public sealed record EnumChoice<T>(T Value, string Label) where T : struct, Enum
{
    public static IReadOnlyList<EnumChoice<T>> All { get; } = Enum.GetValues<T>()
        .Select(value => new EnumChoice<T>(value, LocalizedText.Shared.Get(typeof(T).Name + "_" + value)))
        .ToArray();

    public override string ToString() => Label;
}
