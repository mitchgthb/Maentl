namespace Maentl.SQL.Repository
{
    /// <summary>Searching by name without the marks on letters: "cafe zoe" finds "Café Zoë", and the other way round.</summary>
    public static class SearchText
    {
        // Letter by letter: what is above each other in these two lines is the same letter.
        public const string Marked = "àáâãäåçèéêëìíîïñòóôõöùúûüýÿÀÁÂÃÄÅÇÈÉÊËÌÍÎÏÑÒÓÔÕÖÙÚÛÜÝ";
        public const string Plain = "aaaaaaceeeeiiiinooooouuuuyyAAAAAACEEEEIIIINOOOOOUUUUY";

        /// <summary>
        /// The column next to a "Name" with that name in small letters without marks. The database fills it in when the name
        /// changes; working it out again for every row at every search kept it busy with nothing else.
        /// </summary>
        public const string Column = "SearchName";

        internal static readonly string ColumnSql = $"lower(translate(\"Name\", '{Marked}', '{Plain}'))";

        /// <summary>The same for a word someone typed.</summary>
        public static string Fold(string word) =>
            string.Concat(word.Normalize().Select(c => Marked.IndexOf(c) is >= 0 and var at ? Plain[at] : c)).ToLowerInvariant();
    }
}
