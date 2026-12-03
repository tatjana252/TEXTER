using Microsoft.AspNetCore.Mvc;
using Texter.Api.Dto;
using Texter.Logic.Diagram;
using Texter.Logic.Extraction;
using Texter.Logic.Llm;
using Texter.Logic.Refinement;

namespace Texter.Api.Controllers
{
    /// <summary>
    /// Step 1: requirements text -> attributed PMER model (<see cref="ConceptualModelExtractor"/>), then the chat that
    /// changes or explains it (<see cref="ModelRefiner"/>). Both answers carry the model and its diagram.
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    public class ConceptualModelController(ConceptualModelExtractor extractor, ModelRefiner refiner) : ControllerBase
    {
        /// <summary>Requirements text -> TEXTER pipeline -> attributed PMER model, plus its diagram.</summary>
        [HttpPost("extract")]
        public async Task<ActionResult<ExtractResponse>> Extract(ExtractRequest request, CancellationToken cancellationToken)
        {
            try
            {
                var result = await extractor.ExtractAsync(request.Text, request.Runs, cancellationToken);
                return new ExtractResponse(result.Model, ConvertToDiagram.Convert(result.Model), result.Sentences, result.Notes);
            }
            catch (LlmException ex)
            {
                return Problem(ex.Message, statusCode: StatusCodes.Status502BadGateway, title: "LLM error");
            }
        }

        /// <summary>
        /// Chat: the modeler's message -> proposed changes of the model (not saved: the client keeps the model and
        /// accepts or discards the proposal).
        /// </summary>
        [HttpPost("refine")]
        public async Task<ActionResult<RefineResponse>> Refine(RefineRequest request, CancellationToken cancellationToken)
        {
            try
            {
                var result = await refiner.RefineAsync(request.Model, request.Sentences ?? new(), request.History ?? new(), request.Message, request.Focus, cancellationToken);
                return new RefineResponse(result.MessageId, result.Reply, result.Model, ConvertToDiagram.Convert(result.Model), result.Changes, result.Errors);
            }
            catch (LlmException ex)
            {
                return Problem(ex.Message, statusCode: StatusCodes.Status502BadGateway, title: "LLM error");
            }
        }

        /// <summary>The modeling heuristics of the extraction (codes cited by element rationales).</summary>
        [HttpGet("heuristics")]
        public IReadOnlyList<Heuristic> Heuristics() => Logic.Extraction.Heuristics.All;
    }
}
