using Microsoft.Extensions.Options;
using Texter.Logic.Extraction;
using Texter.Logic.Llm;
using Texter.Logic.Refinement;
using Texter.Logic.Traceability;
using Texter.Model.Conceptual;

namespace Texter.Tests
{
    public class ModelRefinementTests
    {
        private static readonly string SamplesDir = Path.Combine(AppContext.BaseDirectory, "Samples");

        private static FakeLlmClient Llm() => new(Options.Create(new LlmOptions { FakeResponsesDir = Path.Combine(SamplesDir, "fake") }));

        private static async Task<ExtractionResult> LibraryAsync()
        {
            var extractor = new LlmConceptualModelExtractor(Llm(), new ConfidenceClassifier(Options.Create(new ConfidenceOptions())));
            return await extractor.ExtractAsync(await File.ReadAllTextAsync(Path.Combine(SamplesDir, "library-requirements.txt")));
        }

        [Fact]
        public async Task Chat_message_changes_only_what_it_names_and_is_attributed_to_the_message()
        {
            var library = await LibraryAsync();
            var history = new List<ChatMessage> { new("user", "make loans an aggregation", "C1"), new("assistant", "It already is.") };
            var result = await new ModelRefiner(Llm()).RefineAsync(library.Model, library.Sentences, history, "add a publisher of books");

            Assert.Equal("C2", result.MessageId);
            var model = result.Model;
            var publisher = model.Entities.Single(e => e.Name == "Publisher");
            Assert.Equal(ConfidenceLevel.Edited, publisher.ConfidenceLevel);
            Assert.Equal(["C2"], publisher.ChatMessageIds);
            Assert.True(publisher.Attributes.Single(a => a.Name == "pib").IsIdentifier);

            var publishes = model.Relationships.Single(r => r.Name == "Publishes");
            Assert.Equal(("(0,M)", "(1,1)"), (publishes.Mapping1.ToString(), publishes.Mapping2.ToString()));
            Assert.Equal(publisher.Id, publishes.Mapping1.DomainEntityId);

            // The changed attribute is edited, the rest of Book keeps its attribution.
            var book = model.Entities.Single(e => e.Name == "Book");
            var original = library.Model.Entities.Single(e => e.Name == "Book");
            Assert.True(book.Attributes.Single(a => a.Name == "publicationYear").IsOptional);
            Assert.Equal(ConfidenceLevel.Edited, book.Attributes.Single(a => a.Name == "publicationYear").ConfidenceLevel);
            Assert.Equal(original.ConfidenceLevel, book.ConfidenceLevel);
            Assert.Equal(original.FactIds, book.FactIds);

            // The unknown entity is reported, and the input model is not touched.
            Assert.Single(result.Errors, e => e.Contains("Ghost"));
            Assert.DoesNotContain(library.Model.Entities, e => e.Name == "Publisher");
            Assert.Contains(result.Changes, c => c is { Kind: "added", Element: "entity Publisher" });
        }

        [Fact]
        public async Task Weak_entity_becomes_ordinary_and_removing_an_entity_removes_its_links()
        {
            var library = await LibraryAsync();
            var result = ModelEditor.Apply(library.Model,
            [
                new ModelOperation { Op = "changeEntity", Element = "Copy", IsWeak = false },
                new ModelOperation { Op = "removeEntity", Element = "Section" },
                new ModelOperation { Op = "changeRelationship", Element = "Loan", FromEntity = "Member", Lower1 = 0, Upper1 = 5 }
            ], "C1");

            var model = result.Model;
            Assert.Equal(EntityKind.Normal, model.Entities.Single(e => e.Name == "Copy").Kind);
            Assert.DoesNotContain(model.Relationships, r => r.IsWeak);
            Assert.DoesNotContain(model.Entities, e => e.Name == "Section");
            Assert.DoesNotContain(model.Relationships, r => r.Name == "Manages");
            var loan = model.Relationships.Single(r => r.Name == "Loan");
            var fromMember = new[] { loan.Mapping1, loan.Mapping2 }.Single(m => m.DomainEntityId == model.Entities.Single(e => e.Name == "Member").Id);
            Assert.Equal("(0,5)", fromMember.ToString());
            Assert.Empty(result.Errors);
        }

        [Fact]
        public async Task Reasons_give_the_llm_the_facts_and_why_each_element_is_there()
        {
            var library = await LibraryAsync();
            var reasons = ModelRefiner.Reasons(library.Model);

            var fact = library.Model.Facts[0];
            Assert.Contains($"{fact.Id} [{string.Join(",", fact.SentenceIds)}] {fact.Statement}", reasons);
            var copy = library.Model.Entities.Single(e => e.Name == "Copy");
            var lines = reasons.Split(Environment.NewLine);
            var line = lines.Single(l => l.StartsWith("- Copy:"));
            Assert.Contains(copy.Confidence.ToString().ToLowerInvariant(), line);
            Assert.All(copy.FactIds, id => Assert.Contains(id, line));
            Assert.Contains(lines, l => l.StartsWith("- Book."));
        }
    }
}
