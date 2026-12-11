using Autodesk.Revit.DB;
using MEP_Hangers.Domain.Models;

namespace MEP_Hangers.Domain.Interfaces
{
    public interface ISupportPreviewService
    {
        void UpdatePreview(Document doc, List<SupportCandidate> candidates);
        void ClearPreview(Document doc);
    }
}
