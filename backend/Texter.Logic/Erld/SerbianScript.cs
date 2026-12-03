using System.Text;
using System.Text.RegularExpressions;

namespace Texter.Logic.Erld
{
    /// <summary>Serbian Latin -> Cyrillic transliteration, for texts and replies written in Cyrillic.</summary>
    public static partial class SerbianScript
    {
        private static readonly (string Latin, string Cyrillic)[] Pairs =
        [
            ("Lj", "Љ"), ("LJ", "Љ"), ("lj", "љ"), ("Nj", "Њ"), ("NJ", "Њ"), ("nj", "њ"), ("Dž", "Џ"), ("DŽ", "Џ"), ("dž", "џ"),
            ("A", "А"), ("B", "Б"), ("V", "В"), ("G", "Г"), ("D", "Д"), ("Đ", "Ђ"), ("E", "Е"), ("Ž", "Ж"), ("Z", "З"), ("I", "И"),
            ("J", "Ј"), ("K", "К"), ("L", "Л"), ("M", "М"), ("N", "Н"), ("O", "О"), ("P", "П"), ("R", "Р"), ("S", "С"), ("T", "Т"),
            ("Ć", "Ћ"), ("U", "У"), ("F", "Ф"), ("H", "Х"), ("C", "Ц"), ("Č", "Ч"), ("Š", "Ш"),
            ("a", "а"), ("b", "б"), ("v", "в"), ("g", "г"), ("d", "д"), ("đ", "ђ"), ("e", "е"), ("ž", "ж"), ("z", "з"), ("i", "и"),
            ("j", "ј"), ("k", "к"), ("l", "л"), ("m", "м"), ("n", "н"), ("o", "о"), ("p", "п"), ("r", "р"), ("s", "с"), ("t", "т"),
            ("ć", "ћ"), ("u", "у"), ("f", "ф"), ("h", "х"), ("c", "ц"), ("č", "ч"), ("š", "ш")
        ];

        /// <summary>True when the text has more Cyrillic than Latin letters.</summary>
        public static bool IsCyrillic(string text) =>
            text.Count(c => c is >= 'Ѐ' and <= 'ӿ') > text.Count(c => char.IsLetter(c) && c < 'Ѐ');

        /// <summary>Transliterates the whole string.</summary>
        public static string ToCyrillic(string latin)
        {
            var sb = new StringBuilder();
            for (var i = 0; i < latin.Length;)
            {
                var pair = Pairs.FirstOrDefault(p => string.CompareOrdinal(latin, i, p.Latin, 0, p.Latin.Length) == 0);
                if (pair.Latin is null) sb.Append(latin[i++]);
                else
                {
                    sb.Append(pair.Cyrillic);
                    i += pair.Latin.Length;
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// Transliterates a reply but keeps what must stay as written: quotes ("…", „…”), the given names (model elements),
        /// code-like words (camelCase, PascalCase) and ids such as S7, F10, C2, and the M of (0,M).
        /// </summary>
        public static string ToCyrillic(string latin, IEnumerable<string> keep)
        {
            var names = new HashSet<string>(keep, StringComparer.OrdinalIgnoreCase);
            return Token().Replace(latin, m =>
            {
                var t = m.Value;
                if (t[0] is '"' or '„' or '“') return t;
                if (names.Contains(t) || CodeLike().IsMatch(t) || t is "M" or "N") return t;
                return ToCyrillic(t);
            });
        }

        [GeneratedRegex(@"""[^""]*""|„[^”“]*[”“]|“[^”]*”|[\p{L}\p{N}_]+")]
        private static partial Regex Token();

        [GeneratedRegex(@"^(\p{Ll}+\p{Lu}|\p{Lu}\p{Ll}*\p{Lu}|[A-Z]{1,2}\d|\d)[\p{L}\p{N}_.]*$|_")]
        private static partial Regex CodeLike();
    }
}
