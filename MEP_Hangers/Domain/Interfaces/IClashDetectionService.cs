using Autodesk.Revit.DB;
using MEP_Hangers.Domain.Models;

namespace MEP_Hangers.Domain.Interfaces
{
    public interface IClashDetectionService
    {
        List<ClashResult> CheckClashes(Document doc, List<SupportCandidate> candidates, List<MepElementInfo> selectedMepElements, SupportRule rule);
    }
}
