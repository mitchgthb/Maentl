namespace Maentl.SQL.Repository
{
    /// <summary>Searching by name without the marks on letters: "cafe zoe" finds "Café Zoë", and the other way round.</summary>
    public static class SearchText
    {
        // Letter by letter: what is above each other in these two lines is the same letter.
        public const string Marked = "àáâãäåçèéêëìíîïñòóôõöùúûüýÿÀÁÂÃÄÅÇÈÉÊËÌÍÎÏÑÒÓÔÕÖÙÚÛÜÝ";
        public const string Plain = "aaaaaaceeeeiiiinooooouuuuyyAAAAAACEEEEIIIINOOOOOUUUUY";

        /// <summary>The database's own function, for use in a query: replaces each letter of <paramref name="from"/> by the one at the same place in <paramref name="to"/>.</summary>
        public static string Translate(string text, string from, string to) => throw new InvalidOperationException("Only in a database query.");

        /// <summary>The same for a word someone typed.</summary>
        public static string Fold(string word) =>
            string.Concat(word.Normalize().Select(c => Marked.IndexOf(c) is >= 0 and var at ? Plain[at] : c));
    }
}
