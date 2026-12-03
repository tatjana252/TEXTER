using System.Reflection;
using System.Text;
using System.Text.Json;
using Texter.Erl;
using Texter.Erl.Ddl;
using Texter.Erl.Mongo;
using Texter.Erl.Query;
using Texter.Erl.Semantics;
using Texter.Logic.Llm;

namespace Texter.Logic.Query
{
    /// <param name="Erlq">The query (the last attempt, even when it still has errors).</param>
    /// <param name="Attempts">How many times the LLM wrote the query (it fixes its own translation errors).</param>
    /// <param name="Errors">Translation errors of the last attempt; empty when the query translates.</param>
    public record AskResult(string Erlq, string Explanation, int Attempts, List<ErlSyntaxError> Errors);

    /// <summary>
    /// Step 4 in natural language: a question -> an ERLQ query. The LLM sees the model as entities, attributes and roles
    /// (the names ERLQ navigates by) and example queries of this model. Its query must pass TEXTER's own translator for
    /// the chosen store; when it does not, the LLM gets the errors back and fixes them (at most <see cref="MaxAttempts"/>).
    /// </summary>
    public class ErlqAssistant(ILlmClient llm)
    {
        public const int MaxAttempts = 3;

        private static readonly string SystemPrompt = Resource("erlq-question.system.md");
        private static readonly string Schema = Resource("erlq-question.schema.json");
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

        private sealed record Answer(string Erlq, string Explanation);

        public async Task<AskResult> AskAsync(ErldModel model, RelationalMap map, bool mongo, string question, CancellationToken ct = default)
        {
            var mongoMap = mongo ? MongoSchemaGenerator.Generate(model).Map : null;
            var basePrompt = new StringBuilder()
                .AppendLine("Model:").AppendLine(Describe(model))
                .AppendLine("Example queries of this model:")
                .AppendLine(string.Join("\n\n", ErlqExamples.For(model, map)))
                .AppendLine()
                .AppendLine(mongo ? "The query runs on MongoDB (no 'having')." : "The query runs on SQL Server.")
                .AppendLine().AppendLine("Question:").AppendLine(question)
                .ToString();

            Answer? answer = null;
            List<ErlSyntaxError> errors = new();
            for (var attempt = 1; attempt <= MaxAttempts; attempt++)
            {
                var prompt = answer is null ? basePrompt
                    : basePrompt + $"\nYour previous attempt:\n{answer.Erlq}\nIt has these errors:\n" +
                      string.Join("\n", errors.Select(e => $"line {e.Line}, column {e.Column}: {e.Message}")) + "\n";
                var raw = await llm.CompleteJsonAsync(new LlmJsonRequest(SystemPrompt, prompt, "erlq_question", Schema), ct);
                answer = JsonSerializer.Deserialize<Answer>(raw, Json) ?? throw new LlmException("Could not parse the model answer.");
                var erlq = answer.Erlq.Trim().TrimEnd(';');
                answer = answer with { Erlq = erlq };

                errors = mongoMap is not null
                    ? ErlqMongoTranslator.Translate(erlq, model, mongoMap).Errors
                    : ErlqTranslator.Translate(erlq, model, map).Errors;
                if (errors.Count == 0) return new AskResult(erlq, answer.Explanation, attempt, errors);
            }
            return new AskResult(answer!.Erlq, answer.Explanation, MaxAttempts, errors);
        }

        /// <summary>The model as ERLQ sees it: per type, its attributes and the roles to navigate by.</summary>
        public static string Describe(ErldModel model)
        {
            static string Lower(string s) => s.Length == 0 ? s : char.ToLowerInvariant(s[0]) + s[1..];
            static string Bounds(MappingDef m) => $"[{m.Lower}..{(m.Upper < 0 ? "*" : m.Upper.ToString())}]";
            static IEnumerable<TypeDef> Lineage(TypeDef t) { for (var x = t; x is not null; x = x.SubtypeOf?.Super) yield return x; }

            var sb = new StringBuilder();
            foreach (var type in model.Types)
            {
                var kind = type.Kind switch
                {
                    TypeKind.WeakEntity => "weak entity",
                    TypeKind.Aggregation => "aggregation",
                    TypeKind.Category => "category",
                    _ => "entity"
                };
                var super = type.SubtypeOf is { } s ? $", subtype of {s.Super.Name}" : "";
                sb.AppendLine($"{kind} {type.Name}{(type.DisplayName is { } d ? $" (\"{d}\")" : "")}{super}");

                var attributes = type.Attributes.Where(a => !a.IsComposite).Select(a =>
                    $"{a.Name}: {a.Type?.Name ?? "?"}{(a.Type?.IsMultivalued == true ? "[]" : "")}{(a.IsKey || a.IsPartialKey ? " (key)" : "")}{(a.IsOptional ? " (optional)" : "")}")
                    .Concat(type.Attributes.Where(a => a.IsComposite).SelectMany(a => a.Parts.Select(p => $"{a.Name}.{p.Name}: {p.Type?.Name ?? "?"}")));
                sb.AppendLine($"  attributes: {string.Join(", ", attributes)}");

                var roles = new List<string>();
                var lineage = Lineage(type).ToList();
                foreach (var r in model.Relationships)
                    foreach (var m in r.Mappings.Where(m => m.Domain == type))
                        roles.Add($"{m.Role ?? Lower(m.CoDomainName)} -> {m.CoDomainName} {Bounds(m)}");
                if (type.Relationship is { } own)
                    roles.AddRange(own.Mappings.Select(m => $"{Lower(m.Domain.Name)} -> {m.Domain.Name} [1..1]"));
                foreach (var r in model.Relationships.Where(r => r.IsAggregation))
                    foreach (var m in r.Mappings.Where(m => m.Domain == type))
                        roles.Add($"{Lower(r.Name)} -> {r.Name} (its instances) {Bounds(m)}");
                if (roles.Count > 0) sb.AppendLine($"  roles: {string.Join(", ", roles.Distinct())}");
                if (lineage.Count > 1) sb.AppendLine($"  also has the attributes and roles of {string.Join(", ", lineage.Skip(1).Select(t => t.Name))}");
            }
            return sb.ToString();
        }

        private static string Resource(string fileName)
        {
            var assembly = Assembly.GetExecutingAssembly();
            var name = assembly.GetManifestResourceNames().Single(n => n.EndsWith("." + fileName, StringComparison.Ordinal));
            using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
            return reader.ReadToEnd();
        }
    }
}
