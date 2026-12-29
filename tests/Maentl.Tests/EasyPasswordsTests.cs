using System.Diagnostics;
using Maentl.Auth;

namespace Maentl.Tests;

/// <summary>Which first passwords are refused because everybody tries them, and which are not.</summary>
public sealed class EasyPasswordsTests
{
    private static readonly string?[] Own = ["Wilhelmina Oosterbeek", "w.oosterbeek@jansen-tax.nl", "Jansen Belastingadvies", null];

    [Theory]
    [InlineData("Welkom123456")]
    [InlineData("welkom01welkom01")]
    [InlineData("W3lk0m!2026!")]
    [InlineData("Wachtwoord2026!")]
    [InlineData("P@ssw0rd1234")]
    [InlineData("P@$$w0rd2026")]
    [InlineData("Zomer2026!Zomer")]
    [InlineData("Belastingdienst1")]
    [InlineData("qwertyuiop12")]
    [InlineData("1qaz2wsx3edc")]
    [InlineData("abcdefghijkl")]
    [InlineData("lkjhgfdsa123")]
    [InlineData("123456789012")]
    [InlineData("482915730264")] // digits only: too few possibilities
    [InlineData("abcabcabcabc")]
    [InlineData("Aa1!Aa1!Aa1!")]
    [InlineData("aaaaaaaabcde")]
    [InlineData("Oosterbeek2026")]
    [InlineData("WilhelminaOosterbeek!")]
    [InlineData("jansen-tax-2026")]
    [InlineData("Midiora12345")]
    [InlineData("            ")]
    public void Easy(string password) => Assert.True(EasyPasswords.IsEasy(password, Own));

    [Theory]
    [InlineData("fiets lantaarn 7 koffie")]
    [InlineData("correct horse battery staple")]
    [InlineData("KoffieMetHavermelk")]
    [InlineData("x7Kq9-2mPz4L")]
    [InlineData("Vq!8rT#2wLp$")]
    [InlineData("mijn hond eet geen sokken")]
    [InlineData("a-first-password-of-my-own")]
    public void Fine(string password) => Assert.False(EasyPasswords.IsEasy(password, Own));

    [Fact]
    public void The_longest_password_costs_no_time()
    {
        var watch = Stopwatch.StartNew();
        foreach (var text in new[] { new string('a', 512), string.Concat(Enumerable.Repeat("ab", 256)), new string('1', 512) })
            Assert.True(EasyPasswords.IsEasy(text, Own));
        Assert.True(watch.ElapsedMilliseconds < 500, $"{watch.ElapsedMilliseconds} ms");
    }
}
