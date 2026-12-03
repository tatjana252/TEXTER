using System.Text.Json;
using Texter.Logic.Extraction;
using Texter.Model.Conceptual;
using Attribute = Texter.Model.Conceptual.Attribute;

namespace Texter.Logic.Refinement
{
    /// <summary>
    /// One change of the model the LLM proposes in the chat. Which fields matter depends on <see cref="Op"/>;
    /// elements are referred to by name (or display name). Null means "not given / unchanged".
    /// </summary>
    public record ModelOperation
    {
        /// <summary>
        /// addEntity, changeEntity, removeEntity, addAttribute, changeAttribute, moveAttribute, removeAttribute,
        /// addRelationship, changeRelationship, removeRelationship, addSpecialization, changeSpecialization, removeSpecialization.
        /// </summary>
        public string Op { get; init; } = "";

        /// <summary>The existing element the operation changes (entity, relationship or attribute name).</summary>
        public string? Element { get; init; }
        /// <summary>The entity or relationship (aggregation) an attribute belongs to.</summary>
        public string? Owner { get; init; }
        /// <summary>Name of a new element, or the new name of an existing one.</summary>
        public string? Name { get; init; }
        public string? DisplayName { get; init; }

        // attribute
        public string? Type { get; init; }
        public int? Length { get; init; }
        public bool? IsIdentifier { get; init; }
        public bool? IsMultivalued { get; init; }
        public bool? IsOptional { get; init; }
        /// <summary>moveAttribute: the entity or relationship it moves to.</summary>
        public string? Target { get; init; }

        // entity
        public bool? IsWeak { get; init; }
        public string? OwnerEntity { get; init; }

        // relationship: mapping 1 is fromEntity => toEntity, mapping 2 the other way
        public string? FromEntity { get; init; }
        public string? ToEntity { get; init; }
        public int? Lower1 { get; init; }
        public int? Upper1 { get; init; }
        public int? Lower2 { get; init; }
        public int? Upper2 { get; init; }
        public string? Role1 { get; init; }
        public string? Role2 { get; init; }
        public bool? IsAggregation { get; init; }
        public bool? IsIdentifying { get; init; }

        // specialization
        public string? SuperEntity { get; init; }
        public List<string>? SubEntities { get; init; }
        public bool? IsDisjoint { get; init; }
        public bool? IsTotal { get; init; }
    }

    /// <param name="Kind">added, changed or removed.</param>
    /// <param name="Element">What it is, e.g. "entity Publisher", "attribute Book.edition".</param>
    public record ModelChange(string Kind, string Element, string? Id);

    public record EditResult(ConceptualModel Model, List<ModelChange> Changes, List<string> Errors);

    /// <summary>
    /// Applies the operations of a chat message to a copy of the model, deterministically: the LLM only proposes,
    /// so it cannot change anything it did not name. Added and changed elements become "edited" and remember the
    /// message (<see cref="ModelElement.ChatMessageIds"/>); everything else keeps its attribution. An operation that
    /// does not fit the model (unknown name, ...) is skipped and reported.
    /// </summary>
    public static class ModelEditor
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

        public static EditResult Apply(ConceptualModel model, IEnumerable<ModelOperation> operations, string messageId)
        {
            var copy = JsonSerializer.Deserialize<ConceptualModel>(JsonSerializer.Serialize(model, Json), Json)!;
            var editor = new Editor(copy, messageId);
            foreach (var op in operations)
            {
                try
                {
                    editor.Apply(op);
                }
                catch (EditException e)
                {
                    editor.Errors.Add($"{op.Op}: {e.Message}");
                }
            }
            return new EditResult(copy, editor.Changes, editor.Errors);
        }

        private sealed class EditException(string message) : Exception(message);

        private sealed class Editor(ConceptualModel model, string messageId)
        {
            public List<ModelChange> Changes { get; } = new();

            /// <summary>Records a change once per element (an operation may touch what an earlier one already changed).</summary>
            private void Change(ModelChange change)
            {
                if (change.Id is not null && Changes.Any(c => c.Id == change.Id && c.Kind == change.Kind)) return;
                Changes.Add(change);
            }
            public List<string> Errors { get; } = new();
            private int _next = 1;

