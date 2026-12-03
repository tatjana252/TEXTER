using System.ComponentModel.DataAnnotations;
using Texter.Erl;
using Texter.Model.Conceptual;

namespace Texter.Api.Dto
{
    public class GenerateErldRequest
    {
        [Required]
        public ConceptualModel Model { get; set; } = default!;

        public string ModelName { get; set; } = "Texter";

        /// <summary>Write @source / @confidence annotations.</summary>
        public bool IncludeAttribution { get; set; } = true;
    }

    public class ValidateErldRequest
    {
        [Required]
        public string Code { get; set; } = default!;
    }

    public record ErldResponse(string Code, List<ErlSyntaxError> Errors);

    public class ErldDiagramRequest
    {
        [Required]
        public string Code { get; set; } = default!;

        /// <summary>The model extracted in step 1: unchanged elements keep its attribution (facts, rationale).</summary>
        public ConceptualModel? Model { get; set; }

        /// <summary>Sentences of the requirements, to place @source(S..) in the text.</summary>
        public List<Texter.Model.Traceability.Sentence>? Sentences { get; set; }
    }

    public class VerbalizeRequest : ErldDiagramRequest
    {
        /// <summary>The requirements text the new sentences are appended to.</summary>
        [Required]
        public string Text { get; set; } = default!;
    }

    /// <summary>The model and diagram drawn from the ERLD; null with errors when the ERLD does not compile.</summary>
    public record ErldDiagramResponse(ConceptualModel? Model, Texter.Model.GoJs.DiagramModel? Diagram, List<ErlSyntaxError> Errors);
}
