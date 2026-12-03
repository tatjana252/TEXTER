using Texter.Erl.Semantics;
using Texter.Model.Conceptual;
using Texter.Model.Traceability;
using Attribute = Texter.Model.Conceptual.Attribute;

namespace Texter.Logic.Erld
{
    /// <summary>
    /// The way back from step 2: (edited) ERLD -> conceptual model, so the diagram can be drawn from the ERLD.
    /// An element is matched to the element of the extracted model with the same name and kind:
    /// <list type="bullet">
    /// <item>unchanged, with the same @source / @confidence: it keeps its full attribution (facts, rationale);</item>
    /// <item>with other annotations: the attribution the annotations give (sentences, confidence category);</item>
    /// <item>without annotations (added in ERLD), or with other bounds: <see cref="ConfidenceCategory.Edited"/>.</item>
    /// </list>
    /// </summary>
    public static class ErldToConceptual
    {
        /// <param name="sources">When given, receives the ERLD declaration of every element of the result.</param>
        public static ConceptualModel Convert(ErldModel erld, ConceptualModel? extracted, IReadOnlyList<Sentence>? sentences,
            IDictionary<ModelElement, ErldElement>? sources = null)
        {
            var original = new Index(extracted);
            var spans = (sentences ?? []).ToDictionary(s => s.Id, s => new TextSpan(s.Start, s.Length), StringComparer.OrdinalIgnoreCase);
            var model = new ConceptualModel { Facts = extracted?.Facts ?? new() };
            var ids = new Dictionary<TypeDef, string>();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string IdFor(string kind, string name, ModelElement? match)
            {
                var id = match?.Id is { } existing && used.Add(existing) ? existing : null;
                if (id is not null) return id;
                // Not in the extracted model: a stable id from the name, so a saved layout still finds the node.
                var baseId = $"{kind}:{name}";
                id = baseId;
                for (var i = 2; !used.Add(id); i++) id = $"{baseId}#{i}";
                return id;
            }

            // Entities (and categories, drawn as entities).
            foreach (var type in erld.Types.Where(t => t.Kind != TypeKind.Aggregation))
            {
                var match = original.Entity(type.Name);
                var entity = new Entity
                {
                    Id = IdFor("entity", type.Name, match),
                    Name = type.Name,
                    DisplayName = type.DisplayName,
                    Kind = type.Kind == TypeKind.WeakEntity ? EntityKind.Weak : EntityKind.Normal,
                    WeakFactIds = match?.WeakFactIds ?? new()
                };
                Attribute(entity, type.Annotations, match, spans, changed: match is not null && match.Kind != entity.Kind);
                entity.Attributes = type.Attributes.Select(a => AttributeOf(a, type.Name, match?.Attributes, spans, sources)).ToList();
                sources?.Add(entity, type);
                ids[type] = entity.Id;
                model.Entities.Add(entity);
            }

            // Aggregations first: other relationships may end at them.
            var relationships = erld.Relationships.OrderBy(r => r.IsAggregation ? 0 : 1).ToList();
            foreach (var r in relationships.Where(r => r.IsAggregation))
            {
                var match = original.Relationship(r.Name);
                ids[r.Aggregation!] = IdFor("aggregation", r.Name, match);
            }

            foreach (var r in relationships)
            {
                var match = original.Relationship(r.Name);
                var id = r.IsAggregation ? ids[r.Aggregation!] : IdFor("relationship", r.Name, match);
                if (!ids.TryGetValue(r.Mapping1.Domain, out var d1) || !ids.TryGetValue(r.Mapping2.Domain, out var d2)) continue;

                var relationship = new Relationship
                {
                    Id = id,
                    Name = r.Name,
                    DisplayName = r.DisplayName,
                    IsWeak = r.IsIdentifying,
                    IsAggregation = r.IsAggregation,
                    AggregationFactIds = match?.AggregationFactIds ?? new(),
                    Mapping1 = MappingOf(r.Mapping1, d1, d2),
                    Mapping2 = MappingOf(r.Mapping2, d2, d1)
                };
                var changed = match is not null && (match.IsWeak != relationship.IsWeak || match.IsAggregation != relationship.IsAggregation
                    || !SameBounds(match, relationship));
                Attribute(relationship, r.Annotations, match, spans, changed);
                if (r.Aggregation is { } aggregation)
                    relationship.Attributes = aggregation.Attributes.Select(a => AttributeOf(a, r.Name, match?.Attributes, spans, sources)).ToList();
                // The annotations of an aggregation are on its declaration, read into its relationship.
                sources?.Add(relationship, r);
                model.Relationships.Add(relationship);
            }

            foreach (var s in erld.Specializations)
            {
                if (!ids.TryGetValue(s.Super, out var superId)) continue;
                var match = original.Generalization(s.Super.Name);
                var generalization = new Generalization
                {
                    Id = IdFor("specialization", s.Super.Name, match),
                    Name = "IS-A",
                    SuperEntityId = superId,
                    SubEntityIds = s.Subtypes.Where(t => ids.ContainsKey(t.Type)).Select(t => ids[t.Type]).ToList(),
                    IsDisjoint = s.IsDisjoint,
                    IsTotal = s.IsTotal
                };
                var changed = match is not null && (match.IsDisjoint != s.IsDisjoint || match.IsTotal != s.IsTotal
                    || match.SubEntityIds.Count != generalization.SubEntityIds.Count);
                Attribute(generalization, s.Annotations, match, spans, changed);
                sources?.Add(generalization, s);
                model.Generalizations.Add(generalization);
            }

            return model;
        }

