using System.Text.RegularExpressions;

namespace Maentl.Tests;

/// <summary>
/// No SQL built from text. EF Core sends every value as a parameter; the calls that take SQL as a plain
/// string are the way around that, so the application code may not use them. The few places that need
/// SQL of their own are listed here, with how many calls they may hold.
/// </summary>
public sealed class RawSqlTests
{
    // Calls that run a string as SQL. ExecuteSqlInterpolated, ExecuteSql, FromSql and SqlQuery turn every {value} into a parameter and are safe.
    private static readonly Regex Unsafe = new(
        @"\b(FromSqlRaw|ExecuteSqlRaw(Async)?|SqlQueryRaw|CommandText|NpgsqlCommand|NpgsqlBatch(Command)?|CreateCommand|CreateBatch|BeginTextImport|BeginBinaryImport|BeginRawBinaryCopy)\b");

    private static readonly Dictionary<string, int> Allowed = new()
    {
        // set_config for row-level security: fixed text with two parameters. Two calls, the definition, one create, one text.
        ["Maentl.SQL.Repository/Tenancy/TenantDb.cs"] = 5,
    };

    [Fact]
    public void Application_code_never_runs_text_as_sql()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Maentl.sln"))) root = root.Parent;
        Assert.NotNull(root);

        var found = new Dictionary<string, int>();
        foreach (var project in new[] { "BL", "DTO", "Enums", "Maentl", "Maentl.SQL.Model", "Maentl.SQL.Repository" })
            foreach (var file in Directory.EnumerateFiles(Path.Combine(root.FullName, project), "*.cs", SearchOption.AllDirectories))
            {
                var path = Path.GetRelativePath(root.FullName, file).Replace('\\', '/');
                if (path.Contains("/obj/") || path.Contains("/bin/") || path.Contains("/Migrations/")) continue;
                var count = Unsafe.Count(File.ReadAllText(file));
                if (count > 0) found[path] = count;
            }

        Assert.Equal(Allowed.OrderBy(a => a.Key), found.OrderBy(f => f.Key));
    }
}
