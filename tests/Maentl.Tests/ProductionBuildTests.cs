using System.Text;

namespace Maentl.Tests;

/// <summary>
/// The Release build is what goes to a server: no demo users, no code that makes them and no development
/// settings. In a Debug build they belong, so there this checks only that the names below are still the right ones.
/// </summary>
public sealed class ProductionBuildTests
{
#if DEBUG
    private const bool Expected = true;
#else
    private const bool Expected = false;
#endif

    [Theory]
    [InlineData("DevSeeder")]          // the code itself
    [InlineData("Seed:DemoPassword")]  // its setting
    [InlineData("firm-a.example")]     // its people
    public void Demo_users_are_only_in_a_debug_build(string text)
    {
        var program = File.ReadAllBytes(typeof(Maentl.Commands.MigrateCommand).Assembly.Location);
        Assert.True(Holds(program, "MigrateCommand"), "The search does not work.");
        Assert.Equal(Expected, Holds(program, text));
    }

    [Fact]
    public void Development_settings_are_only_in_a_debug_build() =>
        Assert.Equal(Expected, File.Exists(Path.Combine(AppContext.BaseDirectory, "appsettings.Development.json")));

    // Names in a program are kept as UTF-8, texts as UTF-16.
    private static bool Holds(byte[] program, string text) =>
        program.AsSpan().IndexOf(Encoding.UTF8.GetBytes(text)) >= 0 || program.AsSpan().IndexOf(Encoding.Unicode.GetBytes(text)) >= 0;
}
