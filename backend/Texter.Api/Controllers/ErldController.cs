using Microsoft.AspNetCore.Mvc;
using Texter.Api.Dto;
using Texter.Erl;
using Texter.Logic.Erld;

namespace Texter.Api.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class ErldController : ControllerBase
    {
        /// <summary>Conceptual model -> ERLD source (checked against the ERLD grammar).</summary>
        [HttpPost("generate")]
        public ErldResponse Generate(GenerateErldRequest request)
        {
            var code = ErldGenerator.Generate(request.Model, request.ModelName, request.IncludeAttribution);
            return new ErldResponse(code, ErldSyntax.Validate(code));
        }

        /// <summary>Syntax check of (user edited) ERLD source.</summary>
        [HttpPost("validate")]
        public ErldResponse Validate(ValidateErldRequest request) =>
            new(request.Code, ErldSyntax.Validate(request.Code));

        /// <summary>(Edited) ERLD -> conceptual model and its PMER diagram; elements not taken from the text are "edited".</summary>
        [HttpPost("diagram")]
        public ErldDiagramResponse Diagram(ErldDiagramRequest request)
        {
            var analysis = Texter.Erl.Semantics.ErldModelBuilder.Analyze(request.Code);
            if (!analysis.Succeeded) return new ErldDiagramResponse(null, null, analysis.Errors);
            var model = Texter.Logic.Erld.ErldToConceptual.Convert(analysis.Model!, request.Model, request.Sentences);
            return new ErldDiagramResponse(model, Texter.Logic.Diagram.ConvertToDiagram.Convert(model), new());
        }

        /// <summary>
        /// Elements added or changed in ERLD -> template sentences appended to the requirements; the ERLD gets
        /// @source on them. Returns the new ERLD, text and sentences.
        /// </summary>
        [HttpPost("verbalize")]
        public ActionResult<VerbalizeResult> Verbalize(VerbalizeRequest request)
        {
            try
            {
                return ErldVerbalizer.Verbalize(request.Code, request.Model, request.Sentences ?? new(), request.Text);
            }
            catch (ArgumentException e)
            {
                return Problem(e.Message, statusCode: StatusCodes.Status400BadRequest, title: "Invalid ERLD");
            }
        }
    }
}
