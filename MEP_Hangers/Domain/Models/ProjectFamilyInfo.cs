using Autodesk.Revit.DB;

namespace MEP_Hangers.Domain.Models
{
    public class ProjectFamilyCategoryInfo
    {
        public string CategoryName { get; set; } = string.Empty;
        public List<ProjectFamilyInfo> Families { get; set; } = new();
    }

    public class ProjectFamilyInfo
    {
        public string FamilyName { get; set; } = string.Empty;
        public string CategoryName { get; set; } = string.Empty;
        public List<ProjectFamilySymbolInfo> Symbols { get; set; } = new();
    }

    public class ProjectFamilySymbolInfo
    {
        public ElementId SymbolId { get; set; } = ElementId.InvalidElementId;
        public string SymbolName { get; set; } = string.Empty;
        public string FamilyName { get; set; } = string.Empty;
        public string CategoryName { get; set; } = string.Empty;
        public bool IsActive { get; set; }
        public bool IsValidHanger { get; set; }
        public List<string> ParameterNames { get; set; } = new();
        public Dictionary<string, string> DetectedParameterMap { get; set; } = new();
    }
}
