using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using MEP_Hangers.Domain.Enums;

namespace MEP_Hangers.Revit.Selection
{
    public interface IRevitSelectionService
    {
        List<Element> GetElements(UIDocument uidoc, MepCategory category, SelectionScope scope);
        Element? PickSingleElement(UIDocument uidoc, MepCategory category, string prompt);
        List<Element> PickCombineElements(UIDocument uidoc, string prompt);
    }

    public class RevitSelectionService : IRevitSelectionService
    {
        public List<Element> PickCombineElements(UIDocument uidoc, string prompt)
        {
            var doc = uidoc.Document;
            var result = new List<Element>();
            try
            {
                var preSelected = uidoc.Selection.GetElementIds();
                if (preSelected != null && preSelected.Count > 0)
                {
                    foreach (var id in preSelected)
                    {
                        var elem = doc.GetElement(id);
                        if (elem != null && (elem is Pipe || elem is Duct || elem is CableTray))
                        {
                            result.Add(elem);
                        }
                    }
                }
            }
            catch { }

            if (result.Count == 0)
            {
                try
                {
                    var filter = new MepSelectionFilter(allowAllMep: true);
                    var refs = uidoc.Selection.PickObjects(ObjectType.Element, filter, prompt);
                    foreach (var r in refs)
                    {
                        var elem = doc.GetElement(r);
                        if (elem != null) result.Add(elem);
                    }
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException) { }
            }
            return result;
        }

        public Element? PickSingleElement(UIDocument uidoc, MepCategory category, string prompt)
        {
            var doc = uidoc.Document;
            try
            {
                var filter = new MepSelectionFilter(category);
                var r = uidoc.Selection.PickObject(ObjectType.Element, filter, prompt);
                if (r != null)
                {
                    var elem = doc.GetElement(r);
                    if (elem != null && ValidateCategory(elem, category))
                    {
                        return elem;
                    }
                }
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                // User cancelled
            }
            return null;
        }

        public List<Element> GetElements(UIDocument uidoc, MepCategory category, SelectionScope scope)
        {
            var doc = uidoc.Document;
            var result = new List<Element>();

            switch (scope)
            {
                case SelectionScope.SelectedElements:
                    try
                    {
                        var filter = new MepSelectionFilter(category);
                        var refs = uidoc.Selection.PickObjects(
                            ObjectType.Element,
                            filter,
                            $"Select {category} elements in Revit"
                        );

                        foreach (var r in refs)
                        {
                            var elem = doc.GetElement(r);
                            if (elem != null && ValidateCategory(elem, category))
                            {
                                result.Add(elem);
                            }
                        }
                    }
                    catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                    {
                        // User cancelled selection
                    }
                    break;

                case SelectionScope.ActiveView:
                    result = CollectFromCollector(new FilteredElementCollector(doc, doc.ActiveView.Id), category);
                    break;

                case SelectionScope.EntireModel:
                    result = CollectFromCollector(new FilteredElementCollector(doc), category);
                    break;
            }

            return result;
        }

        private List<Element> CollectFromCollector(FilteredElementCollector collector, MepCategory category)
        {
            var elements = new List<Element>();
            BuiltInCategory bic = category switch
            {
                MepCategory.Pipe => BuiltInCategory.OST_PipeCurves,
                MepCategory.Duct => BuiltInCategory.OST_DuctCurves,
                MepCategory.CableTray => BuiltInCategory.OST_CableTray,
                _ => BuiltInCategory.INVALID
            };

            if (bic != BuiltInCategory.INVALID)
            {
                var found = collector.OfCategory(bic).WhereElementIsNotElementType().ToElements();
                elements.AddRange(found);
            }

            return elements;
        }

        public bool ValidateCategory(Element elem, MepCategory category)
        {
            return category switch
            {
                MepCategory.Pipe => elem is Pipe || GetBuiltInCategory(elem) == BuiltInCategory.OST_PipeCurves,
                MepCategory.Duct => elem is Duct || GetBuiltInCategory(elem) == BuiltInCategory.OST_DuctCurves,
                MepCategory.CableTray => elem is CableTray || GetBuiltInCategory(elem) == BuiltInCategory.OST_CableTray,
                _ => false
            };
        }

        private static BuiltInCategory GetBuiltInCategory(Element elem)
        {
            if (elem.Category == null) return BuiltInCategory.INVALID;
            return (BuiltInCategory)(int)elem.Category.Id.GetIdValue();
        }
    }
}
