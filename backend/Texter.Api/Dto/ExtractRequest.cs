using System.ComponentModel.DataAnnotations;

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
}

namespace Texter.Api.Dto
{
    public class RefineRequest
    {
        [System.ComponentModel.DataAnnotations.Required]
        public Texter.Model.Conceptual.ConceptualModel Model { get; set; } = default!;

        public List<Texter.Model.Traceability.Sentence>? Sentences { get; set; }

        /// <summary>The conversation so far (modeler and assistant messages).</summary>
        public List<Texter.Logic.Refinement.ChatMessage>? History { get; set; }

        [System.ComponentModel.DataAnnotations.Required, System.ComponentModel.DataAnnotations.MinLength(2), System.ComponentModel.DataAnnotations.MaxLength(4000)]
        public string Message { get; set; } = default!;

        /// <summary>The element selected on the diagram, e.g. "entity Book" ("this" in the message).</summary>
        [System.ComponentModel.DataAnnotations.MaxLength(200)]
        public string? Focus { get; set; }
    }

    public record RefineResponse(string MessageId, string Reply, Texter.Model.Conceptual.ConceptualModel Model,
        Texter.Model.GoJs.DiagramModel Diagram, List<Texter.Logic.Refinement.ModelChange> Changes, List<string> Errors);
}