            public void Apply(ModelOperation op)
            {
                switch (op.Op)
                {
                    case "addEntity": AddEntity(op); break;
                    case "changeEntity": ChangeEntity(op); break;
                    case "removeEntity": RemoveEntity(op); break;
                    case "addAttribute": AddAttribute(op); break;
                    case "changeAttribute": ChangeAttribute(op); break;
                    case "moveAttribute": MoveAttribute(op); break;
                    case "removeAttribute": RemoveAttribute(op); break;
                    case "addRelationship": AddRelationship(op); break;
                    case "changeRelationship": ChangeRelationship(op); break;
                    case "removeRelationship": RemoveRelationship(op); break;
                    case "addSpecialization": AddSpecialization(op); break;
                    case "changeSpecialization": ChangeSpecialization(op); break;
                    case "removeSpecialization": RemoveSpecialization(op); break;
                    default: throw new EditException("unknown operation");
                }
            }

            // ------------------------------------------------------------------ entities

            private void AddEntity(ModelOperation op)
            {
                var name = Required(op.Name, "name");
                if (FindEntity(name) is not null) throw new EditException($"entity {name} already exists");
                var entity = Edited(new Entity { Id = NewId("U"), Name = name, DisplayName = op.DisplayName, Kind = op.IsWeak == true ? EntityKind.Weak : EntityKind.Normal });
                model.Entities.Add(entity);
                Change(new("added", $"entity {name}", entity.Id));
                if (op.IsWeak == true && op.OwnerEntity is { } owner) Identify(entity, Entity(owner));
            }

            private void ChangeEntity(ModelOperation op)
            {
                var entity = Entity(Required(op.Element, "element"));
                if (op.Name is { Length: > 0 } name && !Same(name, entity.Name))
                {
                    if (FindEntity(name) is not null) throw new EditException($"entity {name} already exists");
                    entity.Name = name;
                }
                if (op.DisplayName is not null) entity.DisplayName = op.DisplayName;
                if (op.IsWeak is { } weak && weak != (entity.Kind == EntityKind.Weak))
                {
                    entity.Kind = weak ? EntityKind.Weak : EntityKind.Normal;
                    if (weak)
                    {
                        var owner = op.OwnerEntity is { } o ? Entity(o) : throw new EditException($"a weak entity needs its owner (ownerEntity)");
                        Identify(entity, owner);
                    }
                    else
                    {
                        // No longer weak: its identifying relationships become ordinary ones.
                        foreach (var r in model.Relationships.Where(r => r.IsWeak && Connects(r, entity.Id)))
                        {
                            r.IsWeak = false;
                            Edited(r);
                            Change(new("changed", $"relationship {r.Name} (no longer identifying)", r.Id));
                        }
                        entity.WeakFactIds = new();
                    }
                }
                Edited(entity);
                Change(new("changed", $"entity {entity.Name}", entity.Id));
            }

            private void RemoveEntity(ModelOperation op)
            {
                var entity = Entity(Required(op.Element, "element"));
                model.Entities.Remove(entity);
                Change(new("removed", $"entity {entity.Name}", entity.Id));
                foreach (var r in model.Relationships.Where(r => Connects(r, entity.Id)).ToList())
                {
                    model.Relationships.Remove(r);
                    Change(new("removed", $"relationship {r.Name}", r.Id));
                }
                foreach (var g in model.Generalizations.ToList())
                {
                    if (g.SuperEntityId == entity.Id || g.SubEntityIds.Remove(entity.Id) && g.SubEntityIds.Count == 0)
                    {
                        model.Generalizations.Remove(g);
                        Change(new("removed", $"specialization of {NameOf(g.SuperEntityId)}", g.Id));
                    }
                }
            }

