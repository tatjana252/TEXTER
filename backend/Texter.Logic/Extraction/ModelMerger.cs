using System.Globalization;
using System.Text;
using Texter.Model.Conceptual;
using Attribute = Texter.Model.Conceptual.Attribute;

namespace Texter.Logic.Extraction
{
    /// <summary>
    /// Self-consistency over several extractions of the same text: elements are matched across runs and kept by
    /// majority vote, and so are the decisions on them (weak entity, aggregation, identifier, bounds, subtypes).
    /// <list type="bullet">
    /// <item>Matching: entities by name, attributes by owner and name, relationships by the pair of their ends
    /// (and by name when a run links the same pair more than once), specializations by their supertype.</item>
    /// <item>The run that agrees most with the others is the base: its facts are the facts of the merged model, and an
    /// element kept from another run brings the facts it cites (renumbered, reused when the statement is the same).</item>
    /// <item>Agreement is recorded on every element (<see cref="ModelElement.Support"/> of <see cref="ModelElement.Runs"/>);
    /// an element not found in every run is shown at most as "fairly certain". What a minority found is listed in the notes.</item>
    /// </list>
    /// </summary>
    public static class ModelMerger
    {
        public static ExtractionResult Merge(IReadOnlyList<ExtractionResult> runs)
        {
            if (runs.Count == 0) throw new ArgumentException("Nothing to merge.");
            if (runs.Count == 1) return runs[0];
            return new Merger(runs).Run();
        }

        private sealed class Merger(IReadOnlyList<ExtractionResult> runs)
        {
            private readonly int _n = runs.Count;
            private int Need => _n / 2 + 1;

            private readonly List<Fact> _facts = new();
            private readonly Dictionary<(int Run, string FactId), string> _factIds = new();
            private readonly List<string> _notes = new();
            private readonly List<string> _minority = new();
            private readonly List<string> _split = new();
            private int _base;

            // Ends of relationships, per run: entity / aggregation id -> key of its cluster.
            private readonly Dictionary<(int Run, string Id), string> _keys = new();
            // Merged id of every clustered element, per run.
            private readonly Dictionary<(int Run, string Id), string> _merged = new();
            private readonly HashSet<string> _usedIds = new();

