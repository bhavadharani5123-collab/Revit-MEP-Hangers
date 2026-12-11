using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using MEP_Hangers.Domain.Enums;
using MEP_Hangers.Domain.Models;

namespace MEP_Hangers.Domain.Interfaces
{
    public interface IMepElementReader
    {
        /// <summary>
        /// Reads MEP elements based on selection scope (Manual pre-selection/pick, Active View, or Entire Model).
        /// Supports automatic whole continuity (Tab) selection. Excludes conduits and non-eligible categories.
        /// </summary>
        List<Element> GetElements(UIDocument uidoc, MepCategory category, SelectionScope scope, SupportRule? rule = null);

        /// <summary>
        /// Interactively picks multiple MEP elements across any valid category (Pipes, Cable Trays, Ducts) for Combine Selection.
        /// </summary>
        List<Element> PickCombineElements(UIDocument uidoc, string prompt = "Select MEP elements (Pipes, Cable Trays, Ducts) in Revit");

        /// <summary>
        /// Traces the full continuous connected run of MEP elements through inline fittings and connectors (simulating Revit TAB selection).
        /// </summary>
        List<Element> TraceContinuousRun(Element startElement, MepCategory? category = null);

        /// <summary>
        /// Automatically scans the document or active view for all eligible MEP elements of specified category.
        /// Excludes conduits.
        /// </summary>
        List<Element> ScanProjectOrView(Document doc, View? view, MepCategory category);

        /// <summary>
        /// Interactively picks a single MEP element of the specified category.
        /// </summary>
        Element? PickSingleElement(UIDocument uidoc, MepCategory category, string prompt);

        /// <summary>
        /// Extracts actual Revit properties and geometry for a single MEP element.
        /// Safe against missing parameters and varied storage types.
        /// </summary>
        MepElementInfo ReadElement(Element element, SupportRule rule);

        /// <summary>
        /// Extracts actual Revit properties and geometry for multiple MEP elements.
        /// </summary>
        List<MepElementInfo> ReadElements(IEnumerable<Element> elements, SupportRule rule);

        /// <summary>
        /// Determines whether an element is an eligible MEP element (Pipes, Cable Trays, Ducts; excludes Conduits).
        /// </summary>
        bool IsEligibleElement(Element element, MepCategory? targetCategory = null);
    }
}
