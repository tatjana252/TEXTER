using System.Text.RegularExpressions;

namespace Texter.Logic.Extraction
{
    /// <param name="Code">HE1, HA3, HR4, HK4, HN6, ...</param>
    /// <param name="Group">Entities, Attributes, Relationships, Cardinalities or Modeling dilemmas.</param>
    public record Heuristic(string Code, string Group, string Text);

    /// <summary>
    /// The modeling heuristics the extraction prompt gives the LLM (its "# Heuristics" section, the single source), and
    /// the codes an element's rationale cites ("no identity outside its owner (HN6)").
    /// </summary>
    public static partial class Heuristics
    {
        public static IReadOnlyList<Heuristic> All { get; } = Parse(LlmConceptualModelExtractor.SystemPrompt);

        private static readonly Dictionary<string, Heuristic> ByCode = All.ToDictionary(h => h.Code, StringComparer.OrdinalIgnoreCase);

        public static Heuristic? Find(string code) => ByCode.GetValueOrDefault(code);

        /// <summary>The known heuristic codes a text cites, in order, without repeats.</summary>
        public static List<string> CitedIn(string? text) =>
            string.IsNullOrEmpty(text) ? new() :
            Code().Matches(text).Select(m => m.Value.ToUpperInvariant()).Where(ByCode.ContainsKey).Distinct().ToList();

        internal static List<Heuristic> Parse(string prompt)
        {
            var start = prompt.IndexOf("\n# Heuristics", StringComparison.Ordinal);
            if (start < 0) return new();
            var end = prompt.IndexOf("\n# ", start + 1, StringComparison.Ordinal);
            var section = prompt[start..(end < 0 ? prompt.Length : end)].Replace("\r\n", "\n");

            var result = new List<Heuristic>();
            var group = "";
            foreach (var block in Regex.Split(section, @"\n(?=## |H[EARKN]\d+:)"))
            {
                if (block.StartsWith("## "))
                {
                    group = Regex.Replace(block[3..].Split('\n')[0], @"\s*\(.*\)\s*$", "").Trim();
                    continue;
                }
                var m = Regex.Match(block, @"^(H[EARKN]\d+):\s*(.*)$", RegexOptions.Singleline);
                if (m.Success) result.Add(new Heuristic(m.Groups[1].Value, group, Regex.Replace(m.Groups[2].Value, @"\s+", " ").Trim()));
            }
            return result;
        }

        [GeneratedRegex(@"\bH[EARKN]\d+\b", RegexOptions.IgnoreCase)]
        private static partial Regex Code();
    }
}