            public ExtractionResult Run()
            {
                var model = new ConceptualModel();

                // ---- entities
                var entityClusters = Cluster(runs.Select((r, i) => r.Model.Entities.Select(e => (i, Key: "e:" + Norm(e.Name), Item: e))));
                foreach (var (key, items) in entityClusters)
                    foreach (var (run, e) in items) _keys[(run, e.Id)] = key;

                // The base run: the one whose entities are found most often in the other runs.
                _base = Enumerable.Range(0, _n)
                    .OrderByDescending(i => runs[i].Model.Entities.Sum(e => entityClusters[_keys[(i, e.Id)]].Count))
                    .ThenBy(i => i).First();
                _facts.AddRange(runs[_base].Model.Facts.Select(f => new Fact { Id = f.Id, Statement = f.Statement, SentenceIds = f.SentenceIds }));
                foreach (var f in runs[_base].Model.Facts) _factIds[(_base, f.Id)] = f.Id;

                foreach (var (key, items) in entityClusters)
                {
                    if (!Kept(items.Count, $"entity {items[0].Item.Name}")) continue;
                    var weak = Majority(items, e => e.Kind == EntityKind.Weak, out var weakVotes);
                    if (weakVotes < items.Count) _split.Add($"{items[0].Item.Name} as a weak entity ({Votes(items, e => e.Kind == EntityKind.Weak)})");
                    var (run, entity) = Representative(items, e => (e.Kind == EntityKind.Weak) == weak);
                    entity.WeakFactIds = Facts(run, entity.WeakFactIds);
                    Common(run, entity, items.Count);
                    entity.Attributes = Attributes(items.Select(x => (x.Run, x.Item.Attributes, x.Item.Name)).ToList());
                    foreach (var (r, e) in items) _merged[(r, e.Id)] = entity.Id;
                    model.Entities.Add(entity);
                }

                // ---- relationships: aggregations first, other relationships may end at them
                var relationships = new List<(int Run, Relationship R)>();
                for (var i = 0; i < _n; i++) relationships.AddRange(runs[i].Model.Relationships.Select(r => (i, r)));
                var keyed = new List<(int Run, string Key, Relationship Item)>();
                foreach (var pass in new[] { true, false })
                {
                    foreach (var group in relationships.Where(x => x.R.IsAggregation == pass).GroupBy(x => (x.Run, Pair(x.Run, x.R))))
                    {
                        var single = runs[group.Key.Run].Model.Relationships.Count(r => Pair(group.Key.Run, r) == group.Key.Item2) == 1;
                        foreach (var (run, r) in group)
                        {
                            var key = "r:" + group.Key.Item2 + (single ? "" : "|" + Norm(r.Name));
                            keyed.Add((run, key, r));
                            if (r.IsAggregation) _keys[(run, r.Id)] = "a:" + group.Key.Item2;
                        }
                    }
                }

                var relationshipClusters = Cluster(new[] { keyed.Select(k => (k.Run, k.Key, k.Item)) });
                foreach (var (key, items) in relationshipClusters.OrderBy(c => c.Value.Any(x => x.Item.IsAggregation) ? 0 : 1))
                {
                    var name = items[0].Item.Name;
                    if (!Kept(items.Count, $"relationship {name}")) continue;
                    var aggregation = Majority(items, r => r.IsAggregation, out var aggVotes);
                    if (aggVotes < items.Count) _split.Add($"{name} as an aggregation ({Votes(items, r => r.IsAggregation)})");
                    var identifying = Majority(items, r => r.IsWeak, out _);
                    var (run, relationship) = Representative(items, r => r.IsAggregation == aggregation && r.IsWeak == identifying);

                    // Both ends must be in the merged model.
                    if (!_merged.TryGetValue((run, relationship.Mapping1.DomainEntityId), out var end1)
                        || !_merged.TryGetValue((run, relationship.Mapping2.DomainEntityId), out var end2))
                    {
                        _minority.Add($"relationship {name} (one of its ends was left out)");
                        continue;
                    }

                    // Bounds by majority, per direction (from the end with the same key).
                    foreach (var mapping in new[] { relationship.Mapping1, relationship.Mapping2 })
                    {
                        var fromKey = _keys.GetValueOrDefault((run, mapping.DomainEntityId));
                        var votes = items.Select(x => new[] { x.Item.Mapping1, x.Item.Mapping2 }.FirstOrDefault(m => _keys.GetValueOrDefault((x.Run, m.DomainEntityId)) == fromKey))
                            .OfType<Mapping>().GroupBy(m => (m.LowerBound, m.UpperBound)).OrderByDescending(g => g.Count()).ToList();
                        if (votes.Count == 0) continue;
                        if (votes.Count > 1) _split.Add($"bounds of {name} ({string.Join(" / ", votes.Select(g => $"{g.First()} in {g.Count()}"))})");
                        (mapping.LowerBound, mapping.UpperBound) = votes[0].Key;
                        mapping.IsAssumed = votes[0].All(m => m.IsAssumed);
                    }
                    relationship.Mapping1.DomainEntityId = relationship.Mapping2.CoDomainEntityId = end1;
                    relationship.Mapping2.DomainEntityId = relationship.Mapping1.CoDomainEntityId = end2;
                    relationship.AggregationFactIds = Facts(run, relationship.AggregationFactIds);
                    Common(run, relationship, items.Count);
                    relationship.Attributes = Attributes(items.Select(x => (x.Run, x.Item.Attributes, x.Item.Name)).ToList());
                    foreach (var (r, x) in items) _merged[(r, x.Id)] = relationship.Id;
                    model.Relationships.Add(relationship);
                }

                // ---- specializations
                var generalizationClusters = Cluster(runs.Select((r, i) => r.Model.Generalizations
                    .Where(g => _keys.ContainsKey((i, g.SuperEntityId))).Select(g => (i, Key: "g:" + _keys[(i, g.SuperEntityId)], Item: g))));
                foreach (var (key, items) in generalizationClusters)
                {
                    var superName = model.Entities.FirstOrDefault(e => _merged.TryGetValue((items[0].Run, items[0].Item.SuperEntityId), out var id) && id == e.Id)?.Name ?? "?";
                    if (!Kept(items.Count, $"specialization of {superName}")) continue;
                    var disjoint = Majority(items, g => g.IsDisjoint, out _);
                    var total = Majority(items, g => g.IsTotal, out _);
                    var (run, generalization) = Representative(items, g => g.IsDisjoint == disjoint && g.IsTotal == total);
                    if (!_merged.TryGetValue((run, generalization.SuperEntityId), out var superId)) continue;

                    // Subtypes found by a majority of the runs.
                    var subs = items.SelectMany(x => x.Item.SubEntityIds.Select(id => (x.Run, id)))
                        .Where(s => _merged.ContainsKey(s)).GroupBy(s => _merged[s])
                        .Where(g => g.Select(s => s.Run).Distinct().Count() >= Need).Select(g => g.Key).ToList();
                    if (subs.Count == 0) continue;
                    generalization.SuperEntityId = superId;
                    generalization.SubEntityIds = subs;
                    generalization.IsDisjoint = disjoint;
                    generalization.IsTotal = total;
                    Common(run, generalization, items.Count);
                    model.Generalizations.Add(generalization);
                }

                // The order of the base run (stable ERLD); elements of the other runs after it.
                int Order(ModelElement e) =>
                    runs[_base].Model.Relationships.FindIndex(r => r.Id == e.Id) is var i and >= 0 ? i : int.MaxValue;
                model.Relationships = model.Relationships.OrderBy(Order).ToList();
                model.Facts = _facts;
                var notes = runs.SelectMany(r => r.Notes).Distinct().ToList();
                notes.Insert(0, $"Merged from {_n} runs: an element is kept when at least {Need} of them found it.");
                if (_split.Count > 0) notes.Insert(1, "Runs disagree on: " + string.Join("; ", _split.Distinct()) + ".");
                if (_minority.Count > 0) notes.Insert(1, $"Found by fewer than {Need} runs, left out: " + string.Join("; ", _minority.Distinct()) + ".");
                return new ExtractionResult(model, runs[_base].Sentences, notes);
            }

