using Microsoft.Extensions.Options;
using Texter.Erl.Semantics;
using Texter.Logic.Diagram;
using Texter.Logic.Erld;
using Texter.Logic.Extraction;
using Texter.Logic.Llm;
using Texter.Logic.Traceability;
using Texter.Model.Conceptual;

namespace Texter.Tests
{
    public class ErldToConceptualTests
    {
        private static readonly string SamplesDir = Path.Combine(AppContext.BaseDirectory, "Samples");

        private static async Task<ExtractionResult> LibraryAsync()
        {
            var llm = new FakeLlmClient(Options.Create(new LlmOptions { FakeResponsesDir = Path.Combine(SamplesDir, "fake") }));
            var extractor = new LlmConceptualModelExtractor(llm, new ConfidenceClassifier(Options.Create(new ConfidenceOptions())));
            return await extractor.ExtractAsync(await File.ReadAllTextAsync(Path.Combine(SamplesDir, "library-requirements.txt")));
        }

        private static ConceptualModel Back(string code, ExtractionResult extracted)
        {
            var analysis = ErldModelBuilder.Analyze(code);
            Assert.True(analysis.Succeeded, string.Join("\n", analysis.Errors.Select(e => $"{e.Line}:{e.Column} {e.Message}")));
            return ErldToConceptual.Convert(analysis.Model!, extracted.Model, extracted.Sentences);
        }

        [Fact]
        public async Task Unchanged_erld_gives_back_the_extracted_model_and_diagram()
        {
            var extracted = await LibraryAsync();
            var model = Back(ErldGenerator.Generate(extracted.Model, "Library"), extracted);

            var before = ConvertToDiagram.Convert(extracted.Model);
            var after = ConvertToDiagram.Convert(model);
            Assert.Equal(before.Nodes.Select(n => (n.Key, n.Category, n.Text, n.ConfidenceLevel)).OrderBy(x => x.Key),
                after.Nodes.Select(n => (n.Key, n.Category, n.Text, n.ConfidenceLevel)).OrderBy(x => x.Key));
            Assert.Equal(before.Links.Select(l => (l.From, l.To, l.Category, l.Text)).OrderBy(x => x.From + x.To + x.Category),
                after.Links.Select(l => (l.From, l.To, l.Category, l.Text)).OrderBy(x => x.From + x.To + x.Category));
            Assert.DoesNotContain(model.AllElements(), e => e.Confidence == ConfidenceCategory.Edited);
        }

        [Fact]
        public async Task Added_and_changed_elements_are_edited_the_rest_keeps_its_attribution()
        {
            var extracted = await LibraryAsync();
            var code = ErldGenerator.Generate(extracted.Model, "Library");
            // A new entity and relationship, without annotations, and a new attribute of Book.
            code += "\nentity Publisher { key pib : int; name : string(100); }\nrelationship Publishes: Publisher.books [0..*] <-> Book.publisher [1..1];\n";
            var titleLine = code.Split('\n').First(l => l.Contains(" title : string"));
            code = code.Replace(titleLine, "    subtitle : string(80) optional;\n" + titleLine);

            var model = Back(code, extracted);
            var publisher = model.Entities.Single(e => e.Name == "Publisher");
            Assert.Equal(ConfidenceLevel.Edited, publisher.ConfidenceLevel);
            Assert.Equal("entity:Publisher", publisher.Id);
            Assert.Equal(ConfidenceLevel.Edited, model.Relationships.Single(r => r.Name == "Publishes").ConfidenceLevel);

            var book = model.Entities.Single(e => e.Name == "Book");
            var extractedBook = extracted.Model.Entities.Single(e => e.Name == "Book");
            Assert.Equal(extractedBook.Id, book.Id);
            Assert.Equal(extractedBook.FactIds, book.FactIds);
            Assert.Equal(ConfidenceLevel.Edited, book.Attributes.Single(a => a.Name == "subtitle").ConfidenceLevel);
            Assert.Equal(extractedBook.Attributes.Single(a => a.Name == "title").ConfidenceLevel, book.Attributes.Single(a => a.Name == "title").ConfidenceLevel);
        }

        private const string PublisherErld =
            "\nentity Publisher { key pib : int; name : string(100); }\nrelationship Publishes: Publisher.books [0..*] <-> Book.publisher [1..1];\n";

        [Fact]
        public async Task Edited_elements_get_sentences_and_their_source_points_to_them()
        {
            var extracted = await LibraryAsync();
            var code = ErldGenerator.Generate(extracted.Model, "Library") + PublisherErld;
            var text = await File.ReadAllTextAsync(Path.Combine(SamplesDir, "library-requirements.txt"));

            var result = ErldVerbalizer.Verbalize(code, extracted.Model, extracted.Sentences, text);
            Assert.Equal(2, result.Added.Count);
            Assert.Contains("pib", result.Added[0].Text);
            Assert.Contains("exactly one", result.Added[1].Text);
            Assert.StartsWith(text.TrimEnd(), result.Text);
            var last = result.Sentences[^1];
            Assert.Equal(result.Added[1].Text, result.Text.Substring(last.Start, last.Length));

            // The ERLD compiles, the new elements point to the new sentences and are not described twice.
            var model = Back(result.Code, extracted with { Sentences = result.Sentences });
            var publisher = model.Entities.Single(e => e.Name == "Publisher");
            Assert.Equal([result.Added[0].Id], publisher.SentenceIds);
            Assert.Single(publisher.Spans);
            Assert.Equal(ConfidenceLevel.Edited, publisher.ConfidenceLevel);
            Assert.Empty(ErldVerbalizer.Verbalize(result.Code, extracted.Model, result.Sentences, result.Text).Added);
        }

        [Fact]
        public void Serbian_text_gets_serbian_sentences()
        {
            const string code = "model M;\nentity Izdavac as \"Izdavač\" { key pib : int; naziv : string(100); }\n";
            var result = ErldVerbalizer.Verbalize(code, null, [], "Svaki član ima ime i prezime.");
            Assert.Equal("Evidentira se objekat Izdavač. Objekat Izdavač se identifikuje atributom pib. Objekat Izdavač ima atribut naziv.", result.Added.Single().Text);
            Assert.Contains("@source(S1) @confidence(edited) entity Izdavac", result.Code);
        }
    }
}
