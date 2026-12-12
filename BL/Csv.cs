using System.Globalization;
using System.Text;

namespace BL
{
    /// <summary>CSV files that open well in Dutch Excel: semicolons, decimal commas, and no value that runs as a formula.</summary>
    public sealed class Csv
    {
        private static readonly CultureInfo Dutch = CultureInfo.GetCultureInfo("nl-NL");

        private readonly StringBuilder _text = new();

        public Csv(params string[] headers) => Row(headers);

        public Csv Row(params string?[] cells)
        {
            _text.AppendJoin(';', cells.Select(Cell)).Append("\r\n");
            return this;
        }

        public override string ToString() => _text.ToString();

        public static string Number(decimal value) => value.ToString("0.00", Dutch);

        /// <summary>One cell. A value Excel would take for a formula gets an apostrophe in front, so it stays text.</summary>
        public static string Cell(string? value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            if ("=+-@\t\r".Contains(value[0])) value = "'" + value;
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }
    }
}