            /// <summary>Attributes of one merged element: by name, kept by majority; identifier by majority.</summary>
            private List<Attribute> Attributes(List<(int Run, List<Attribute> Attributes, string Owner)> owners)
            {
                var clusters = Cluster(owners.Select(o => o.Attributes.Select(a => (o.Run, Key: Norm(a.Name), Item: a))));
                var result = new List<Attribute>();
                foreach (var (key, items) in clusters)
                {
                    if (!Kept(items.Count, $"attribute {owners[0].Owner}.{items[0].Item.Name}")) continue;
                    var identifier = Majority(items, a => a.IsIdentifier, out var votes);
                    if (votes < items.Count) _split.Add($"{owners[0].Owner}.{items[0].Item.Name} as an identifier ({Votes(items, a => a.IsIdentifier)})");
                    var (run, attribute) = Representative(items, a => a.IsIdentifier == identifier);
                    attribute.IsMultivalued = Majority(items, a => a.IsMultivalued, out _);
                    attribute.IsOptional = Majority(items, a => a.IsOptional, out _);
                    Common(run, attribute, items.Count);
                    result.Add(attribute);
                }
                return result;
            }

            /// <summary>Facts, agreement and level of a kept element (and a unique id).</summary>
            private void Common(int run, ModelElement element, int support)
            {
                element.FactIds = Facts(run, element.FactIds);
                element.Support = support;
                element.Runs = _n;
                // Not found by every run: at most "fairly certain".
                if (support < _n && element.ConfidenceLevel > ConfidenceLevel.Medium) element.ConfidenceLevel = ConfidenceLevel.Medium;
                var id = element.Id;
                if (run != _base || !_usedIds.Add(id))
                {
                    var baseId = $"{element.Id}~{run + 1}";
                    id = baseId;
                    for (var i = 2; !_usedIds.Add(id); i++) id = $"{baseId}.{i}";
                }
                element.Id = id;
            }

