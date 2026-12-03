using Texter.Logic.Extraction;

namespace Texter.Tests
{
    public class HeuristicsTests
    {
        [Fact]
        public void Catalog_is_read_from_the_extraction_prompt()
        {
            Assert.Equal(6, Heuristics.All.Count(h => h.Code.StartsWith("HE")));
            Assert.Equal(10, Heuristics.All.Count(h => h.Code.StartsWith("HR")));
            var hn6 = Heuristics.Find("HN6")!;
            Assert.Equal("Modeling dilemmas", hn6.Group);
            Assert.StartsWith("When one entity has no independent identity", hn6.Text);
            Assert.EndsWith("does not imply weakness.", hn6.Text);
            Assert.Equal("Cardinalities", Heuristics.Find("HK4")!.Group);
        }

        [Fact]
        public void Codes_cited_in_a_rationale()
        {
            Assert.Equal(["HN6", "HK4"], Heuristics.CitedIn("no identity outside its owner (HN6, HK4; hn6) H99"));
            Assert.Empty(Heuristics.CitedIn(""));
        }
    }
}
