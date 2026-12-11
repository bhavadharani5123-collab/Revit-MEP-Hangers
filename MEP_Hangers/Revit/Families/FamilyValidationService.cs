using Autodesk.Revit.DB;
using MEP_Hangers.Domain.Interfaces;
using MEP_Hangers.Domain.Models;

namespace MEP_Hangers.Revit.Families
{
    public class FamilyValidationService : IFamilyValidationService
    {
        private static readonly BuiltInCategory[] AllowedCategories = new[]
        {
            BuiltInCategory.OST_DuctAccessory,
            BuiltInCategory.OST_PipeAccessory,
            BuiltInCategory.OST_CableTrayFitting,
            BuiltInCategory.OST_MechanicalEquipment,
            BuiltInCategory.OST_ElectricalEquipment,
            BuiltInCategory.OST_SpecialityEquipment,
            BuiltInCategory.OST_StructConnections,
            BuiltInCategory.OST_StructuralFraming,
            BuiltInCategory.OST_TelephoneDevices,
            BuiltInCategory.OST_CommunicationDevices,
            BuiltInCategory.OST_DataDevices,
            BuiltInCategory.OST_GenericModel
        };

        private static readonly string[] ParameterKeywords = new[]
        {
            "Rod Length", "Rod Diameter", "Width", "Height", "Diameter", 
            "Support Type", "Material", "Elevation", "Offset", "Length", "Hanger Width", "Rod", "Bottom of Elevation"
        };

        public List<ProjectFamilyCategoryInfo> ScanProjectFamilies(Document doc)
        {
            var categoriesResult = new List<ProjectFamilyCategoryInfo>();

            var allSymbolsByCatId = new FilteredElementCollector(doc)
                .OfClass(typeof(FamilySymbol))
                .Cast<FamilySymbol>()
                .Where(s => s.Category != null)
                .GroupBy(s => s.Category!.Id.GetIdValue())
                .ToDictionary(g => g.Key, g => g.ToList());

            foreach (var bic in AllowedCategories)
            {
                var category = Category.GetCategory(doc, bic);
                if (category == null) continue;

                var symbols = allSymbolsByCatId.TryGetValue((long)bic, out var catSymbols)
                    ? catSymbols
                    : new FilteredElementCollector(doc)
                        .OfCategory(bic)
                        .WhereElementIsElementType()
                        .OfType<FamilySymbol>()
                        .ToList();

                if (symbols.Count == 0 &&
                    bic != BuiltInCategory.OST_TelephoneDevices &&
                    bic != BuiltInCategory.OST_CommunicationDevices)
                {
                    continue;
                }

                var catInfo = new ProjectFamilyCategoryInfo
                {
                    CategoryName = category.Name
                };

                var groupedByFamily = symbols.GroupBy(s => s.FamilyName);
                foreach (var group in groupedByFamily)
                {
                    var familyInfo = new ProjectFamilyInfo
                    {
                        FamilyName = group.Key,
                        CategoryName = category.Name
                    };

                    foreach (var symbol in group)
                    {
                        var symbolInfo = ValidateSymbol(doc, symbol);
                        familyInfo.Symbols.Add(symbolInfo);
                    }

                    if (familyInfo.Symbols.Count > 0)
                    {
                        catInfo.Families.Add(familyInfo);
                    }
                }

                if (catInfo.Families.Count > 0 ||
                    bic == BuiltInCategory.OST_TelephoneDevices ||
                    bic == BuiltInCategory.OST_CommunicationDevices)
                {
                    categoriesResult.Add(catInfo);
                }
            }

            return categoriesResult;
        }

        public ProjectFamilySymbolInfo ValidateSymbol(Document doc, FamilySymbol symbol)
        {
            var info = new ProjectFamilySymbolInfo
            {
                SymbolId = symbol.Id,
                SymbolName = symbol.Name,
                FamilyName = symbol.FamilyName,
                CategoryName = symbol.Category?.Name ?? "Unknown",
                IsActive = symbol.IsActive,
                IsValidHanger = true
            };

            // Detect relevant parameters
            foreach (Parameter p in symbol.Parameters)
            {
                if (p.Definition != null)
                {
                    string pName = p.Definition.Name;
                    info.ParameterNames.Add(pName);

                    foreach (var keyword in ParameterKeywords)
                    {
                        if (pName.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            if (!info.DetectedParameterMap.ContainsKey(keyword))
                            {
                                info.DetectedParameterMap[keyword] = pName;
                            }
                        }
                    }
                }
            }

            return info;
        }