            /// <summary>Facts of another run, renumbered after the base run's facts (the same statement reuses its fact).</summary>
            private List<string> Facts(int run, List<string> ids)
            {
                var result = new List<string>();
                foreach (var id in ids)
                {
                    if (!_factIds.TryGetValue((run, id), out var mergedId))
                    {
                        var fact = runs[run].Model.Facts.FirstOrDefault(f => f.Id == id);
                        if (fact is null) continue;
                        mergedId = _facts.FirstOrDefault(f => Norm(f.Statement) == Norm(fact.Statement))?.Id;
                        if (mergedId is null)
                        {
                            mergedId = $"F{_facts.Count + 1}";
                            while (_facts.Any(f => f.Id == mergedId)) mergedId += "'";
                            _facts.Add(new Fact { Id = mergedId, Statement = fact.Statement, SentenceIds = fact.SentenceIds });
                        }
                        _factIds[(run, id)] = mergedId;
                    }
                    if (!result.Contains(mergedId)) result.Add(mergedId);
                }
                return result;
            }

            private bool Kept(int support, string what)
            {
                if (support >= Need) return true;
                _minority.Add($"{what} ({support}/{_n})");
                return false;
            }

            /// <summary>Pair of ends of a relationship (keys of the clusters of its ends), in a fixed order.</summary>
            private string Pair(int run, Relationship r)
            {
                var a = _keys.GetValueOrDefault((run, r.Mapping1.DomainEntityId), "?" + r.Mapping1.DomainEntityId);
                var b = _keys.GetValueOrDefault((run, r.Mapping2.DomainEntityId), "?" + r.Mapping2.DomainEntityId);
                return string.CompareOrdinal(a, b) <= 0 ? $"{a}+{b}" : $"{b}+{a}";
            }

            /// <summary>The element of the base run when it agrees with the majority, else the first that agrees.</summary>
            private (int Run, T Item) Representative<T>(List<(int Run, T Item)> items, Func<T, bool> agrees) =>
                items.Where(x => agrees(x.Item)).OrderBy(x => x.Run == _base ? 0 : 1).ThenBy(x => x.Run).FirstOrDefault() is { Item: not null } found
                    ? found : items.OrderBy(x => x.Run == _base ? 0 : 1).First();

            /// <summary>The decision of most runs that found the element (ties: yes).</summary>
            private static bool Majority<T>(List<(int Run, T Item)> items, Func<T, bool> decision, out int votes)
            {
                var yes = items.Count(x => decision(x.Item));
                var result = yes * 2 >= items.Count;
                votes = result ? yes : items.Count - yes;
                return result;
            }

            private static string Votes<T>(List<(int Run, T Item)> items, Func<T, bool> decision) =>
                $"{items.Count(x => decision(x.Item))} yes / {items.Count(x => !decision(x.Item))} no";

            /// <summary>Elements grouped by key, at most one per run (the first), in order of first appearance.</summary>
            private static Dictionary<string, List<(int Run, T Item)>> Cluster<T>(IEnumerable<IEnumerable<(int Run, string Key, T Item)>> perRun)
            {
                var clusters = new Dictionary<string, List<(int Run, T Item)>>();
                foreach (var run in perRun)
                    foreach (var (r, key, item) in run)
                    {
                        if (!clusters.TryGetValue(key, out var list)) clusters[key] = list = new();
                        if (list.All(x => x.Run != r)) list.Add((r, item));
                    }
                return clusters;
            }
        }

        /// <summary>Name for matching: no diacritics, case or separators ("Radno mesto" = "RadnoMesto").</summary>
        internal static string Norm(string name)
        {
            var sb = new StringBuilder();
            foreach (var c in name.Replace("đ", "dj").Replace("Đ", "Dj").Normalize(NormalizationForm.FormD))
                if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && char.IsLetterOrDigit(c))
                    sb.Append(char.ToLowerInvariant(c));
            return sb.ToString();
        }
    }
}
