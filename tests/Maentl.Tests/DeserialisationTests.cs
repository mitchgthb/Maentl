using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using BL.Import;
using DTO;

namespace Maentl.Tests;

/// <summary>
/// Round 2 of the vulnerability plan: data that decides which code runs. A reader that takes the type to make from
/// the data itself can be made to run anything. Midiora reads JSON into fixed types; this fails when that changes.
/// </summary>
public sealed partial class DeserialisationTests
{
    // Readers that take a type name from the data, and ways to make a type from its name.
    [GeneratedRegex(@"\b(BinaryFormatter|SoapFormatter|NetDataContractSerializer|DataContractSerializer|DataContractJsonSerializer|LosFormatter|ObjectStateFormatter|JavaScriptSerializer|XmlSerializer"
        + @"|ResourceReader|ResXResourceReader|XamlReader|BinaryMessageFormatter|TypeNameHandling|Newtonsoft|YamlDotNet|MessagePack|protobuf|IJsonTypeInfoResolver|JsonPolymorphic|JsonDerivedType"
        + @"|Type\.GetType|Assembly\.Load\w*|AssemblyLoadContext|Activator\.CreateInstance|CSharpScript|DynamicMethod|DtdProcessing\.Parse|XmlUrlResolver|XmlDocument|XslCompiledTransform)\b",
        RegexOptions.None, RegexTimeout.Milliseconds)]
    private static partial Regex Dangerous();

    /// <summary>Files that need one, with how often and why it is safe. Keep it empty if you can.</summary>
    private static readonly Dictionary<string, int> Allowed = [];

    [Fact]
    public void No_reader_lets_the_data_choose_the_type()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "Maentl.sln"))) root = root.Parent!;

        var found = new Dictionary<string, int>();
        var read = 0;
        foreach (var project in new[] { "BL", "DTO", "Enums", "Maentl", "Maentl.SQL.Model", "Maentl.SQL.Repository", "clients/desktop/Midiora.Desktop", "clients/desktop/Midiora.Desktop.Core" })
            foreach (var file in Directory.EnumerateFiles(Path.Combine(root.FullName, project), "*.*", SearchOption.AllDirectories))
            {
                if (Path.GetExtension(file) is not (".cs" or ".csproj")) continue;
                var path = Path.GetRelativePath(root.FullName, file).Replace('\\', '/');
                if (path.Contains("/obj/") || path.Contains("/bin/")) continue;
                read++;
                if (Dangerous().Count(File.ReadAllText(file)) is > 0 and var count) found[path] = count;
            }
        Assert.True(read > 100, $"Only {read} files read: the search itself is broken.");
        Assert.Equal(Allowed.OrderBy(a => a.Key), found.OrderBy(f => f.Key));
    }

    [Fact]
    public void No_request_field_can_hold_just_anything()
    {
        var open = typeof(ClientRequest).Assembly.GetTypes().Where(t => t.Name.EndsWith("Request", StringComparison.Ordinal))
            .SelectMany(t => t.GetProperties())
            .Where(p => p.PropertyType == typeof(object) || p.PropertyType.IsInterface || p.PropertyType.IsAbstract || p.GetCustomAttributes(typeof(JsonExtensionDataAttribute), true).Length > 0)
            .Select(p => $"{p.DeclaringType!.Name}.{p.Name}");
        Assert.Empty(open);
        Assert.NotNull(typeof(TableReader)); // files: InputLimitsTests and ImportParsingTests
    }

    /// <summary>JSON may hold null where the type says there is an item; the service would fall over it (F11).</summary>
    [Fact]
    public void Every_list_in_a_request_refuses_empty_items()
    {
        var lists = typeof(ClientRequest).Assembly.GetTypes().Where(t => t.Name.EndsWith("Request", StringComparison.Ordinal))
            .SelectMany(t => t.GetProperties())
            .Where(p => p.PropertyType != typeof(string) && typeof(System.Collections.IEnumerable).IsAssignableFrom(p.PropertyType)
                // A list of ids, roles or numbers cannot hold null: the JSON reader refuses it.
                && !p.PropertyType.GetGenericArguments().Any(a => a.IsValueType)).ToList();
        Assert.True(lists.Count >= 7, $"Only {lists.Count} lists found: the search itself is broken.");
        Assert.Empty(lists.Where(p => !p.IsDefined(typeof(NoNullItemsAttribute), true)).Select(p => $"{p.DeclaringType!.Name}.{p.Name}"));
        Assert.False(new NoNullItemsAttribute().IsValid(new List<string?> { "a", null }));
        Assert.True(new NoNullItemsAttribute().IsValid(new List<string> { "a" }));
        Assert.True(new NoNullItemsAttribute().IsValid(null));
    }
}