        public List<DynamicFamilyParameter> GetSymbolDimensionParameters(Document doc, ElementId symbolId)
        {
            var result = new List<DynamicFamilyParameter>();
            if (symbolId == ElementId.InvalidElementId) return result;

            var symbol = doc.GetElement(symbolId) as FamilySymbol;
            if (symbol == null) return result;

            var processedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void ProcessParameter(Parameter p, bool isInstance)
            {
                if (p.Definition == null) return;
                string name = p.Definition.Name;
                if (string.IsNullOrWhiteSpace(name)) return;
                if (processedNames.Contains(name)) return;

                // Blacklist metadata, classification, IFC, and non-geometric parameters
                if (name.StartsWith("Classification.", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("OmniClass", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("MasterFormat", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("UniFormat", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("IFC", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("Export to IFC", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("Keynote", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("Model", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("Manufacturer", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("Type Comments", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("URL", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("Description", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("Assembly Code", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("Assembly Description", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("Cost", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("Type Image", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("Family and Type", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("Family Name", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("Type Name", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("Workset", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("Edited by", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                // ── Strict Group Detection: MUST be Constraints or Dimensions ONLY ──────────
                bool isConstraints = false;
                bool isDimensions = false;

#if REVIT2022_OR_GREATER
                try
                {
                    ForgeTypeId groupTypeId = p.Definition.GetGroupTypeId();
                    if (groupTypeId != null && !groupTypeId.Empty())
                    {
                        if (groupTypeId == GroupTypeId.Constraints)
                        {
                            isConstraints = true;
                        }
                        else if (groupTypeId == GroupTypeId.Geometry)
                        {
                            isDimensions = true;
                        }
                    }
                }
                catch { }
#else
                try
                {
                    BuiltInParameterGroup paramGroup = p.Definition.ParameterGroup;
                    if (paramGroup == BuiltInParameterGroup.PG_CONSTRAINTS)
                    {
                        isConstraints = true;
                    }
                    else if (paramGroup == BuiltInParameterGroup.PG_GEOMETRY)
                    {
                        isDimensions = true;
                    }
                }
                catch { }
#endif

                if (!isConstraints && !isDimensions)
                {
                    string label = string.Empty;
                    try
                    {
#if REVIT2022_OR_GREATER
                        label = LabelUtils.GetLabelForGroup(p.Definition.GetGroupTypeId());
#else
                        label = LabelUtils.GetLabelFor(p.Definition.ParameterGroup);
#endif
                    }
                    catch { }

                    if (!string.IsNullOrWhiteSpace(label))
                    {
                        if (label.Equals("Constraints", StringComparison.OrdinalIgnoreCase) ||
                            label.IndexOf("Constraint", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            isConstraints = true;
                        }
                        else if (label.Equals("Dimensions", StringComparison.OrdinalIgnoreCase) ||
                                 label.IndexOf("Dimension", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 label.Equals("Geometry", StringComparison.OrdinalIgnoreCase))
                        {
                            isDimensions = true;
                        }
                    }
                }

                // Fallback: If not categorized under Constraints/Dimensions by Revit group,
                // check parameter name to ensure geometric dimensions (Rod Lengths, Channel, Width, Height, Offset) are NEVER lost
                if (!isConstraints && !isDimensions && IsConstraintOrDimensionByName(name))
                {
                    if (IsConstraintName(name))
                    {
                        isConstraints = true;
                    }
                    else
                    {
                        isDimensions = true;
                    }
                }

                // Strictly ignore parameters that do not belong to Constraints or Dimensions
                if (!isConstraints && !isDimensions) return;

                string groupName = isConstraints ? "Constraints" : "Dimensions";

                var item = new DynamicFamilyParameter
                {
                    Name = name,
                    GroupName = groupName,
                    StorageType = p.StorageType,
                    IsReadOnly = p.IsReadOnly,
                    IsInstanceParameter = isInstance
                };

                if (p.StorageType == StorageType.Double)
                {
                    double valFt = p.AsDouble();
                    item.InternalDoubleValue = valFt;

                    if (name.IndexOf("Volume", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        // 1 cu ft = 0.0283168 m3
                        item.DisplayDoubleValue = valFt * 0.0283168466;
                        item.UnitLabel = "m³";
                        item.IsReadOnly = true; // Calculated volume is read-only
                    }
                    else if (name.IndexOf("Angle", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        item.DisplayDoubleValue = valFt * (180.0 / Math.PI);
                        item.UnitLabel = "°";
                        item.IsReadOnly = false;
                    }
                    else
                    {
                        item.DisplayDoubleValue = valFt * 304.8; // Convert feet to mm
                        item.UnitLabel = "mm";
                        // Constraints and Dimension parameters must be editable by user
                        item.IsReadOnly = false;
                    }
                }
                else if (p.StorageType == StorageType.Integer)
                {
                    item.IntValue = p.AsInteger();
                    item.UnitLabel = string.Empty;
                    item.IsReadOnly = false;
                }
                else if (p.StorageType == StorageType.String)
                {
                    item.StringValue = p.AsString() ?? string.Empty;
                    item.UnitLabel = string.Empty;
                    item.IsReadOnly = false;
                }
                else if (p.StorageType == StorageType.ElementId)
                {
                    ElementId eid = p.AsElementId();
                    string valStr = string.Empty;
                    try
                    {
                        valStr = p.AsValueString();
                    }
                    catch { }

                    if (string.IsNullOrWhiteSpace(valStr) && eid != ElementId.InvalidElementId)
                    {
                        var targetElem = doc.GetElement(eid);
                        if (targetElem != null)
                        {
                            valStr = targetElem.Name;
                        }
                    }

                    item.StringValue = valStr ?? string.Empty;
                    item.UnitLabel = string.Empty;
                    item.IsReadOnly = true; // ElementId parameters (Level, Host) are read-only references
                }
                else
                {
                    return;
                }

                processedNames.Add(name);
                // Reset flag: initial family scan values are NOT user edits.
                // This prevents Step 8 in SupportPlacementService from overwriting
                // the computed width/channel values back to the family defaults.
                item.IsModifiedByUser = false;
                result.Add(item);
            }

            // 1. Inspect Instance Parameters (from existing instance or rolled-back transient instance)
            FamilyInstance? sampleInstance = new FilteredElementCollector(doc)
                .OfClass(typeof(FamilyInstance))
                .Cast<FamilyInstance>()
                .FirstOrDefault(fi => fi.Symbol.Id == symbolId)
                ?? new FilteredElementCollector(doc)
                .OfClass(typeof(FamilyInstance))
                .Cast<FamilyInstance>()
                .FirstOrDefault(fi => fi.Symbol.FamilyName == symbol.FamilyName);

            if (sampleInstance != null)
            {
                foreach (Parameter p in sampleInstance.Parameters)
                {
                    ProcessParameter(p, true);
                }
            }
            else
            {
                // Create transient instance to query instance parameters if in valid transaction context
                try
                {
                    if (doc.IsModifiable)
                    {
                        using (SubTransaction st = new SubTransaction(doc))
                        {
                            st.Start();
                            if (!symbol.IsActive) symbol.Activate();
                            var tempInstance = doc.Create.NewFamilyInstance(XYZ.Zero, symbol, Autodesk.Revit.DB.Structure.StructuralType.NonStructural);
                            if (tempInstance != null)
                            {
                                foreach (Parameter p in tempInstance.Parameters)
                                {
                                    ProcessParameter(p, true);
                                }
                            }
                            st.RollBack();
                        }
                    }
                    else
                    {
                        using (Transaction t = new Transaction(doc, "Query Instance Parameters"))
                        {
                            t.Start();
                            if (!symbol.IsActive) symbol.Activate();
                            var tempInstance = doc.Create.NewFamilyInstance(XYZ.Zero, symbol, Autodesk.Revit.DB.Structure.StructuralType.NonStructural);
                            if (tempInstance != null)
                            {
                                foreach (Parameter p in tempInstance.Parameters)
                                {
                                    ProcessParameter(p, true);
                                }
                            }
                            t.RollBack();
                        }
                    }
                }
                catch { }
            }

            // 2. Inspect Type Parameters from FamilySymbol
            foreach (Parameter p in symbol.Parameters)
            {
                ProcessParameter(p, false);
            }

            // ── Sort: Constraints first (in Revit natural order), then Dimensions ───────
            var sorted = result.OrderBy(x => x.GroupName == "Constraints" ? 0 : 1)
                               .ThenBy(x => GetConstraintOrder(x.Name))
                               .ThenBy(x => x.Name)
                               .ToList();

            // Set IsFirstInGroup to render section header banners (like Image 1)
            string currentGroup = string.Empty;
            foreach (var item in sorted)
            {
                if (item.GroupName != currentGroup)
                {
                    item.IsFirstInGroup = true;
                    currentGroup = item.GroupName;
                }
            }

            return sorted;
        }

        private static int GetConstraintOrder(string name)
        {
            string n = name.ToLowerInvariant();
            if (n == "level") return 1;
            if (n.Contains("elevation from level")) return 2;
            if (n == "host") return 3;
            if (n.Contains("offset from host")) return 4;
            if (n.Contains("moves with nearby")) return 5;
            if (n.Contains("required area")) return 6;
            return 10;
        }

        private static bool IsConstraintOrDimensionByName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            string n = name.ToLowerInvariant();
            return n.Contains("rod") || n.Contains("drop") || n.Contains("length") ||
                   n.Contains("width") || n.Contains("height") || n.Contains("offset") ||
                   n.Contains("elevation") || n.Contains("clearance") || n.Contains("overhang") ||
                   n.Contains("span") || n.Contains("thickness") || n.Contains("diameter") ||
                   n.Contains("size") || n.Contains("level") || n.Contains("host") ||
                   n.Contains("channel") || n.Contains("center") || n.Contains("spacing") ||
                   n.Contains("depth") || n.Contains("bos");
        }

        private static bool IsConstraintName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            string n = name.ToLowerInvariant();
            return n.Contains("level") || n.Contains("offset") || n.Contains("elevation") ||
                   n.Contains("host") || n.Contains("reference");
        }
    }
}