            /// <summary>Makes the entity weak, identified by the owner: the relationship between them becomes identifying, or one is added.</summary>
            private void Identify(Entity weak, Entity owner)
            {
                weak.Kind = EntityKind.Weak;
                var link = model.Relationships.FirstOrDefault(r => Connects(r, weak.Id) && Connects(r, owner.Id) && !r.IsAggregation);
                if (link is null)
                {
                    link = Edited(new Relationship
                    {
                        Id = NewId("UR"), Name = $"{owner.Name}{weak.Name}", IsWeak = true,
                        Mapping1 = new Mapping { DomainEntityId = owner.Id, CoDomainEntityId = weak.Id, LowerBound = 0, UpperBound = Mapping.Many },
                        Mapping2 = new Mapping { DomainEntityId = weak.Id, CoDomainEntityId = owner.Id, LowerBound = 1, UpperBound = 1 }
                    });
                    model.Relationships.Add(link);
                    Change(new("added", $"identifying relationship {link.Name}", link.Id));
                    return;
                }
                link.IsWeak = true;
                var toOwner = link.Mapping1.DomainEntityId == weak.Id ? link.Mapping1 : link.Mapping2;
                (toOwner.LowerBound, toOwner.UpperBound, toOwner.IsAssumed) = (1, 1, false);
                Edited(link);
                Change(new("changed", $"relationship {link.Name} (identifying)", link.Id));
            }

            // ------------------------------------------------------------------ attributes

            private void AddAttribute(ModelOperation op)
            {
                var (ownerName, attributes, ownerId) = Owner(Required(op.Owner, "owner"));
                var name = Required(op.Name, "name");
                if (attributes.Any(a => Same(a.Name, name))) throw new EditException($"{ownerName} already has {name}");
                var attribute = Edited(new Attribute
                {
                    Id = $"{ownerId}.{NewId("U")}",
                    Name = name,
                    Type = op.Type ?? "string",
                    Length = op.Length ?? (op.Type is null or "string" ? 50 : null),
                    IsIdentifier = op.IsIdentifier ?? false,
                    IsMultivalued = op.IsMultivalued ?? false,
                    IsOptional = op.IsOptional ?? false
                });
                attributes.Add(attribute);
                Change(new("added", $"attribute {ownerName}.{name}", attribute.Id));
            }

            private void ChangeAttribute(ModelOperation op)
            {
                var (ownerName, attributes, _) = Owner(Required(op.Owner, "owner"));
                var attribute = Attribute(attributes, Required(op.Element, "element"), ownerName);
                if (op.Name is { Length: > 0 } name) attribute.Name = name;
                if (op.Type is { Length: > 0 } type) attribute.Type = type;
                if (op.Length is { } length) attribute.Length = length;
                if (op.IsIdentifier is { } id) attribute.IsIdentifier = id;
                if (op.IsMultivalued is { } many) attribute.IsMultivalued = many;
                if (op.IsOptional is { } optional) attribute.IsOptional = optional;
                Edited(attribute);
                Change(new("changed", $"attribute {ownerName}.{attribute.Name}", attribute.Id));
            }

            private void MoveAttribute(ModelOperation op)
            {
                var (ownerName, attributes, _) = Owner(Required(op.Owner, "owner"));
                var attribute = Attribute(attributes, Required(op.Element, "element"), ownerName);
                var (targetName, targetAttributes, targetId) = Owner(Required(op.Target, "target"));
                if (targetAttributes.Any(a => Same(a.Name, attribute.Name))) throw new EditException($"{targetName} already has {attribute.Name}");
                attributes.Remove(attribute);
                attribute.Id = $"{targetId}.{NewId("U")}";
                targetAttributes.Add(Edited(attribute));
                Change(new("changed", $"attribute {attribute.Name} moved from {ownerName} to {targetName}", attribute.Id));
            }

            private void RemoveAttribute(ModelOperation op)
            {
                var (ownerName, attributes, _) = Owner(Required(op.Owner, "owner"));
                var attribute = Attribute(attributes, Required(op.Element, "element"), ownerName);
                attributes.Remove(attribute);
                Change(new("removed", $"attribute {ownerName}.{attribute.Name}", attribute.Id));
            }

            // ------------------------------------------------------------------ relationships

