using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Bson.IO;
using MongoDB.Driver;
using Texter.Logic.Mongo;

namespace Texter.Logic.Projects
{
    public class ProjectOptions
    {
        public const string SectionName = "Projects";

        /// <summary>MongoDB database that holds the saved projects (on the server of Mongo:ConnectionString).</summary>
        public string Database { get; set; } = "texter";
    }

    public record ProjectSummary(string Id, string Name, DateTime CreatedAt, DateTime UpdatedAt, int Versions);

    public record ProjectVersionInfo(int Number, DateTime SavedAt, string Comment);

    public record ProjectDetails(string Id, string Name, DateTime CreatedAt, DateTime UpdatedAt, List<ProjectVersionInfo> Versions);

    /// <param name="State">The client's state (text, model, diagram layout, ERLD, DDL, queries) as JSON.</param>
    public record ProjectVersion(string ProjectId, string Name, int Number, DateTime SavedAt, string Comment, string State);

    public class ProjectNotFoundException(string message) : Exception(message);

    /// <summary>
    /// Saved projects in MongoDB: "projects" holds one document per project, "project_versions" one per save.
    /// A version is never changed; saving again adds the next one. The state is stored as a document, so it
    /// can be queried across projects (e.g. confidence of the extracted elements).
    /// </summary>
    public class ProjectStore(IOptions<MongoOptions> mongoOptions, IOptions<ProjectOptions> options)
    {
        private readonly MongoOptions _mongo = mongoOptions.Value;
        private readonly ProjectOptions _options = options.Value;
        private MongoClient? _client;
        private bool _indexed;

        private static readonly JsonWriterSettings Json = new() { OutputMode = JsonOutputMode.RelaxedExtendedJson, Indent = false };

        private IMongoDatabase Db => (_client ??= new MongoClient(Settings())).GetDatabase(_options.Database);
        private IMongoCollection<BsonDocument> Projects => Db.GetCollection<BsonDocument>("projects");
        private IMongoCollection<BsonDocument> Versions => Db.GetCollection<BsonDocument>("project_versions");

        public string Location => $"{string.Join(",", MongoUrl.Create(_mongo.ConnectionString).Servers.Select(s => $"{s.Host}:{s.Port}"))}/{_options.Database}";

        private MongoClientSettings Settings()
        {
            var settings = MongoClientSettings.FromConnectionString(_mongo.ConnectionString);
            settings.ServerSelectionTimeout = TimeSpan.FromSeconds(5);
            settings.ConnectTimeout = TimeSpan.FromSeconds(5);
            return settings;
        }

        public Task<List<ProjectSummary>> ListAsync(CancellationToken ct = default) => Guard(async () =>
        {
            var docs = await Projects.Find(FilterDefinition<BsonDocument>.Empty)
                .Sort(Builders<BsonDocument>.Sort.Descending("updatedAt")).ToListAsync(ct);
            return docs.Select(d => new ProjectSummary(d["_id"].AsObjectId.ToString(), d["name"].AsString,
                d["createdAt"].ToUniversalTime(), d["updatedAt"].ToUniversalTime(), d["versions"].AsInt32)).ToList();
        });

        public Task<ProjectDetails> GetAsync(string id, CancellationToken ct = default) => Guard(async () =>
        {
            var project = await FindAsync(id, ct);
            var versions = await Versions.Find(Builders<BsonDocument>.Filter.Eq("projectId", project["_id"]))
                .Project(Builders<BsonDocument>.Projection.Exclude("state"))
                .Sort(Builders<BsonDocument>.Sort.Descending("number")).ToListAsync(ct);
            return new ProjectDetails(id, project["name"].AsString, project["createdAt"].ToUniversalTime(), project["updatedAt"].ToUniversalTime(),
                versions.Select(v => new ProjectVersionInfo(v["number"].AsInt32, v["savedAt"].ToUniversalTime(), v.GetValue("comment", "").AsString)).ToList());
        });

        /// <summary>A version of the project; the latest when number is null.</summary>
        public Task<ProjectVersion> GetVersionAsync(string id, int? number, CancellationToken ct = default) => Guard(async () =>
        {
            var project = await FindAsync(id, ct);
            var filter = Builders<BsonDocument>.Filter.Eq("projectId", project["_id"]);
            if (number is { } n) filter &= Builders<BsonDocument>.Filter.Eq("number", n);
            var version = await Versions.Find(filter).Sort(Builders<BsonDocument>.Sort.Descending("number")).FirstOrDefaultAsync(ct)
                ?? throw new ProjectNotFoundException(number is null ? $"Project '{project["name"]}' has no saved versions." : $"Project '{project["name"]}' has no version {number}.");
            return new ProjectVersion(id, project["name"].AsString, version["number"].AsInt32, version["savedAt"].ToUniversalTime(),
                version.GetValue("comment", "").AsString, version["state"].AsBsonDocument.ToJson(Json));
        });

