using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI.Selection;
using MEP_Hangers.Domain.Enums;

namespace MEP_Hangers.Revit.Selection
{
    public class MepSelectionFilter : ISelectionFilter
    {
        private readonly MepCategory? _allowedCategory;
        private readonly bool _allowAllMep;

        public MepSelectionFilter(MepCategory allowedCategory)
        {
            _allowedCategory = allowedCategory;
            _allowAllMep = false;
        }

        public MepSelectionFilter(bool allowAllMep = true)
        {
            _allowedCategory = null;
            _allowAllMep = allowAllMep;
        }

        public bool AllowElement(Element elem)
        {
            if (elem == null) return false;

            // Exclude Conduits strictly
            if (elem.Category != null)
            {
                long catId = elem.Category.Id.GetIdValue();
                if (catId == (long)BuiltInCategory.OST_Conduit ||
                    catId == (long)BuiltInCategory.OST_ConduitFitting ||
                    catId == (long)BuiltInCategory.OST_ConduitRun)
                {
                    return false;
                }
            }

            if (_allowAllMep)
            {
                return (elem is Pipe || GetBuiltInCategory(elem) == BuiltInCategory.OST_PipeCurves) ||
                       (elem is Duct || GetBuiltInCategory(elem) == BuiltInCategory.OST_DuctCurves) ||
                       (elem is CableTray || GetBuiltInCategory(elem) == BuiltInCategory.OST_CableTray);
            }

            return _allowedCategory switch
            {
                MepCategory.Pipe => elem is Pipe || GetBuiltInCategory(elem) == BuiltInCategory.OST_PipeCurves,
                MepCategory.Duct => elem is Duct || GetBuiltInCategory(elem) == BuiltInCategory.OST_DuctCurves,
                MepCategory.CableTray => elem is CableTray || GetBuiltInCategory(elem) == BuiltInCategory.OST_CableTray,
                _ => false
            };
        }

        public bool AllowReference(Reference reference, XYZ position) => true;

        private static BuiltInCategory GetBuiltInCategory(Element elem)
        {
            if (elem.Category == null) return BuiltInCategory.INVALID;
            return (BuiltInCategory)(int)elem.Category.Id.GetIdValue();
        }
    }
}
