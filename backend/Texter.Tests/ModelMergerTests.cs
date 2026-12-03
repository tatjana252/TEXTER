using Microsoft.Extensions.Options;
using Texter.Logic.Extraction;
using Texter.Logic.Llm;
using Texter.Logic.Traceability;
using Texter.Model.Conceptual;
using Attribute = Texter.Model.Conceptual.Attribute;

namespace Texter.Tests
{
    public class ModelMergerTests
    {
        private static readonly string SamplesDir = Path.Combine(AppContext.BaseDirectory, "Samples");

        /// <summary>Three runs of the library example (the fake LLM answers the same; the tests change them).</summary>
        private static async Task<List<ExtractionResult>> RunsAsync()
        {
            var llm = new FakeLlmClient(Options.Create(new LlmOptions { FakeResponsesDir = Path.Combine(SamplesDir, "fake") }));
            var extractor = new LlmConceptualModelExtractor(llm, new ConfidenceClassifier(Options.Create(new ConfidenceOptions())));
            var text = await File.ReadAllTextAsync(Path.Combine(SamplesDir, "library-requirements.txt"));
            var runs = new List<ExtractionResult>();
            for (var i = 0; i < 3; i++) runs.Add(await extractor.ExtractAsync(text));
            return runs;
        }

        [Fact]
        public async Task Identical_runs_give_the_same_model_with_full_agreement()
        {
            var runs = await RunsAsync();
            var single = runs[0].Model;
            var merged = ModelMerger.Merge(runs).Model;

            Assert.Equal(single.Entities.Select(e => (e.Id, e.Name, e.Kind)), merged.Entities.Select(e => (e.Id, e.Name, e.Kind)));
            Assert.Equal(single.Relationships.Select(r => (r.Id, r.Mapping1.ToString(), r.Mapping2.ToString())),
                merged.Relationships.Select(r => (r.Id, r.Mapping1.ToString(), r.Mapping2.ToString())));
            Assert.Equal(single.Facts.Count, merged.Facts.Count);
            Assert.All(merged.AllElements(), e => Assert.Equal((3, 3), (e.Support, e.Runs)));
        }

        [Fact]
        public async Task Majority_decides_elements_bounds_and_decisions()
        {
            var runs = await RunsAsync();
            var loan = (int run) => runs[run].Model.Relationships.Single(r => r.Name == "Loan");

            // Run 3 misses Section (and its relationship), says loans have other bounds and Book has an extra attribute.
            var section = runs[2].Model.Entities.Single(e => e.Name == "Section");
            runs[2].Model.Entities.Remove(section);
            runs[2].Model.Relationships.RemoveAll(r => r.Mapping1.DomainEntityId == section.Id || r.Mapping2.DomainEntityId == section.Id);
            loan(2).Mapping1.UpperBound = 1;
            // Runs 2 and 3 add an entity the base run does not have, citing a fact of their own.
            foreach (var run in new[] { 1, 2 })
            {
                runs[run].Model.Facts.Add(new Fact { Id = "F99", Statement = "Publishers publish books.", SentenceIds = ["S3"] });
                runs[run].Model.Entities.Add(new Entity
                {
                    Id = "E99", Name = "Publisher", FactIds = ["F99"], SentenceIds = ["S3"], ConfidenceLevel = ConfidenceLevel.High,
                    Attributes = [new Attribute { Id = "E99.A1", Name = "name", FactIds = ["F99"] }]
                });
            }
            runs[2].Model.Entities.Single(e => e.Name == "Book").Attributes.Add(new Attribute { Id = "E2.A99", Name = "edition" });

            var merged = ModelMerger.Merge(runs);
            var model = merged.Model;

            var keptSection = model.Entities.Single(e => e.Name == "Section");
            Assert.Equal((2, 3), (keptSection.Support, keptSection.Runs));
            Assert.Equal(ConfidenceLevel.Medium, keptSection.ConfidenceLevel); // not found by every run

            // Publisher: found by 2 of 3, kept, with the fact it cites (once, though both runs state it).
            var publisher = model.Entities.Single(e => e.Name == "Publisher");
            Assert.Equal((2, 3), (publisher.Support, publisher.Runs));
            var fact = Assert.Single(model.Facts, f => f.Statement == "Publishers publish books.");
            Assert.Equal([fact.Id], publisher.FactIds);

            // Book.edition: one run only, left out and reported.
            Assert.DoesNotContain(model.Entities.Single(e => e.Name == "Book").Attributes, a => a.Name == "edition");
            Assert.Contains(merged.Notes, n => n.Contains("Book.edition"));

            // Bounds of Loan: two runs against one.
            Assert.Equal(loan(0).Mapping1.ToString(), model.Relationships.Single(r => r.Name == "Loan").Mapping1.ToString());
            Assert.Contains(merged.Notes, n => n.Contains("bounds of Loan"));

            // Every relationship refers to elements of the merged model.
            var ids = model.Entities.Select(e => e.Id).Concat(model.Relationships.Where(r => r.IsAggregation).Select(r => r.Id)).ToHashSet();
            Assert.All(model.Relationships, r => Assert.True(ids.Contains(r.Mapping1.DomainEntityId) && ids.Contains(r.Mapping2.DomainEntityId)));
        }
    }
}
