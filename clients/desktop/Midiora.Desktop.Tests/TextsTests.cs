using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Midiora.Desktop.Core;
using Xunit;

namespace Midiora.Desktop.Tests
{
    public partial class TextsTests
    {
        [Fact]
        public void EveryText_HasItsDutch_WithTheSamePlacesToFillIn()
        {
            var used = Directory.EnumerateFiles(Path.Combine(Desktop(), "Midiora.Desktop"), "*.cs", SearchOption.AllDirectories)
                .Concat(Directory.EnumerateFiles(Path.Combine(Desktop(), "Midiora.Desktop.Core"), "*.cs", SearchOption.AllDirectories))
                .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                .SelectMany(f => Used().Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value.Replace("\\n", "\n", StringComparison.Ordinal)))
                .Distinct().ToList();

            Assert.True(used.Count > 40);
            Assert.DoesNotContain(used, t => !Texts.Nl.ContainsKey(t));
            foreach (var (english, dutch) in Texts.Nl) Assert.Equal(Places(english), Places(dutch));
        }

        [Fact]
        public void TheStatus_FitsInTheTooltip()
        {
            foreach (var status in new[] { "Paused in Midiora (My data) until {0}", "Tracking · sent {0} · {1} waiting", "Pair this computer to start" })
                Assert.True($"Midiora · {string.Format(null, Texts.Nl[status], "23:59", 1234)}".Length <= 63, status);
        }

        private static string Places(string text) => string.Join(",", Place().Matches(text).Select(m => m.Value).Distinct().Order(StringComparer.Ordinal));

        private static string Desktop([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, ".."));

        [GeneratedRegex("""\bTr\("((?:[^"\\]|\\.)*)"[,)]""", RegexOptions.None, 1000)]
        private static partial Regex Used();

        [GeneratedRegex(@"\{\d\}", RegexOptions.None, 1000)]
        private static partial Regex Place();
    }
}
