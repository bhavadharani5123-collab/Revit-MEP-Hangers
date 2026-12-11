using MEP_Hangers.Domain.Models;

namespace MEP_Hangers.Domain.Interfaces
{
    public interface ISpacingEngine
    {
        List<SupportCandidate> CalculateSupportPositions(MepElementInfo mepElement, SupportRule rule);
    }
}