        /// <summary>A new project with its first version.</summary>
        public Task<ProjectVersion> CreateAsync(string name, string stateJson, string? comment, CancellationToken ct = default) => Guard(async () =>
        {
            await EnsureIndexesAsync(ct);
            name = CheckName(name);
            var state = ParseState(stateJson);
            var now = DateTime.UtcNow;
            var id = ObjectId.GenerateNewId();
            await Projects.InsertOneAsync(new BsonDocument
            {
                ["_id"] = id, ["name"] = name, ["createdAt"] = now, ["updatedAt"] = now, ["versions"] = 1
            }, cancellationToken: ct);
            await Versions.InsertOneAsync(Version(id, 1, now, comment, state), cancellationToken: ct);
            return new ProjectVersion(id.ToString(), name, 1, now, comment ?? "", stateJson);
        });

        /// <summary>Saves the state as the project's next version.</summary>
        public Task<ProjectVersion> SaveAsync(string id, string stateJson, string? comment, CancellationToken ct = default) => Guard(async () =>
        {
            await EnsureIndexesAsync(ct);
            var state = ParseState(stateJson);
            var objectId = ParseId(id);
            var now = DateTime.UtcNow;
            // The counter is incremented atomically, so two saves never get the same number.
            var project = await Projects.FindOneAndUpdateAsync(
                Builders<BsonDocument>.Filter.Eq("_id", objectId),
                Builders<BsonDocument>.Update.Inc("versions", 1).Set("updatedAt", now),
                new FindOneAndUpdateOptions<BsonDocument> { ReturnDocument = ReturnDocument.After }, ct)
                ?? throw new ProjectNotFoundException("The project no longer exists.");
            var number = project["versions"].AsInt32;
            await Versions.InsertOneAsync(Version(objectId, number, now, comment, state), cancellationToken: ct);
            return new ProjectVersion(id, project["name"].AsString, number, now, comment ?? "", stateJson);
        });

        public Task<bool> RenameAsync(string id, string name, CancellationToken ct = default) => Guard(async () =>
        {
            name = CheckName(name);
            var result = await Projects.UpdateOneAsync(Builders<BsonDocument>.Filter.Eq("_id", ParseId(id)),
                Builders<BsonDocument>.Update.Set("name", name), cancellationToken: ct);
            if (result.MatchedCount == 0) throw new ProjectNotFoundException("The project no longer exists.");
            return true;
        });

        /// <summary>Deletes the project and all its versions.</summary>
        public Task<bool> DeleteAsync(string id, CancellationToken ct = default) => Guard(async () =>
        {
            var objectId = ParseId(id);
            await Versions.DeleteManyAsync(Builders<BsonDocument>.Filter.Eq("projectId", objectId), ct);
            var result = await Projects.DeleteOneAsync(Builders<BsonDocument>.Filter.Eq("_id", objectId), ct);
            if (result.DeletedCount == 0) throw new ProjectNotFoundException("The project no longer exists.");
            return true;
        });

        private static BsonDocument Version(ObjectId projectId, int number, DateTime savedAt, string? comment, BsonDocument state) => new()
        {
            ["projectId"] = projectId, ["number"] = number, ["savedAt"] = savedAt, ["comment"] = comment?.Trim() ?? "", ["state"] = state
        };

        private async Task<BsonDocument> FindAsync(string id, CancellationToken ct) =>
            await Projects.Find(Builders<BsonDocument>.Filter.Eq("_id", ParseId(id))).FirstOrDefaultAsync(ct)
            ?? throw new ProjectNotFoundException("The project no longer exists.");

        private async Task EnsureIndexesAsync(CancellationToken ct)
        {
            if (_indexed) return;
            await Versions.Indexes.CreateOneAsync(new CreateIndexModel<BsonDocument>(
                Builders<BsonDocument>.IndexKeys.Ascending("projectId").Descending("number"),
                new CreateIndexOptions { Unique = true }), cancellationToken: ct);
            _indexed = true;
        }

        private static ObjectId ParseId(string id) =>
            ObjectId.TryParse(id, out var objectId) ? objectId : throw new ProjectNotFoundException("The project no longer exists.");

        private static string CheckName(string name)
        {
            name = name?.Trim() ?? "";
            if (name.Length == 0) throw new ArgumentException("The project needs a name.");
            if (name.Length > 200) throw new ArgumentException("The project name is too long (at most 200 characters).");
            return name;
        }

        private static BsonDocument ParseState(string json)
        {
            try
            {
                return BsonDocument.Parse(json);
            }
            catch (Exception e) when (e is FormatException or InvalidOperationException)
            {
                throw new ArgumentException("The project state is not a JSON object.", e);
            }
        }

        /// <summary>Connection problems become a clear message (MongoDB not installed or not running).</summary>
        private async Task<T> Guard<T>(Func<Task<T>> action)
        {
            try
            {
                return await action();
            }
            catch (TimeoutException e)
            {
                throw new Sandbox.SandboxException($"Projects are saved in MongoDB, which is not available at {Location}: is it installed and running?", e);
            }
            catch (MongoConnectionException e)
            {
                throw new Sandbox.SandboxException($"Projects are saved in MongoDB, which is not available at {Location}: {e.Message}", e);
            }
        }
    }
}
