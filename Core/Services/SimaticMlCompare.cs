using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace TiaOpennessApp.Services
{
    /// <summary>
    /// Compares SimaticML files by meaning instead of bytes (ROADMAP B3). Two exports of the same block
    /// never have the same bytes: <c>DocumentInfo</c> holds the export time and the installed products.
    /// </summary>
    public static class SimaticMlCompare
    {
        /// <summary>
        /// Hash of the XML without <c>DocumentInfo</c> and without the block number: equal for two exports
        /// of the same block, also when one of them was renumbered.
        /// </summary>
        public static string ContentHash(string path) => Hash(Normalize(path, ignoreTexts: false));

        /// <summary>
        /// As <see cref="ContentHash"/>, also ignoring titles and comments in every language: equal when
        /// only texts differ (e.g. a project without the translations).
        /// </summary>
        public static string CodeHash(string path) => Hash(Normalize(path, ignoreTexts: true));

        public enum Result
        {
            /// <summary>Same block (apart from export time and number).</summary>
            Same,
            /// <summary>Same code; titles or comments differ.</summary>
            TextsDiffer,
            /// <summary>Different code or interface.</summary>
            Different,
        }

        public static Result Compare(string pathA, string pathB)
        {
            if (ContentHash(pathA) == ContentHash(pathB))
                return Result.Same;
            return CodeHash(pathA) == CodeHash(pathB) ? Result.TextsDiffer : Result.Different;
        }

        private static string Normalize(string path, bool ignoreTexts)
        {
            XDocument doc = XDocument.Load(path);
            XElement? root = doc.Root;
            if (root == null)
                return string.Empty;
            root.Elements().Where(e => e.Name.LocalName == "DocumentInfo").Remove();

            XElement? attributes = root.Elements().FirstOrDefault(e => e.Name.LocalName.StartsWith("SW.", StringComparison.Ordinal))?
                .Elements().FirstOrDefault(e => e.Name.LocalName == "AttributeList");
            attributes?.Elements().Where(e => e.Name.LocalName == "Number").Remove();

            if (ignoreTexts)
            {
                // Member / network comments: <Comment><MultiLanguageText Lang="..">..</MultiLanguageText></Comment>
                root.Descendants().Where(e => e.Name.LocalName == "MultiLanguageText").Remove();
                // Block / network titles and comments: <MultilingualTextItem><AttributeList><Text>..</Text>
                foreach (XElement text in root.Descendants().Where(e => e.Name.LocalName == "Text"
                             && e.Parent?.Parent?.Name.LocalName == "MultilingualTextItem").ToList())
                    text.ReplaceWith(new XElement(text.Name)); // <Text /> whatever the content
                root.Descendants().Where(e => e.Name.LocalName == "Comment" && !e.HasElements && !e.HasAttributes).Remove();
            }
            return root.ToString(SaveOptions.DisableFormatting);
        }

        private static string Hash(string text)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", string.Empty).ToLowerInvariant();
        }
    }
}
