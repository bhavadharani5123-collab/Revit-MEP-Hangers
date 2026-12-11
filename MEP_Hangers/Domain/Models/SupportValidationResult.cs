using Autodesk.Revit.DB;

namespace MEP_Hangers.Domain.Models
{
    public class SupportValidationResult
    {
        public string SupportId { get; set; } = string.Empty;
        public ElementId MepElementId { get; set; } = ElementId.InvalidElementId;
        public bool IsValid { get; set; } = true;
        public List<string> Warnings { get; set; } = new();
        public List<string> Errors { get; set; } = new();
    }
}