            private void AddRelationship(ModelOperation op)
            {
                var name = Required(op.Name, "name");
                if (FindRelationship(name) is not null) throw new EditException($"relationship {name} already exists");
                var from = End(Required(op.FromEntity, "fromEntity"));
                var to = End(Required(op.ToEntity, "toEntity"));
                var relationship = Edited(new Relationship
                {
                    Id = NewId("UR"),
                    Name = name,
                    DisplayName = op.DisplayName,
                    IsAggregation = op.IsAggregation ?? false,
                    IsWeak = op.IsIdentifying ?? false,
                    Mapping1 = new Mapping { DomainEntityId = from, CoDomainEntityId = to, LowerBound = op.Lower1 ?? 0, UpperBound = Upper(op.Upper1), Role = op.Role1 },
                    Mapping2 = new Mapping { DomainEntityId = to, CoDomainEntityId = from, LowerBound = op.Lower2 ?? 0, UpperBound = Upper(op.Upper2), Role = op.Role2 }
                });
                model.Relationships.Add(relationship);
                Change(new("added", $"{(relationship.IsAggregation ? "aggregation" : "relationship")} {name}", relationship.Id));
                if (relationship.IsWeak && model.Entities.FirstOrDefault(e => e.Id == to) is { } weak) weak.Kind = EntityKind.Weak;
            }

            private void ChangeRelationship(ModelOperation op)
            {
                var r = Relationship(Required(op.Element, "element"));
                if (op.Name is { Length: > 0 } name) r.Name = name;
                if (op.DisplayName is not null) r.DisplayName = op.DisplayName;
                if (op.IsAggregation is { } aggregation) r.IsAggregation = aggregation;
                if (op.IsIdentifying is { } identifying) r.IsWeak = identifying;

                // Bounds: mapping 1 is the one from fromEntity (when given), else the relationship's first mapping.
                var (m1, m2) = (r.Mapping1, r.Mapping2);
                if (op.FromEntity is { } fromName)
                {
                    var from = End(fromName);
                    if (r.Mapping2.DomainEntityId == from) (m1, m2) = (r.Mapping2, r.Mapping1);
                    else if (r.Mapping1.DomainEntityId != from) throw new EditException($"{fromName} is not an end of {r.Name}");
                }
                SetBounds(m1, op.Lower1, op.Upper1, op.Role1);
                SetBounds(m2, op.Lower2, op.Upper2, op.Role2);
                Edited(r);
                Change(new("changed", $"relationship {r.Name}", r.Id));
            }

            private void RemoveRelationship(ModelOperation op)
            {
                var r = Relationship(Required(op.Element, "element"));
                model.Relationships.Remove(r);
                Change(new("removed", $"relationship {r.Name}", r.Id));
                // Relationships that end at a removed aggregation go too.
                foreach (var other in model.Relationships.Where(x => Connects(x, r.Id)).ToList())
                {
                    model.Relationships.Remove(other);
                    Change(new("removed", $"relationship {other.Name}", other.Id));
                }
            }

            private static void SetBounds(Mapping m, int? lower, int? upper, string? role)
            {
                if (lower is { } lo) { m.LowerBound = lo; m.IsAssumed = false; }
                if (upper is not null) { m.UpperBound = Upper(upper); m.IsAssumed = false; }
                if (role is { Length: > 0 }) m.Role = role;
            }

            private static int Upper(int? upper) => upper is null or < 0 ? Mapping.Many : upper.Value;

            // ------------------------------------------------------------------ specializations

            private void AddSpecialization(ModelOperation op)
            {
                var super = Entity(Required(op.SuperEntity, "superEntity"));
                var subs = (op.SubEntities ?? new()).Select(s => Entity(s).Id).Where(id => id != super.Id).Distinct().ToList();
                if (subs.Count == 0) throw new EditException("a specialization needs subtypes");
                var g = Edited(new Generalization
                {
                    Id = NewId("UG"), Name = "IS-A", SuperEntityId = super.Id, SubEntityIds = subs,
                    IsDisjoint = op.IsDisjoint ?? true, IsTotal = op.IsTotal ?? false
                });
                model.Generalizations.Add(g);
                Change(new("added", $"specialization of {super.Name}", g.Id));
            }

