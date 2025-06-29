using System;
using System.Text.RegularExpressions;
using System.Web;
using System.Linq;
using System.Text;

namespace Maentl.BL.Utilities
{
    public static class HtmlUtilities
    {
        /// <summary>
        /// Converts HTML to plain text by removing tags and decoding HTML entities
        /// </summary>
        /// <param name="html">The HTML string to convert</param>
        /// <returns>A plain text version of the HTML</returns>
        public static string ConvertHtmlToPlainText(string html)
        {
            if (string.IsNullOrEmpty(html))
            {
                return string.Empty;
            }

            // First decode any HTML entities
            string decoded = HttpUtility.HtmlDecode(html);

            // Remove script and style blocks
            decoded = Regex.Replace(decoded, @"<script[^>]*>.*?</script>", string.Empty, RegexOptions.IgnoreCase | RegexOptions.Singleline);
            decoded = Regex.Replace(decoded, @"<style[^>]*>.*?</style>", string.Empty, RegexOptions.IgnoreCase | RegexOptions.Singleline);

            // Replace line breaks with spaces
            decoded = Regex.Replace(decoded, @"<br\s*/?>|<p[^>]*>", "\n", RegexOptions.IgnoreCase);

            // Replace div tags with line breaks
            decoded = Regex.Replace(decoded, @"<div[^>]*>", "\n", RegexOptions.IgnoreCase);
            decoded = Regex.Replace(decoded, @"</div>", "", RegexOptions.IgnoreCase);

            // Remove all remaining tags
            decoded = Regex.Replace(decoded, @"<[^>]*>", string.Empty);

            // Remove multiple spaces
            decoded = Regex.Replace(decoded, @"\s+", " ");

            // Replace multiple newlines with a single one
            decoded = Regex.Replace(decoded, @"(\n\s*){2,}", "\n\n");

            // Trim the result
            decoded = decoded.Trim();

            return decoded;
        }
        
        /// <summary>
        /// Checks if a string might contain HTML
        /// </summary>
        /// <param name="text">The text to check</param>
        /// <returns>True if the text likely contains HTML, false otherwise</returns>
        public static bool IsLikelyHtml(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }

            // Simple check for common HTML tags
            return Regex.IsMatch(text, @"<([\w]+)[^>]*>.*?</\1>") || 
                   Regex.IsMatch(text, @"<br\s*/?>|<hr\s*/?>|<img[^>]*>") ||
                   text.Contains("&nbsp;") || 
                   text.Contains("&lt;") || 
                   text.Contains("&gt;");
        }
    }
}