        private static Attribute AttributeOf(AttributeDef a, string owner, List<Attribute>? originals, Dictionary<string, TextSpan> spans,
            IDictionary<ModelElement, ErldElement>? sources)
        {
            var match = originals?.FirstOrDefault(o => Same(o.Name, a.Name));
            var attribute = new Attribute
            {
                Id = match?.Id ?? $"attribute:{owner}.{a.Name}",
                Name = a.Name,
                IsIdentifier = a.IsKey || a.IsPartialKey,
                Type = a.Type?.Name ?? "string",
                Length = a.Type?.Size,
                IsMultivalued = a.Type?.IsMultivalued ?? false,
                IsOptional = a.IsOptional
            };
            Attribute(attribute, a.Annotations, match, spans,
                changed: match is not null && (match.IsIdentifier != attribute.IsIdentifier || match.IsMultivalued != attribute.IsMultivalued));
            sources?.Add(attribute, a);
            return attribute;
        }

        private static Mapping MappingOf(MappingDef m, string domainId, string coDomainId) => new()
        {
            DomainEntityId = domainId,
            CoDomainEntityId = coDomainId,
            LowerBound = m.Lower,
            UpperBound = m.Upper < 0 ? Mapping.Many : m.Upper,
            Role = m.Role,
            IsAssumed = m.Annotations.ContainsKey("assumed")
        };

        private static bool SameBounds(Relationship a, Relationship b)
        {
            // The ERLD may write the two mappings in either order.
            var x = new[] { a.Mapping1, a.Mapping2 }.Select(m => (m.LowerBound, m.UpperBound)).OrderBy(t => t).ToList();
            var y = new[] { b.Mapping1, b.Mapping2 }.Select(m => (m.LowerBound, m.UpperBound)).OrderBy(t => t).ToList();
            return x.SequenceEqual(y);
        }

        /// <summary>The element's attribution: kept, read from its annotations, or "edited".</summary>
        private static void Attribute(ModelElement element, Annotations annotations, ModelElement? match, Dictionary<string, TextSpan> spans, bool changed)
        {
            var sentenceIds = annotations.TryGetValue("source", out var source) ? source.ToList() : new List<string>();
            ConfidenceCategory? category = annotations.TryGetValue("confidence", out var c) && c.Count > 0
                && Enum.TryParse<ConfidenceCategory>(c[0], ignoreCase: true, out var parsed) ? parsed : null;

            if (changed || category is null && sentenceIds.Count == 0)
            {
                element.Confidence = ConfidenceCategory.Edited;
                element.ConfidenceLevel = ConfidenceLevel.Edited;
                element.SentenceIds = sentenceIds;
                element.Spans = Spans(sentenceIds, spans);
                element.FactIds = match?.FactIds ?? new();
                element.Rationale = match is null ? "Added in ERLD by the modeler." : "Changed in ERLD by the modeler.";
                return;
            }

            if (match is not null && match.Confidence == category && match.SentenceIds.SequenceEqual(sentenceIds, StringComparer.OrdinalIgnoreCase))
            {
                element.FactIds = match.FactIds;
                element.SentenceIds = match.SentenceIds;
                element.Spans = match.Spans;
                element.Confidence = match.Confidence;
                element.ConfidenceLevel = match.ConfidenceLevel;
                element.Rationale = match.Rationale;
                return;
            }

            element.SentenceIds = sentenceIds;
            element.Spans = Spans(sentenceIds, spans);
            element.FactIds = match?.FactIds ?? new();
            element.Confidence = category ?? ConfidenceCategory.Assumed;
            element.ConfidenceLevel = element.Confidence switch
            {
                ConfidenceCategory.Stated => ConfidenceLevel.High,
                ConfidenceCategory.Inferred => ConfidenceLevel.Medium,
                ConfidenceCategory.Edited => ConfidenceLevel.Edited,
                _ => ConfidenceLevel.Low
            };
            element.Rationale = match?.Rationale ?? "";
        }

        private static List<TextSpan> Spans(IEnumerable<string> sentenceIds, Dictionary<string, TextSpan> spans) =>
            sentenceIds.Where(spans.ContainsKey).Select(id => spans[id]).ToList();

        private static bool Same(string a, string b) => string.Equals(a.Replace("\"", ""), b.Replace("\"", ""), StringComparison.OrdinalIgnoreCase);

        /// <summary>Elements of the extracted model by name.</summary>
        private sealed class Index(ConceptualModel? model)
        {
            public Entity? Entity(string name) => model?.Entities.FirstOrDefault(e => Same(e.Name, name));

            public Relationship? Relationship(string name) => model?.Relationships.FirstOrDefault(r => Same(r.Name, name));

            public Generalization? Generalization(string superName)
            {
                var super = Entity(superName);
                return super is null ? null : model!.Generalizations.FirstOrDefault(g => g.SuperEntityId == super.Id);
            }
        }
    }
}
