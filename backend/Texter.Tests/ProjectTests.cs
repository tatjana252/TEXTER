using System.Text.Json;
using Microsoft.Extensions.Options;
using Texter.Logic.Mongo;
using Texter.Logic.Projects;
using Texter.Logic.Sandbox;
using Xunit.Abstractions;

namespace Texter.Tests
{
    [Collection("MongoDB")]
    public class ProjectTests(ITestOutputHelper output)
    {
        [Fact]
        public async Task Saves_versions_and_opens_the_latest_or_a_given_one()
        {
            var database = "texter_test_" + Guid.NewGuid().ToString("N")[..8];
            var store = new ProjectStore(Options.Create(new MongoOptions()), Options.Create(new ProjectOptions { Database = database }));
            try
            {
                var first = await store.CreateAsync("Biblioteka", """{"text":"Član ima ime.","positions":{"E1":[1.5,-20]}}""", "prvo pokretanje");
                Assert.Equal(1, first.Number);
                var second = await store.SaveAsync(first.ProjectId, """{"text":"Član ima ime i prezime.","nested":{"$ref":"x","a.b":1}}""", null);
                Assert.Equal(2, second.Number);

                var latest = await store.GetVersionAsync(first.ProjectId, null);
                Assert.Equal(2, latest.Number);
                Assert.Equal("Član ima ime i prezime.", JsonDocument.Parse(latest.State).RootElement.GetProperty("text").GetString());

                var v1 = await store.GetVersionAsync(first.ProjectId, 1);
                Assert.Equal(-20, JsonDocument.Parse(v1.State).RootElement.GetProperty("positions").GetProperty("E1")[1].GetDouble());

                var details = await store.GetAsync(first.ProjectId);
                Assert.Equal(new[] { 2, 1 }, details.Versions.Select(v => v.Number));
                Assert.Equal("prvo pokretanje", details.Versions[1].Comment);

                await store.RenameAsync(first.ProjectId, "Biblioteka (studija A)");
                Assert.Contains(await store.ListAsync(), p => p.Name == "Biblioteka (studija A)" && p.Versions == 2);

                await store.DeleteAsync(first.ProjectId);
                await Assert.ThrowsAsync<ProjectNotFoundException>(() => store.GetAsync(first.ProjectId));
            }
            catch (SandboxException e) when (e.Message.Contains("not available"))
            {
                output.WriteLine("MongoDB is not available: " + e.Message);
            }
            finally
            {
                try { await new MongoStore(Options.Create(new MongoOptions())).DropDatabaseAsync(database); } catch (SandboxException) { }
            }
        }
    }
}
