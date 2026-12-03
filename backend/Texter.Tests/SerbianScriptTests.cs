using Texter.Logic.Erld;

namespace Texter.Tests
{
    public class SerbianScriptTests
    {
        [Fact]
        public void Reply_is_transliterated_but_names_ids_and_quotes_stay()
        {
            var reply = "Loan je agregacija jer S7 kaže „A member can borrow”; atribut loanDate je (0,M) za Member.";
            var cyrillic = SerbianScript.ToCyrillic(reply, ["Loan", "Member"]);
            Assert.Equal("Loan је агрегација јер S7 каже „A member can borrow”; атрибут loanDate је (0,M) за Member.", cyrillic);
            Assert.True(SerbianScript.IsCyrillic("Зашто је ово овако?"));
            Assert.False(SerbianScript.IsCyrillic(reply));
        }
    }
}
