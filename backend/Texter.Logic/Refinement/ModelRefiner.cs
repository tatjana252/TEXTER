using System.Reflection;
using System.Text;
using System.Text.Json;
using Texter.Logic.Erld;
using Texter.Logic.Extraction;
using Texter.Logic.Llm;
using Texter.Model.Conceptual;
using Texter.Model.Traceability;

namespace Texter.Logic.Refinement
{
    /// <param name="Role">user (the modeler) or assistant (the LLM's reply, with what it changed).</param>
    public record ChatMessage(string Role, string Text, string? Id = null);

    /// <param name="MessageId">C1, C2, ...: the id of the modeler's message the changes are attributed to.</param>
    /// <param name="Model">The model with the changes applied – a proposal until the modeler accepts it.</param>
    public record RefineResult(string MessageId, string Reply, List<ModelOperation> Operations, ConceptualModel Model,
        List<ModelChange> Changes, List<string> Errors);

    /// <summary>
    /// The modeler steers the model in a chat: the LLM turns a message into model operations, which
    /// <see cref="ModelEditor"/> applies to a copy. The LLM sees the model, the requirements and the conversation,
    /// but does not rewrite the model, so whatever it does not name keeps its attribution.
    /// </summary>
    public class ModelRefiner(ILlmClient llm)
    {
        private static readonly string SystemPrompt = Resource("model-refinement.system.md");
        private static readonly string Schema = Resource("model-refinement.schema.json");
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

        private sealed record Answer(string Reply, List<ModelOperation> Operations);

        public async Task<RefineResult> RefineAsync(ConceptualModel model, IReadOnlyList<Sentence> sentences,
            IReadOnlyList<ChatMessage> history, string message, string? focus = null, CancellationToken ct = default)
        {
            var messageId = $"C{history.Count(m => m.Role == "user") + 1}";
            var prompt = new StringBuilder();
            prompt.AppendLine("Requirements:");
            foreach (var s in sentences) prompt.AppendLine($"[{s.Id}] {s.Text}");
            prompt.AppendLine().AppendLine("Current model:").AppendLine(Describe(model));
            prompt.AppendLine("Why the model is as it is (facts read from the requirements, then per element: basis, cited facts, rationale):")
                .AppendLine(Reasons(model));
            prompt.AppendLine("Modeling heuristics the extraction followed (rationales cite them by code):");
            foreach (var h in Heuristics.All) prompt.AppendLine($"{h.Code} ({h.Group}): {h.Text}");
            prompt.AppendLine();
            if (history.Count > 0)
            {
                prompt.AppendLine("Conversation so far:");
                foreach (var m in history) prompt.AppendLine($"{(m.Role == "user" ? "Modeler" : "You")}: {m.Text}");
                prompt.AppendLine();
            }
            if (!string.IsNullOrWhiteSpace(focus))
                prompt.AppendLine($"The modeler has selected {focus} on the diagram (\"this\" in the message most likely means it).").AppendLine();
            prompt.AppendLine("New message of the modeler:").AppendLine(message);

            var answer = await llm.CompleteJsonAsync(new LlmJsonRequest(SystemPrompt, prompt.ToString(), "model_refinement", Schema), ct);
            var parsed = JsonSerializer.Deserialize<Answer>(answer, Json) ?? throw new LlmException("Could not parse the model answer.");
            var edit = ModelEditor.Apply(model, parsed.Operations, messageId);
            // The model does not reliably answer a Cyrillic message in Cyrillic; element names stay as in the model.
            if (SerbianScript.IsCyrillic(message) && !SerbianScript.IsCyrillic(parsed.Reply))
                parsed = parsed with { Reply = SerbianScript.ToCyrillic(parsed.Reply, model.AllElements().Select(e => e.Name).Concat(edit.Model.AllElements().Select(e => e.Name))) };
            return new RefineResult(messageId, parsed.Reply, parsed.Operations, edit.Model, edit.Changes, edit.Errors);
        }

