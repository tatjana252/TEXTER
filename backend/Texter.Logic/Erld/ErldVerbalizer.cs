using System.Text;
using System.Text.RegularExpressions;
using Texter.Erl.Semantics;
using Texter.Model.Conceptual;
using Texter.Model.Traceability;
using Attribute = Texter.Model.Conceptual.Attribute;

namespace Texter.Logic.Erld
{
    /// <param name="Id">S21, S22, ... – numbered after the sentences of the requirements.</param>
    /// <param name="Elements">Names of the elements the sentence describes.</param>
    public record AddedSentence(string Id, string Text, List<string> Elements);

    /// <param name="Code">The ERLD with @source(Sn) @confidence(edited) on the described elements.</param>
    /// <param name="Text">The requirements with the new sentences appended.</param>
    /// <param name="Sentences">All sentences, the new ones included (positions in the new text).</param>
    public record VerbalizeResult(string Code, string Text, List<Sentence> Sentences, List<AddedSentence> Added);

    /// <summary>
    /// The text follows the model: every element added or changed in ERLD (step 2) is described by a template
    /// sentence appended to the requirements, and the element gets @source on it – so it is traceable again, and
    /// stays marked as the modeler's (@confidence(edited)). No LLM: the sentences are predictable and reproducible.
    /// </summary>
    public static partial class ErldVerbalizer
    {
        public static VerbalizeResult Verbalize(string code, ConceptualModel? extracted, IReadOnlyList<Sentence> sentences, string text)
        {
            var analysis = ErldModelBuilder.Analyze(code);
            if (!analysis.Succeeded) throw new ArgumentException("The ERLD has errors; fix them first.");

            var sources = new Dictionary<ModelElement, ErldElement>(ReferenceEqualityComparer.Instance);
            var model = ErldToConceptual.Convert(analysis.Model!, extracted, sentences, sources);
            var phrases = Phrases.For(text);
            var names = model.Entities.Select(e => ((ModelElement)e, Display(e.DisplayName, e.Name)))
                .Concat(model.Relationships.Where(r => r.IsAggregation).Select(r => ((ModelElement)r, Display(r.DisplayName, r.Name))))
                .ToDictionary(x => x.Item1.Id, x => x.Item2);

            // Elements to describe: added or changed in ERLD, and not described yet (their annotations say "edited").
            bool Pending(ModelElement e) =>
                e.ConfidenceLevel == ConfidenceLevel.Edited && sources.TryGetValue(e, out var d)
                && !(d.Annotations.TryGetValue("confidence", out var c) && c.Any(v => v.Equals("edited", StringComparison.OrdinalIgnoreCase)));

            var drafts = new List<(string Text, List<ModelElement> Elements)>();

            foreach (var entity in model.Entities)
            {
                var newAttributes = entity.Attributes.Where(Pending).ToList();
                if (Pending(entity))
                {
                    var owner = model.Relationships.FirstOrDefault(r => r.IsWeak && r.Mapping2.DomainEntityId == entity.Id
                        || r.IsWeak && r.Mapping1.DomainEntityId == entity.Id);
                    var ownerName = owner is null ? null
                        : names.GetValueOrDefault(owner.Mapping1.DomainEntityId == entity.Id ? owner.Mapping2.DomainEntityId : owner.Mapping1.DomainEntityId);
                    drafts.Add((phrases.Entity(names[entity.Id], entity, ownerName), [entity, .. newAttributes]));
                }
                else if (newAttributes.Count > 0)
                    drafts.Add((phrases.MoreAttributes(names[entity.Id], newAttributes), [.. newAttributes]));
            }

            foreach (var relationship in model.Relationships)
            {
                var newAttributes = relationship.Attributes.Where(Pending).ToList();
                if (Pending(relationship))
                {
                    var d1 = names.GetValueOrDefault(relationship.Mapping1.DomainEntityId, "?");
                    var d2 = names.GetValueOrDefault(relationship.Mapping2.DomainEntityId, "?");
                    drafts.Add((phrases.Relationship(relationship, d1, d2), [relationship, .. newAttributes]));
                }
                else if (newAttributes.Count > 0)
                    drafts.Add((phrases.MoreAttributes(names[relationship.Id], newAttributes), [.. newAttributes]));
            }

            foreach (var generalization in model.Generalizations.Where(Pending))
            {
                var subs = generalization.SubEntityIds.Select(id => names.GetValueOrDefault(id, "?")).ToList();
                drafts.Add((phrases.Specialization(names.GetValueOrDefault(generalization.SuperEntityId, "?"), subs, generalization), [generalization]));
            }

            // Sentences appended to the text, numbered after the existing ones.
            var next = sentences.Select(s => SentenceNumber().Match(s.Id)).Where(m => m.Success).Select(m => int.Parse(m.Groups[1].Value)).DefaultIfEmpty(0).Max() + 1;
            var newText = new StringBuilder(text.TrimEnd());
            var all = sentences.ToList();
            var added = new List<AddedSentence>();
            var annotate = new List<(ErldElement Declaration, string SentenceId)>();
            foreach (var (sentence, elements) in drafts)
            {
                var id = $"S{next++}";
                newText.Append(newText.Length == 0 ? "" : "\n");
                all.Add(new Sentence { Id = id, Text = sentence, Start = newText.Length, Length = sentence.Length });
                newText.Append(sentence);
                added.Add(new AddedSentence(id, sentence, elements.Select(e => e.Name).ToList()));
                annotate.AddRange(elements.Select(e => (sources[e], id)));
            }

            return new VerbalizeResult(Annotate(code, annotate), newText.ToString(), all, added);
        }

