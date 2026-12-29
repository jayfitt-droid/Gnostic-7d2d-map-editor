using System.Collections;
using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class ProjectSettingsCopyTests
{
    [Fact]
    public void CloneKeepsEverySettingAndIsIndependent()
    {
        var original = (ProjectStore.ProjectSettings)Fill(typeof(ProjectStore.ProjectSettings), null, "", 0);
        var before = Snapshot(original, "");
        var copy = original.Clone();
        var after = Snapshot(copy, "");
        var problems = Differences(before, after, "not copied").ToList();

        var references = before.Where(n => n.Reference is not null)
            .ToLookup(n => n.Reference!, ReferenceEqualityComparer.Instance);
        foreach (var node in after.Where(n => n.Reference is not null))
        foreach (var source in references[node.Reference!])
            if (!AllowedSharing(node.Reference!, node.Path) || !AllowedSharing(source.Reference!, source.Path))
                problems.Add($"{node.Path}: shared with original at {source.Path}");

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));

        CheckEdits(copy, original);
        CheckEdits(original, original.Clone());
    }

    private static void CheckEdits(ProjectStore.ProjectSettings edited, ProjectStore.ProjectSettings other)
    {
        var before = Snapshot(edited, "");
        var unchanged = Snapshot(other, "");
        foreach (var node in before) node.Edit?.Invoke();

        var changed = Snapshot(edited, "");
        Assert.NotEmpty(Differences(before, changed, "edited"));
        var problems = Differences(unchanged, Snapshot(other, ""), "changed by editing the other settings").ToArray();
        Assert.True(problems.Length == 0, string.Join(Environment.NewLine, problems));
    }

    /// <summary>
    /// Buffers that a copy may share, because their owners replace them and never write into them. Objects with no
    /// setter may be shared too: <see cref="Walk"/> gives those no reference to compare.
    /// </summary>
    private static bool AllowedSharing(object value, string path)
    {
        path = Regex.Replace(path, @"\[\d+\]", "[]");
        return value switch
        {
            byte[] => path is
                "LandGuide.Image" or // The guide bytes are loaded once, then only read by the map, trace and save code.
                "Bridges[].Grounds[]" or "Tunnels[].Grounds[]" or "Generator.PlacedRoads[].Ground" or "Generator.PlacedRoads[].Tail" or
                "Generator.Sites[].Outskirts.Ground" or "Generator.DrawnOutskirts[].Ground" or
                "Generator.Sites[].Outskirts.Tail" or "Generator.DrawnOutskirts[].Tail" or
                "Generator.PlacedWilderness[].Tail" or "Generator.PlacedWilderness[].Road.Tail" or
                "Generator.PlacedWilderness[].Ground" or "Generator.PlacedWilderness[].Road.Ground", // GroundRecord encodes replacement buffers.
            // The feature stage replaces a feature's record lists, and never edits a list or a row.
            IReadOnlyList<int[]> => path is "Generator.PlacedFeatures[].Cells" or "Generator.PlacedFeatures[].Water" or
                "Generator.PlacedFeatures[].Clipped" or "Generator.PlacedFeatures[].SparedGround" or
                "Generator.PlacedFeatures[].Held",
            int[] => path is "Generator.PlacedFeatures[].Cells[]" or "Generator.PlacedFeatures[].Water[]" or
                "Generator.PlacedFeatures[].Clipped[]" or "Generator.PlacedFeatures[].SparedGround[]" or
                "Generator.PlacedFeatures[].Held[]",
            _ => false,
        };
    }

    private sealed record Node(string Path, object? Value, object? Reference = null, Action? Edit = null);

    private static IEnumerable<string> Differences(Node[] expected, Node[] actual, string message)
    {
        var values = actual.ToDictionary(n => n.Path, n => n.Value);
        foreach (var node in expected)
            if (!values.Remove(node.Path, out var found) || !Equals(node.Value, found))
                yield return $"{node.Path}: {message}";
        foreach (var path in values.Keys)
            yield return $"{path}: {message} (unexpected value)";
    }

    private static Node[] Snapshot(object? value, string path) => Walk(value, path).ToArray();

    private static IEnumerable<Node> Walk(object? value, string path)
    {
        if (value is null || IsLeaf(value.GetType()))
        {
            yield return new(path, value);
            yield break;
        }

        var type = value.GetType();
        if (value is IEnumerable collection)
        {
            // A default ImmutableArray cannot be enumerated.
            var items = type.GetProperty("IsDefault")?.GetValue(value) is true
                ? null : collection.Cast<object?>().ToArray();
            yield return new(path, items?.Length, type.IsValueType || value is IList { IsReadOnly: true } && value is not Array
                ? null : value, AllowedSharing(value, path) ? null : CollectionEdit(value));
            if (items is not null)
                for (int i = 0; i < items.Length; i++)
                    foreach (var child in Walk(items[i], $"{path}[{i}]"))
                        yield return child;
            yield break;
        }

        var members = Members(type);
        var editable = type.IsValueType ? null : members.FirstOrDefault(m => m.CanEdit);
        Action? edit = editable is null ? null : () =>
        {
            var old = editable.Get(value);
            var empty = Default(editable.Type);
            editable.Set!(value, Equals(old, empty) ? Fill(editable.Type, old, Child(path, editable.Name), 0) : empty);
        };
        // An object without a setter can't change, so a copy may share it. Collections inside it are checked below.
        yield return new(path, type, edit is null ? null : value, edit);
        foreach (var member in members)
            foreach (var child in Walk(member.Get(value), Child(path, member.Name)))
                yield return child;
    }

    private static Action? CollectionEdit(object value) => value switch
    {
        Array a => () => Array.Clear(a),
        IList { IsReadOnly: false } list => list.Clear,
        IDictionary dictionary => dictionary.Clear,
        _ when IsGeneric(value.GetType(), typeof(HashSet<>)) =>
            () => value.GetType().GetMethod("Clear")!.Invoke(value, null),
        _ => null,
    };

    private sealed record Member(string Name, Type Type, Func<object, object?> Get,
        Action<object, object?>? Set, bool CanEdit);

    private static Member[] Members(Type type)
    {
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var parameters = Constructor(type)?.GetParameters() ?? [];
        // Computed getters have no stored value. Constructor-bound and auto-properties do, even without setters.
        return type.GetProperties(instance)
            .Where(p => p.SetMethod is not null || parameters.Any(a => Binds(a, p.Name, p.PropertyType))
                || p.IsDefined(typeof(JsonIncludeAttribute))
                || type.GetField($"<{p.Name}>k__BackingField", instance) is not null)
            .Select(p => new Member(p.Name, p.PropertyType, p.GetValue, p.SetMethod is null ? null : p.SetValue,
                p.SetMethod is not null && !p.SetMethod.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(IsExternalInit))))
            // A type with its own converter can save private fields (the biome mask's cells), so walk those too.
            .Concat(type.GetFields(instance).Where(f => f.IsPublic
                    || type.IsDefined(typeof(JsonConverterAttribute)) && !f.IsDefined(typeof(CompilerGeneratedAttribute)))
                .Select(f => new Member(f.Name, f.FieldType, f.GetValue, f.SetValue, !f.IsInitOnly)))
            .ToArray();
    }

    private static ConstructorInfo? Constructor(Type type) =>
        type.GetConstructor(Type.EmptyTypes) ?? type.GetConstructors().SingleOrDefault();

    private static bool Binds(ParameterInfo parameter, string name, Type type) =>
        parameter.ParameterType == type && string.Equals(parameter.Name, name, StringComparison.OrdinalIgnoreCase);

    private static string Child(string path, string member) => path.Length == 0 ? member : $"{path}.{member}";
    private static object? Default(Type type) => type.IsValueType ? Activator.CreateInstance(type) : null;
    private static bool IsGeneric(Type type, Type definition) => type.IsGenericType && type.GetGenericTypeDefinition() == definition;
    private static bool IsLeaf(Type type) => type.IsPrimitive || type.IsEnum || type == typeof(string)
        || type == typeof(Guid) || type == typeof(DateTimeOffset) || type == typeof(decimal) || type == typeof(object);

    private static object Fill(Type type, object? initial, string path, int depth)
    {
        Assert.True(depth < 40, $"{path}: recursive settings type {type}");
        try
        {
            return FillValue(Nullable.GetUnderlyingType(type) ?? type, initial, path, depth);
        }
        catch (Exception ex) when (ex is not Xunit.Sdk.XunitException)
        {
            throw new InvalidOperationException($"{path}: could not fill {type}", ex);
        }
    }

    private static object FillValue(Type type, object? initial, string path, int depth)
    {
        if (type.IsEnum)
        {
            // BiomeMode sets BiomeBands.ByHeight as a side effect.
            if (type == typeof(TerrainBiomeMode) && !Equals(initial, TerrainBiomeMode.ByHeight)) return TerrainBiomeMode.ByHeight;
            // An enum with one member so far has no other value to fill in.
            return Enum.GetValues(type).Cast<object>().FirstOrDefault(v => !Equals(v, initial ?? Default(type)))
                ?? Enum.ToObject(type, Equals(initial, Enum.ToObject(type, 17)) ? 18 : 17);
        }

        if (type == typeof(bool)) return initial is not true;
        if (type == typeof(string)) return Equals(initial, path) ? path + " changed" : path;
        if (type == typeof(Guid)) return new Guid(17, 0, 0, new byte[8]);
        if (type == typeof(DateTimeOffset)) return DateTimeOffset.UnixEpoch;
        if (type == typeof(object) && path.StartsWith("History[", StringComparison.Ordinal) && path.EndsWith(".EditPosition", StringComparison.Ordinal))
            return new object(); // An opaque undo-position token.
        if (type.IsPrimitive || type == typeof(decimal))
        {
            var number = Convert.ChangeType(17, type);
            return Equals(initial, number) ? Convert.ChangeType(18, type) : number;
        }

        if (typeof(IEnumerable).IsAssignableFrom(type))
            return FillCollection(type, initial, path, depth);

        var constructor = Constructor(type);
        var parameters = constructor?.GetParameters() ?? [];
        var members = Members(type);
        Assert.True(members.Length > 0, $"{path}: no supported state on {type}");
        initial ??= constructor?.Invoke(parameters.Select(p => p.HasDefaultValue ? p.DefaultValue : Default(p.ParameterType)).ToArray())
            ?? Default(type);

        var values = members.Select(m =>
        {
            var childPath = Child(path, m.Name);
            var defaultValue = initial is null ? Default(m.Type) : m.Get(initial);
            var filled = Fill(m.Type, defaultValue, childPath, depth + 1);
            var expected = Snapshot(filled, childPath);
            Assert.True(Differences(Snapshot(defaultValue, childPath), expected, "filled").Any(),
                $"{childPath}: filler left the default value");
            return (Member: m, Value: filled, Expected: expected);
        }).ToArray();

        var result = constructor?.Invoke(parameters.Select(p =>
            values.Single(v => Binds(p, v.Member.Name, v.Member.Type)).Value).ToArray()) ?? Default(type);
        Assert.True(result is not null, $"{path}: no usable constructor on {type}");
        foreach (var (member, filled, _) in values)
        {
            if (parameters.Any(p => Binds(p, member.Name, member.Type))) continue;
            Assert.True(member.Set is not null, $"{Child(path, member.Name)}: no setter or constructor parameter");
            member.Set(result, filled);
        }
        foreach (var (member, _, expected) in values)
        {
            var problems = Differences(expected, Snapshot(member.Get(result), Child(path, member.Name)), "filler value was not retained").ToArray();
            Assert.True(problems.Length == 0, string.Join(Environment.NewLine, problems));
        }
        return result;
    }

    private static object FillCollection(Type type, object? initial, string path, int depth)
    {
        var arguments = type.GetGenericArguments();
        var prior = Snapshot(initial, path)[0].Value;
        int count = Equals(prior, 1) ? 2 : 1;

        if (IsGeneric(type, typeof(Dictionary<,>)))
        {
            var dictionary = (IDictionary)Activator.CreateInstance(type)!;
            object? key = null;
            for (int i = 0; i < count; i++)
                dictionary.Add(key = Fill(arguments[0], key, $"{path}[{i}].Key", depth + 1),
                    Fill(arguments[1], null, $"{path}[{i}].Value", depth + 1));
            return dictionary;
        }

        var itemType = type.IsSZArray ? type.GetElementType() : arguments.SingleOrDefault();
        Assert.True(itemType is not null, $"{path}: unsupported collection {type}");
        var items = Array.CreateInstance(itemType, count);
        for (int i = 0; i < count; i++)
            items.SetValue(Fill(itemType, i == 0 ? null : items.GetValue(i - 1), $"{path}[{i}]", depth + 1), i);
        if (type.IsAssignableFrom(items.GetType())) return items;
        if (IsGeneric(type, typeof(ImmutableArray<>)))
            return typeof(ImmutableArray).GetMethod(nameof(ImmutableArray.Create), 1,
                [Type.MakeGenericMethodParameter(0).MakeArrayType()])!.MakeGenericMethod(itemType).Invoke(null, [items])!;
        if (IsGeneric(type, typeof(List<>)) || IsGeneric(type, typeof(HashSet<>)))
            return Activator.CreateInstance(type, [items])!;

        throw new InvalidOperationException($"{path}: unsupported collection {type}");
    }
}
