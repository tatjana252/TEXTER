using System.ComponentModel.DataAnnotations;
using Texter.Logic.Refinement;
using Texter.Model.Conceptual;
using Texter.Model.GoJs;
using Texter.Model.Traceability;

namespace Texter.Api.Dto
{
    public class ExtractRequest
    {
        [Required, MinLength(10), MaxLength(50_000)]
        public string Text { get; set; } = default!;

        /// <summary>Extraction runs merged by majority vote (self-consistency); 1 = a single run.</summary>
        [Range(1, 5)]
        public int Runs { get; set; } = 1;
    }

    /// <param name="Model">Attributed conceptual model (input for the next TEXTER step: ERLD).</param>
    /// <param name="Diagram">GoJS model for display.</param>
    /// <param name="Sentences">Sentences S1, S2, ... the attribution refers to.</param>
    /// <param name="Notes">Problems and ambiguities found by the pipeline.</param>
    public record ExtractResponse(ConceptualModel Model, DiagramModel Diagram, List<Sentence> Sentences, List<string> Notes);

    public class RefineRequest
    {
        [Required]
        public ConceptualModel Model { get; set; } = default!;

        public List<Sentence>? Sentences { get; set; }

        /// <summary>The conversation so far (modeler and assistant messages).</summary>
        public List<ChatMessage>? History { get; set; }

        [Required, MinLength(2), MaxLength(4000)]
        public string Message { get; set; } = default!;

        /// <summary>The element selected on the diagram, e.g. "entity Book" ("this" in the message).</summary>
        [MaxLength(200)]
        public string? Focus { get; set; }
    }

    public record RefineResponse(string MessageId, string Reply, ConceptualModel Model, DiagramModel Diagram,
        List<ModelChange> Changes, List<string> Errors);
}