        /// <summary>Writes @source(...) @confidence(edited) on the declarations, replacing their source / confidence.</summary>
        private static string Annotate(string code, List<(ErldElement Declaration, string SentenceId)> annotate)
        {
            var lineStarts = new List<int> { 0 };
            for (var i = 0; i < code.Length; i++) if (code[i] == '\n') lineStarts.Add(i + 1);

            var edits = new List<(int Start, int End, string Text)>();
            foreach (var group in annotate.GroupBy(a => a.Declaration, ReferenceEqualityComparer.Instance))
            {
                var declaration = (ErldElement)group.Key!;
                var a = declaration.Annotations;
                var sourceIds = (a.TryGetValue("source", out var existing) ? existing : new List<string>())
                    .Concat(group.Select(g => g.SentenceId)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                var others = a.Where(kv => !kv.Key.Equals("source", StringComparison.OrdinalIgnoreCase) && !kv.Key.Equals("confidence", StringComparison.OrdinalIgnoreCase))
                    .Select(kv => kv.Value.Count == 0 ? $"@{kv.Key}" : $"@{kv.Key}({string.Join(", ", kv.Value)})");
                var annotations = string.Join(" ", others.Append($"@source({string.Join(", ", sourceIds)})").Append("@confidence(edited)"));

                if (a.Start >= 0) edits.Add((a.Start, a.End + 1, annotations));
                else
                {
                    var at = lineStarts[declaration.Pos.Line - 1] + declaration.Pos.Column - 1;
                    edits.Add((at, at, annotations + " "));
                }
            }

            var result = new StringBuilder(code);
            foreach (var (start, end, text) in edits.OrderByDescending(e => e.Start))
                result.Remove(start, end - start).Insert(start, text);
            return result.ToString();
        }

        [GeneratedRegex(@"^S(\d+)$", RegexOptions.IgnoreCase)]
        private static partial Regex SentenceNumber();

        [GeneratedRegex(@"(?<=\p{Ll})(?=\p{Lu})")]
        private static partial Regex CamelBoundary();

        /// <summary>"copyNumber" -> "copy number"; display names are used as written.</summary>
        private static string Display(string? displayName, string name) =>
            !string.IsNullOrWhiteSpace(displayName) ? displayName! : CamelBoundary().Replace(name, " ").Replace('_', ' ');

        private static string Words(string name) => CamelBoundary().Replace(name, " ").Replace('_', ' ').ToLowerInvariant();

        /// <summary>Sentence templates in the language of the requirements (Serbian Latin / Cyrillic, or English).</summary>
        private abstract class Phrases
        {
            public static Phrases For(string text)
            {
                var cyrillic = text.Count(c => c is >= 'Ѐ' and <= 'ӿ');
                var latin = text.Count(char.IsAsciiLetter);
                if (cyrillic > latin) return new Cyrillic();
                return SerbianWords().Matches(text).Count >= 3 || text.Any(c => "čćžšđČĆŽŠĐ".Contains(c)) ? new Serbian() : new English();
            }

            public abstract string Entity(string name, Entity entity, string? owner);
            public abstract string MoreAttributes(string owner, List<Attribute> attributes);
            public abstract string Relationship(Relationship relationship, string domain1, string domain2);
            public abstract string Specialization(string super, List<string> subs, Generalization generalization);

            protected static string List(IEnumerable<string> items, string and)
            {
                var list = items.ToList();
                return list.Count <= 1 ? string.Concat(list) : $"{string.Join(", ", list[..^1])} {and} {list[^1]}";
            }

            protected static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
        }

        [GeneratedRegex(@"\b(je|su|i|se|ima|imaju|za|od|na|svaki|svaka|može)\b", RegexOptions.IgnoreCase)]
        private static partial Regex SerbianWords();

        /// <summary>
        /// Serbian templates that need no declension or gender agreement: names stay in the nominative after
        /// "objekat", "atribut", "veza" ("Evidentira se objekat tok podataka.").
        /// </summary>
        private class Serbian : Phrases
        {
            public override string Entity(string name, Entity entity, string? owner)
            {
                var attributes = entity.Attributes.Where(a => !a.IsIdentifier).Select(Attr).ToList();
                var keys = entity.Attributes.Where(a => a.IsIdentifier).Select(a => Words(a.Name)).ToList();
                var sb = new StringBuilder();
                sb.Append(owner is null
                    ? $"Evidentira se objekat {name}."
                    : $"Objekat {name} je slab: postoji samo u okviru objekta {owner}.");
                if (keys.Count > 0)
                    sb.Append(owner is null
                        ? $" Objekat {name} se identifikuje {Attrs(keys.Count)} {List(keys, "i")}."
                        : $" U okviru vlasnika razlikuje se po {(keys.Count == 1 ? "atributu" : "atributima")} {List(keys, "i")}.");
                if (attributes.Count > 0) sb.Append($" Objekat {name} ima {(attributes.Count == 1 ? "atribut" : "atribute")} {List(attributes, "i")}.");
                return sb.ToString();
            }

            public override string MoreAttributes(string owner, List<Attribute> attributes) =>
                $"Objekat {owner} ima i {(attributes.Count == 1 ? "atribut" : "atribute")} {List(attributes.Select(Attr), "i")}.";

            public override string Relationship(Relationship r, string d1, string d2)
            {
                var name = string.IsNullOrWhiteSpace(r.DisplayName) ? Words(r.Name) : r.DisplayName;
                var kind = r.IsAggregation ? "Agregacija" : r.IsWeak ? "Identifikaciona veza" : "Veza";
                var sentence = $"{kind} „{name}” povezuje objekte {d1} i {d2}; " +
                    $"preslikavanje {d1} → {d2} je {Bounds(r.Mapping1)}, a {d2} → {d1} je {Bounds(r.Mapping2)}.";
                if (r.IsAggregation && r.Attributes.Count > 0)
                    sentence += $" Za svaki par evidentiraju se atributi {List(r.Attributes.Select(Attr), "i")}.";
                return sentence;
            }

            public override string Specialization(string super, List<string> subs, Generalization g) =>
                $"Objekti {List(subs, "i")} su podtipovi objekta {super}; specijalizacija je " +
                (g.IsDisjoint ? "ekskluzivna" : "neekskluzivna") + " i " + (g.IsTotal ? "totalna." : "parcijalna.");

            private static string Attrs(int count) => count == 1 ? "atributom" : "atributima";

            private static string Attr(Attribute a) =>
                Words(a.Name) + (a.IsMultivalued ? " (više vrednosti)" : "") + (a.IsOptional ? " (nije obavezan)" : "");

            private static string Bounds(Mapping m) =>
                $"({m.LowerBound}, {(m.UpperBound == Mapping.Many ? "M" : m.UpperBound.ToString())})";
        }

        /// <summary>The Serbian templates, transliterated.</summary>
        private sealed class Cyrillic : Serbian
        {
            public override string Entity(string name, Entity entity, string? owner) => ToCyrillic(base.Entity(name, entity, owner));
            public override string MoreAttributes(string owner, List<Attribute> attributes) => ToCyrillic(base.MoreAttributes(owner, attributes));
            public override string Relationship(Relationship r, string d1, string d2) => ToCyrillic(base.Relationship(r, d1, d2));
            public override string Specialization(string super, List<string> subs, Generalization g) => ToCyrillic(base.Specialization(super, subs, g));

            private static string ToCyrillic(string latin) => SerbianScript.ToCyrillic(latin);
        }

        private sealed class English : Phrases
        {
            public override string Entity(string name, Entity entity, string? owner)
            {
                var attributes = entity.Attributes.Where(a => !a.IsIdentifier).Select(Attr).ToList();
                var keys = entity.Attributes.Where(a => a.IsIdentifier).Select(a => Words(a.Name)).ToList();
                var sb = new StringBuilder();
                sb.Append(owner is null ? $"The system keeps track of {Plural(Words(name))}." : $"A {Words(name)} exists only within its {Words(owner)}.");
                if (keys.Count > 0) sb.Append(owner is null ? $" A {Words(name)} is identified by its {List(keys, "and")}." : $" Within a {Words(owner)} it is told apart by its {List(keys, "and")}.");
                if (attributes.Count > 0) sb.Append($" A {Words(name)} has {List(attributes, "and")}.");
                return sb.ToString();
            }

            public override string MoreAttributes(string owner, List<Attribute> attributes) =>
                $"A {Words(owner)} also has {List(attributes.Select(Attr), "and")}.";

            public override string Relationship(Relationship r, string d1, string d2)
            {
                var (a, b) = (Words(d1), Words(d2));
                var sentence = $"Each {a} is linked ({(string.IsNullOrWhiteSpace(r.DisplayName) ? Words(r.Name) : r.DisplayName)}) to {Bounds(r.Mapping1)} {Noun(b, r.Mapping1)}, and each {b} to {Bounds(r.Mapping2)} {Noun(a, r.Mapping2)}.";
                if (r.IsAggregation && r.Attributes.Count > 0)
                    sentence += $" For each pair of {a} and {b} the system records {List(r.Attributes.Select(Attr), "and")}.";
                return sentence;
            }

            public override string Specialization(string super, List<string> subs, Generalization g) =>
                $"{Capitalize(List(subs.Select(Words), "and"))} are kinds of {Words(super)}; a {Words(super)} " +
                (g.IsDisjoint ? "is at most one of them" : "can be several of them at once") +
                (g.IsTotal ? " and must be one of them." : ", or none.");

            private static string Attr(Attribute a) =>
                Words(a.Name) + (a.IsMultivalued ? " (several values)" : "") + (a.IsOptional ? " (optional)" : "");

            /// <summary>Plural after "any number of", "one or more", ...: book -> books, category -> categories.</summary>
            private static string Noun(string noun, Mapping m) => m.UpperBound == 1 ? noun : Plural(noun);

            private static string Plural(string noun)
            {
                if (noun.EndsWith('y') && noun.Length > 1 && !"aeiou".Contains(noun[^2])) return noun[..^1] + "ies";
                return noun.EndsWith('s') || noun.EndsWith('x') || noun.EndsWith("ch") || noun.EndsWith("sh") ? noun + "es" : noun + "s";
            }

            private static string Bounds(Mapping m) => (m.LowerBound, m.UpperBound) switch
            {
                (0, 1) => "at most one",
                (1, 1) => "exactly one",
                (0, Mapping.Many) => "any number of",
                (1, Mapping.Many) => "one or more",
                (var lo, Mapping.Many) => $"at least {lo}",
                (var lo, var hi) => $"{lo} to {hi}"
            };
        }
    }
}
