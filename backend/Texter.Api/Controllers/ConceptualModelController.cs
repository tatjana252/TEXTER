using Microsoft.AspNetCore.Mvc;
using Texter.Api.Dto;
using Texter.Logic.Diagram;
using Texter.Logic.Extraction;
using Texter.Logic.Llm;

namespace Texter.Api.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class ConceptualModelController : ControllerBase
    {
        private readonly IConceptualModelExtractor _extractor;

        public ConceptualModelController(IConceptualModelExtractor extractor) => _extractor = extractor;

        /// <summary>
        /// Chat: the modeler's message -> proposed changes of the model (not saved: the client keeps the model and
        /// accepts or discards the proposal).
        /// </summary>
        [HttpPost("refine")]
        public async Task<ActionResult<RefineResponse>> Refine(RefineRequest request, [FromServices] Texter.Logic.Refinement.ModelRefiner refiner,
            CancellationToken cancellationToken)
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
        public IReadOnlyList<Texter.Logic.Extraction.Heuristic> Heuristics() => Texter.Logic.Extraction.Heuristics.All;

        /// <summary>Requirements text -> TEXTER pipeline -> attributed PMER model, plus its diagram.</summary>
        [HttpPost("extract")]
        public async Task<ActionResult<ExtractResponse>> Extract(ExtractRequest request, CancellationToken cancellationToken)
        {
            try
            {
                // Several runs go in parallel (the time of one run) and are merged by majority vote.
                var result = request.Runs <= 1
                    ? await _extractor.ExtractAsync(request.Text, cancellationToken)
                    : ModelMerger.Merge(await Task.WhenAll(Enumerable.Range(0, request.Runs)
                        .Select(_ => _extractor.ExtractAsync(request.Text, cancellationToken))));
                return new ExtractResponse(result.Model, ConvertToDiagram.Convert(result.Model), result.Sentences, result.Notes);
            }
            catch (LlmException ex)
            {
                return Problem(ex.Message, statusCode: StatusCodes.Status502BadGateway, title: "LLM error");
            }
        }
    }
}