            private void ChangeSpecialization(ModelOperation op)
            {
                var g = Specialization(Required(op.SuperEntity, "superEntity"));
                if (op.SubEntities is { Count: > 0 } subs) g.SubEntityIds = subs.Select(s => Entity(s).Id).Distinct().ToList();
                if (op.IsDisjoint is { } disjoint) g.IsDisjoint = disjoint;
                if (op.IsTotal is { } total) g.IsTotal = total;
                Edited(g);
                Change(new("changed", $"specialization of {NameOf(g.SuperEntityId)}", g.Id));
            }

            private void RemoveSpecialization(ModelOperation op)
            {
                var g = Specialization(Required(op.SuperEntity, "superEntity"));
                model.Generalizations.Remove(g);
                Change(new("removed", $"specialization of {NameOf(g.SuperEntityId)}", g.Id));
            }

            // ------------------------------------------------------------------ helpers

            /// <summary>Marks the element as changed by the modeler in this chat message.</summary>
            private T Edited<T>(T element) where T : ModelElement
            {
                element.Confidence = ConfidenceCategory.Edited;
                element.ConfidenceLevel = ConfidenceLevel.Edited;
                if (!element.ChatMessageIds.Contains(messageId)) element.ChatMessageIds.Add(messageId);
                element.Rationale = $"Changed in the chat ({string.Join(", ", element.ChatMessageIds)}).";
                return element;
            }

            private string NewId(string prefix)
            {
                var ids = model.AllElements().Select(e => e.Id).ToHashSet();
                string id;
                do id = $"{prefix}{messageId}.{_next++}"; while (ids.Contains(id));
                return id;
            }

            private static string Required(string? value, string field) =>
                string.IsNullOrWhiteSpace(value) ? throw new EditException($"{field} is missing") : value.Trim();

            private static bool Same(string a, string b) => ModelMerger.Norm(a) == ModelMerger.Norm(b);

            private Entity? FindEntity(string name) =>
                model.Entities.FirstOrDefault(e => Same(e.Name, name) || e.DisplayName is { } d && Same(d, name));

            private Entity Entity(string name) => FindEntity(name) ?? throw new EditException($"no entity {name}");

            private Relationship? FindRelationship(string name) =>
                model.Relationships.FirstOrDefault(r => Same(r.Name, name) || r.DisplayName is { } d && Same(d, name));

            private Relationship Relationship(string name) => FindRelationship(name) ?? throw new EditException($"no relationship {name}");

            private Generalization Specialization(string superName)
            {
                var super = Entity(superName);
                return model.Generalizations.FirstOrDefault(g => g.SuperEntityId == super.Id) ?? throw new EditException($"{super.Name} has no specialization");
            }

            /// <summary>End of a relationship: an entity, or an aggregation.</summary>
            private string End(string name) =>
                FindEntity(name)?.Id
                ?? model.Relationships.FirstOrDefault(r => r.IsAggregation && (Same(r.Name, name) || r.DisplayName is { } d && Same(d, name)))?.Id
                ?? throw new EditException($"no entity or aggregation {name}");

            /// <summary>The attributes of an entity or a relationship (aggregation).</summary>
            private (string Name, List<Attribute> Attributes, string Id) Owner(string name)
            {
                if (FindEntity(name) is { } e) return (e.Name, e.Attributes, e.Id);
                if (FindRelationship(name) is { } r) return (r.Name, r.Attributes, r.Id);
                throw new EditException($"no entity or relationship {name}");
            }

            private static Attribute Attribute(List<Attribute> attributes, string name, string owner) =>
                attributes.FirstOrDefault(a => Same(a.Name, name)) ?? throw new EditException($"{owner} has no attribute {name}");

            private string NameOf(string id) =>
                model.Entities.FirstOrDefault(e => e.Id == id)?.Name ?? model.Relationships.FirstOrDefault(r => r.Id == id)?.Name ?? id;

            private static bool Connects(Relationship r, string id) => r.Mapping1.DomainEntityId == id || r.Mapping2.DomainEntityId == id;
        }
    }
}
