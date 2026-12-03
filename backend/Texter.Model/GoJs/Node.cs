using System.Text.Json.Serialization;
using Texter.Model.Conceptual;

namespace Texter.Model.GoJs
{
    public class Node
    {
        [JsonPropertyName("key")]
        public string Key { get; set; } = default!;

        [JsonPropertyName("category")]
        public string Category { get; set; } = default!;

        [JsonPropertyName("text")]
        public string Text { get; set; } = default!;

        // Attribution
        [JsonPropertyName("sentenceIds")]
        public List<string> SentenceIds { get; set; } = new();

        [JsonPropertyName("spans")]
        public List<TextSpan> Spans { get; set; } = new();

        /// <summary>Facts (F1, F2, ...) the element rests on.</summary>
        [JsonPropertyName("factIds")]
        public List<string> FactIds { get; set; } = new();

        /// <summary>Facts behind the weak entity / aggregation decision.</summary>
        [JsonPropertyName("decisionFactIds")]
        public List<string> DecisionFactIds { get; set; } = new();

        [JsonPropertyName("confidence")]
        public ConfidenceCategory Confidence { get; set; }

        [JsonPropertyName("confidenceLevel")]
        public ConfidenceLevel ConfidenceLevel { get; set; }

        [JsonPropertyName("rationale")]
        public string Rationale { get; set; } = string.Empty;

        /// <summary>Chat messages of the modeler that added or changed the element.</summary>
        [JsonPropertyName("chatIds")]
        public List<string> ChatIds { get; set; } = new();

        /// <summary>Merged runs: in how many of the <see cref="Runs"/> runs the element was found.</summary>
        [JsonPropertyName("support")]
        public int? Support { get; set; }

        [JsonPropertyName("runs")]
        public int? Runs { get; set; }

        // Attribute
        [JsonPropertyName("isIdentifier")]
        public bool IsIdentifier { get; set; }

        [JsonPropertyName("type")]
        public string? Type { get; set; }
    }
}