        /// <summary>The model as compact text: what the LLM needs to name elements and see their structure.</summary>
        public static string Describe(ConceptualModel model)
        {
            var names = NamesById(model);
            string Attrs(IEnumerable<Model.Conceptual.Attribute> attributes) => string.Join(", ", attributes.Select(a =>
                $"{(a.IsIdentifier ? "#" : "")}{a.Name}: {a.Type}{(a.Length is { } l ? $"({l})" : "")}{(a.IsMultivalued ? "[]" : "")}{(a.IsOptional ? " optional" : "")}"));

            var sb = new StringBuilder();
            foreach (var e in model.Entities)
                sb.AppendLine($"{(e.Kind == EntityKind.Weak ? "weak entity" : "entity")} {e.Name}{(e.DisplayName is { } d ? $" (\"{d}\")" : "")}: {Attrs(e.Attributes)}");
            foreach (var r in model.Relationships)
            {
                var kind = r.IsAggregation ? "aggregation" : r.IsWeak ? "identifying relationship" : "relationship";
                var a = names.GetValueOrDefault(r.Mapping1.DomainEntityId, "?");
                var b = names.GetValueOrDefault(r.Mapping2.DomainEntityId, "?");
                sb.Append($"{kind} {r.Name}{(r.DisplayName is { } d ? $" (\"{d}\")" : "")}: {a} => {b} {r.Mapping1}, {b} => {a} {r.Mapping2}");
                sb.AppendLine(r.Attributes.Count > 0 ? $"; attributes: {Attrs(r.Attributes)}" : "");
            }
            foreach (var g in model.Generalizations)
                sb.AppendLine($"specialization of {names.GetValueOrDefault(g.SuperEntityId, "?")} ({(g.IsDisjoint ? "disjoint" : "overlapping")}, {(g.IsTotal ? "total" : "partial")}): {string.Join(", ", g.SubEntityIds.Select(id => names.GetValueOrDefault(id, "?")))}");
            return sb.ToString();
        }

        /// <summary>The facts and, per element, why it is there: what the LLM needs to explain the model.</summary>
        public static string Reasons(ConceptualModel model)
        {
            var names = NamesById(model);
            var sb = new StringBuilder();
            foreach (var f in model.Facts)
                sb.AppendLine($"{f.Id} [{string.Join(",", f.SentenceIds)}] {f.Statement}");
            void Line(string label, ModelElement e)
            {
                var parts = new List<string> { e.Confidence.ToString().ToLowerInvariant() };
                if (e.FactIds.Count > 0) parts.Add("facts " + string.Join(",", e.FactIds));
                if (e.SentenceIds.Count > 0) parts.Add("sentences " + string.Join(",", e.SentenceIds));
                if (e.Support is { } s && e.Runs is { } n && n > 1) parts.Add($"found in {s} of {n} runs");
                if (Heuristics.CitedIn(e.Rationale) is { Count: > 0 } codes) parts.Add("heuristics " + string.Join(",", codes));
                if (e.ChatMessageIds.Count > 0) parts.Add("changed in chat " + string.Join(",", e.ChatMessageIds));
                sb.AppendLine($"- {label}: {string.Join("; ", parts)}{(string.IsNullOrWhiteSpace(e.Rationale) ? "" : " – " + e.Rationale)}");
            }
            foreach (var e in model.Entities)
            {
                Line(e.Name, e);
                foreach (var a in e.Attributes) Line($"{e.Name}.{a.Name}", a);
            }
            foreach (var r in model.Relationships)
            {
                Line(r.Name, r);
                foreach (var a in r.Attributes) Line($"{r.Name}.{a.Name}", a);
            }
            foreach (var g in model.Generalizations)
                Line($"specialization of {names.GetValueOrDefault(g.SuperEntityId, "?")}", g);
            return sb.ToString();
        }

        /// <summary>Entity and relationship (aggregation) names by id: what mappings and specializations refer to.</summary>
        private static Dictionary<string, string> NamesById(ConceptualModel model) =>
            model.Entities.Select(e => (e.Id, e.Name)).Concat(model.Relationships.Select(r => (r.Id, r.Name)))
                .GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.First().Name);

        private static string Resource(string fileName)
        {
            var assembly = Assembly.GetExecutingAssembly();
            var name = assembly.GetManifestResourceNames().Single(n => n.EndsWith("." + fileName, StringComparison.Ordinal));
            using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
            return reader.ReadToEnd();
        }
    }
}
