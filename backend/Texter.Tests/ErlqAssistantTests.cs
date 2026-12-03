using Microsoft.Extensions.Options;
using Texter.Erl.Ddl;
using Texter.Erl.Semantics;
using Texter.Logic.Erld;
using Texter.Logic.Extraction;
using Texter.Logic.Llm;
using Texter.Logic.Query;
using Texter.Logic.Traceability;

namespace Texter.Tests
{
    public class ErlqAssistantTests
    {
        private static readonly string SamplesDir = Path.Combine(AppContext.BaseDirectory, "Samples");

        private static FakeLlmClient Llm() => new(Options.Create(new LlmOptions { FakeResponsesDir = Path.Combine(SamplesDir, "fake") }));

        private static async Task<ErldModel> LibraryAsync()
        {
            var extractor = new LlmConceptualModelExtractor(Llm(), new ConfidenceClassifier(Options.Create(new ConfidenceOptions())));
            var extracted = await extractor.ExtractAsync(await File.ReadAllTextAsync(Path.Combine(SamplesDir, "library-requirements.txt")));
            return ErldModelBuilder.Analyze(ErldGenerator.Generate(extracted.Model, "Library")).Model!;
        }

        [Fact]
        public async Task Question_becomes_a_query_that_translates_for_both_stores()
        {
            var model = await LibraryAsync();
            var map = SqlServerDdlGenerator.Generate(model).Map;
            foreach (var mongo in new[] { false, true })
            {
                var answer = await new ErlqAssistant(Llm()).AskAsync(model, map, mongo, "all members and how many loans they have");
                Assert.Empty(answer.Errors);
                Assert.Equal(1, answer.Attempts);
                Assert.StartsWith("from m in Member", answer.Erlq);
            }
        }

        [Fact]
        public async Task The_model_is_described_with_the_roles_erlq_navigates_by()
        {
            var text = ErlqAssistant.Describe(await LibraryAsync());
            Assert.Contains("entity Member", text);
            Assert.Contains("loan -> Loan (its instances)", text);   // participant -> aggregation
            Assert.Contains("member -> Member [1..1]", text);         // aggregation -> participant
            Assert.Contains("subtype of Employee", text);
        }
    }
}
