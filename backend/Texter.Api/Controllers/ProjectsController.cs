using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Texter.Logic.Projects;
using Texter.Logic.Sandbox;

namespace Texter.Api.Controllers
{
    /// <param name="State">Everything the client needs to come back to the work: text, model, layout, ERLD, DDL, queries.</param>
    public record SaveProjectRequest(string? Name, string? Comment, JsonElement State);

    public record RenameProjectRequest(string Name);

    public record ProjectVersionResponse(string ProjectId, string Name, int Number, DateTime SavedAt, string Comment, JsonElement? State);

    /// <summary>Saved projects (MongoDB): list, open a version, save as a new version, rename, delete.</summary>
    [ApiController]
    [Route("api/[controller]")]
    public class ProjectsController(ProjectStore store) : ControllerBase
    {
        [HttpGet]
        public Task<ActionResult<List<ProjectSummary>>> List(CancellationToken ct) => Run(() => store.ListAsync(ct));

        [HttpGet("{id}")]
        public Task<ActionResult<ProjectDetails>> Get(string id, CancellationToken ct) => Run(() => store.GetAsync(id, ct));

        /// <summary>The latest version, or the given one (?version=N).</summary>
        [HttpGet("{id}/state")]
        public Task<ActionResult<ProjectVersionResponse>> State(string id, [FromQuery] int? version, CancellationToken ct) =>
            Run(async () => Response(await store.GetVersionAsync(id, version, ct), withState: true));

        /// <summary>A new project with its first version.</summary>
        [HttpPost]
        public Task<ActionResult<ProjectVersionResponse>> Create(SaveProjectRequest request, CancellationToken ct) =>
            Run(async () => Response(await store.CreateAsync(request.Name ?? "", StateJson(request), request.Comment, ct), withState: false));

        /// <summary>Saves the state as the project's next version.</summary>
        [HttpPost("{id}/versions")]
        public Task<ActionResult<ProjectVersionResponse>> Save(string id, SaveProjectRequest request, CancellationToken ct) =>
            Run(async () => Response(await store.SaveAsync(id, StateJson(request), request.Comment, ct), withState: false));

        [HttpPut("{id}/name")]
        public Task<ActionResult<bool>> Rename(string id, RenameProjectRequest request, CancellationToken ct) =>
            Run(() => store.RenameAsync(id, request.Name, ct));

        [HttpDelete("{id}")]
        public Task<ActionResult<bool>> Delete(string id, CancellationToken ct) => Run(() => store.DeleteAsync(id, ct));

        private static string StateJson(SaveProjectRequest request) =>
            request.State.ValueKind == JsonValueKind.Object
                ? request.State.GetRawText()
                : throw new ArgumentException("The project state is not a JSON object.");

        private static ProjectVersionResponse Response(ProjectVersion v, bool withState) =>
            new(v.ProjectId, v.Name, v.Number, v.SavedAt, v.Comment, withState ? JsonDocument.Parse(v.State).RootElement.Clone() : null);

        private async Task<ActionResult<T>> Run<T>(Func<Task<T>> action)
        {
            try
            {
                return await action();
            }
            catch (ProjectNotFoundException e)
            {
                return Problem(e.Message, statusCode: StatusCodes.Status404NotFound, title: "Project not found");
            }
            catch (ArgumentException e)
            {
                return Problem(e.Message, statusCode: StatusCodes.Status400BadRequest, title: "Invalid project");
            }
            catch (SandboxException e)
            {
                return Problem(e.Message, statusCode: StatusCodes.Status503ServiceUnavailable, title: "Database error");
            }
        }
    }
}
