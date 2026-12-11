using Autodesk.Revit.DB;
using MEP_Hangers.Domain.Enums;
using MEP_Hangers.Domain.Models;

namespace MEP_Hangers.Domain.Interfaces
{
    public interface IMepAnalyzer
    {
        MepCategory TargetCategory { get; }
        MepElementInfo Analyze(Element element, SupportRule rule);
    }
}
