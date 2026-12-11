using Autodesk.Revit.DB;
using MEP_Hangers.Domain.Models;

namespace MEP_Hangers.Domain.Interfaces
{
    public interface IFamilyValidationService
    {
        List<ProjectFamilyCategoryInfo> ScanProjectFamilies(Document doc);
        ProjectFamilySymbolInfo ValidateSymbol(Document doc, FamilySymbol symbol);
        List<DynamicFamilyParameter> GetSymbolDimensionParameters(Document doc, ElementId symbolId);
    }
}

