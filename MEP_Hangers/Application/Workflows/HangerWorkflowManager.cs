using System.Collections.ObjectModel;
using Autodesk.Revit.DB;
using MEP_Hangers.Analysis;
using MEP_Hangers.Domain.Enums;
using MEP_Hangers.Domain.Interfaces;
using MEP_Hangers.Domain.Models;
using MEP_Hangers.Infrastructure.Logging;
using MEP_Hangers.Revit.Families;
using MEP_Hangers.Revit.Floors;
using MEP_Hangers.Revit.Placement;
using MEP_Hangers.Revit.Selection;
using MEP_Hangers.Revit.TemporaryGraphics;

namespace MEP_Hangers.Application.Workflows
{
    public class HangerWorkflowManager
    {
        private readonly Dictionary<MepCategory, IMepAnalyzer> _analyzers;
        private readonly IMepElementReader _mepReader;
        private readonly IMepGeometryService _geometryService;
        private readonly IMepBoundaryService _boundaryService;
        private readonly ISupportValidationService _validationService;
        private readonly IFamilyValidationService _familyScanner;
        private readonly ISpacingEngine _spacingEngine;
        private readonly IStructuralFloorService _floorService;
        private readonly IClashDetectionService _clashDetector;
        private readonly ISupportPreviewService _previewService;
        private readonly ISupportPlacementService _placementService;
        private readonly ChilledWaterGroupingEngine _cwGroupingEngine;
        private readonly CombineSelectionEngine _combineEngine;
        private readonly ILogger _logger;

        public IMepElementReader ElementReader => _mepReader;
        public IMepGeometryService GeometryService => _geometryService;
        public IMepBoundaryService BoundaryService => _boundaryService;
        public ISupportValidationService ValidationService => _validationService;

        public HangerWorkflowManager(ILogger logger)
        {
            _logger = logger;
            _geometryService = new MepGeometryService();
            _boundaryService = new MepBoundaryService();
            _mepReader = new MepElementReader(_geometryService, _boundaryService);
            _validationService = new SupportValidationService();

            _analyzers = new Dictionary<MepCategory, IMepAnalyzer>
            {
                { MepCategory.Pipe, new PipeAnalyzer() },
                { MepCategory.Duct, new DuctAnalyzer() },
                { MepCategory.CableTray, new CableTrayAnalyzer() }
            };

            _familyScanner = new FamilyValidationService();
            _spacingEngine = new SpacingEngine(_geometryService, _boundaryService);
            _floorService = new StructuralFloorService();
            _clashDetector = new ClashDetector();
            _previewService = new SupportPreviewService();
            _placementService = new SupportPlacementService();
            _cwGroupingEngine = new ChilledWaterGroupingEngine();
            _combineEngine = new CombineSelectionEngine();
        }

        public List<ProjectFamilyCategoryInfo> ScanFamilies(Document doc)
        {
            _logger.LogInfo("Scanning project families...");
            return _familyScanner.ScanProjectFamilies(doc);
        }

        public List<DynamicFamilyParameter> GetSymbolDimensionParameters(Document doc, ElementId symbolId)
        {
            return _familyScanner.GetSymbolDimensionParameters(doc, symbolId);
        }

        public List<MepElementInfo> AnalyzeMepElements(List<Element> elements, SupportRule rule)
        {
            _logger.LogInfo($"Reading and analyzing {elements.Count} Revit MEP elements using MepElementReader...");
            var analyzedList = _mepReader.ReadElements(elements, rule);
            
            // Log boundary and eligibility diagnostics
            foreach (var mep in analyzedList)
            {
                if (!mep.IsBoundaryValid || !mep.IsSupported)
                {
                    _logger.LogWarning($"Element ID {mep.ElementId.GetIdValue()} [{mep.CategoryName}]: UNSUPPORTED - {mep.UnsupportedReason}");
                }
                else
                {
                    _logger.LogInfo($"Element ID {mep.ElementId.GetIdValue()} [{mep.CategoryName}]: Boundary Valid ({mep.EffectiveWidthMm:F0}x{mep.EffectiveHeightMm:F0}mm, Slope: {mep.Slope:P2})");
                }
            }

            return analyzedList;
        }

        public List<SupportCandidate> GenerateSupportCandidates(Document doc, List<MepElementInfo> mepElements, SupportRule rule)
        {
            var candidates = new List<SupportCandidate>();
            var mepMap = mepElements.ToDictionary(m => m.ElementId, m => m);

            foreach (var mep in mepElements)
            {
                if (!mep.IsBoundaryValid || !mep.IsSupported)
                {
                    _logger.LogWarning($"Skipping candidate generation for unsupported element ID {mep.ElementId.GetIdValue()}: {mep.UnsupportedReason}");
                    continue;
                }

                var elementCandidates = _spacingEngine.CalculateSupportPositions(mep, rule);
                foreach (var candidate in elementCandidates)
                {
                    if (rule.SelectedSymbolIdValue > 0)
                    {
                        candidate.FamilySymbolId = rule.SelectedSymbolIdValue.ToElementIdCompat();
                    }

                    if (rule.DynamicParameters != null && rule.DynamicParameters.Count > 0)
                    {
                        candidate.DynamicParameters = rule.DynamicParameters.ToList();
                    }

                    if (rule.DetectStructuralFloor)
                    {
                        _floorService.DetectFloorAndCalculateRod(doc, candidate, rule);
                    }
                    candidates.Add(candidate);
                }
            }

            // Validate all generated candidates against structural rules, dimensions, elevations, and spacing
            _validationService.ValidateAllCandidates(candidates, mepMap, rule);

            return candidates;
        }

        public List<MepElementDiagnostic> GenerateElementDiagnostics(
            List<MepElementInfo> mepElements, 
            List<SupportCandidate> candidates, 
            SupportRule rule)
        {
            var diagnostics = new List<MepElementDiagnostic>();

            var candidateGroups = candidates
                .Where(c => c.MepElementId != ElementId.InvalidElementId)
                .GroupBy(c => c.MepElementId)
                .ToDictionary(g => g.Key, g => g.ToList());

            foreach (var mep in mepElements)
            {
                candidateGroups.TryGetValue(mep.ElementId, out var elemCandidates);
                int candCount = elemCandidates?.Count ?? 0;

                string dimsText = mep.Category switch
                {
                    MepCategory.Pipe => $"Ø{mep.DiameterMm:F0} mm",
                    MepCategory.CableTray => $"{mep.WidthMm:F0} x {mep.HeightMm:F0} mm",
                    MepCategory.Duct => mep.Shape == DuctShape.Round ? $"Ø{mep.DiameterMm:F0} mm" : $"{mep.WidthMm:F0} x {mep.HeightMm:F0} mm",
                    _ => "N/A"
                };

                var diag = new MepElementDiagnostic
                {
                    ElementId = mep.ElementId,
                    Category = mep.Category,
                    CategoryName = mep.CategoryName,
                    FamilyName = mep.FamilyName,
                    TypeName = mep.TypeName,
                    DimensionsText = dimsText,
                    StartPoint = mep.StartPoint,
                    EndPoint = mep.EndPoint,
                    LengthMm = mep.LengthMm,
                    Slope = mep.Slope,
                    BoundaryDetectionStatus = mep.IsSupported ? "Valid" : (mep.BoundaryStatus ?? "Unsupported"),
                    IsSupported = mep.IsSupported,
                    InsulationThicknessMm = mep.InsulationThicknessMm,
                    ClearanceMm = rule.BoundaryOffsetMm,
                    ProposedSupportsCount = candCount,
                    PlacementStatus = mep.IsSupported ? "Calculated" : "Unsupported",
                    FailureReason = mep.UnsupportedReason
                };

                diagnostics.Add(diag);

                // Diagnostic log output
                _logger.LogInfo($"[DIAGNOSTIC] Elem #{diag.ElementIdDisplay} | {diag.CategoryName} | Type: {diag.TypeName} | Dims: {diag.DimensionsText} | Len: {diag.LengthMm:F0}mm | Slope: {diag.SlopeText} | Boundary: {diag.BoundaryDetectionStatus} | Supports: {diag.ProposedSupportsCount} | Status: {diag.PlacementStatus}" + (!string.IsNullOrEmpty(diag.FailureReason) ? $" | Reason: {diag.FailureReason}" : ""));
            }

            return diagnostics;
        }

        public void UpdateDiagnosticsPlacement(
            List<MepElementDiagnostic> diagnostics, 
            PlacementResult placementResult, 
            List<SupportCandidate> candidates)
        {
            var placedMepIds = new HashSet<ElementId>(
                candidates.Where(c => c.PlacedInstanceId != ElementId.InvalidElementId)
                          .Select(c => c.MepElementId)
            );

            foreach (var diag in diagnostics)
            {
                if (!diag.IsSupported)
                {
                    diag.PlacementStatus = "Unsupported";
                    continue;
                }

                if (placedMepIds.Contains(diag.ElementId))
                {
                    diag.PlacementStatus = "Placed";
                }
                else if (diag.ProposedSupportsCount > 0)
                {
                    diag.PlacementStatus = "Skipped/Failed";
                    if (string.IsNullOrEmpty(diag.FailureReason))
                    {
                        diag.FailureReason = "Support placement skipped due to clash or placement failure.";
                    }
                }
            }
        }

        public List<SupportCandidate> GenerateMultiLayerSupportCandidates(
            Document doc, 
            List<LayerMappingItem> mappedLayers, 
            List<MepElementInfo> mepElements, 
            SupportRule rule)
        {
            var candidates = new List<SupportCandidate>();
            var validLayers = mappedLayers.Where(l => l.IsAssigned && l.MepElementId != ElementId.InvalidElementId).OrderBy(l => l.LayerNumber).ToList();
            if (validLayers.Count == 0) return candidates;

            // Base layer is Layer 1 (Lowest Tray)
            var baseLayer = validLayers.First();
            var baseMep = mepElements.FirstOrDefault(m => m.ElementId == baseLayer.MepElementId) 
                          ?? mepElements.FirstOrDefault();

            if (baseMep == null) return candidates;

            var baseCandidates = _spacingEngine.CalculateSupportPositions(baseMep, rule);
            int idx = 1;

            foreach (var cand in baseCandidates)
            {
                cand.SupportId = $"ML-SUP-{idx:D4}";
                cand.IsMultiLayer = true;
                cand.LayerCount = validLayers.Count;
                cand.MappedTrayIds = validLayers.Select(l => l.MepElementId).ToList();

                if (rule.DynamicParameters != null && rule.DynamicParameters.Count > 0)
                {
                    cand.DynamicParameters = rule.DynamicParameters.ToList();
                }

                // Build layer elevations and details
                var details = new List<string>();
                double highestZMm = cand.ElevationMm;

                foreach (var layer in validLayers)
                {
                    var layerMep = mepElements.FirstOrDefault(m => m.ElementId == layer.MepElementId);

                    // Use curve projection to get the actual Z at the candidate's span
                    // position for this layer, rather than always using StartPoint.Z.
                    double layerElevMm = layerMep != null
                        ? GetLayerElevationAtPosition(layerMep, cand.Position)
                        : layer.ElevationMm;
                    
                    if (layerElevMm > highestZMm) highestZMm = layerElevMm;

                    cand.LayerElevationsMm[layer.LayerNumber] = layerElevMm;
                    details.Add($"L{layer.LayerNumber}: #{layer.MepElementId.GetIdValue()} ({layerElevMm:F0}mm)");
                }

                cand.LayerDetails = string.Join(" | ", details);

                // Detect structural floor/slab
                if (rule.DetectStructuralFloor)
                {
                    // Search upward from the highest tray level
                    var topSearchPoint = new XYZ(cand.Position.X, cand.Position.Y, highestZMm / 304.8);
                    cand.Position = topSearchPoint; // ray origin from top tier
                    _floorService.DetectFloorAndCalculateRod(doc, cand, rule);
                    // Reset position to base/primary tray position
                    cand.Position = new XYZ(cand.Position.X, cand.Position.Y, (cand.ElevationMm / 304.8));
                    // Recalculate rod length from base bearer channel up to the slab bottom face
                    if (cand.SlabBottomElevationMm > cand.ElevationMm)
                    {
                        cand.RodLengthMm = cand.SlabBottomElevationMm - cand.ElevationMm;
                    }
                }

                candidates.Add(cand);
                idx++;
            }

            return candidates;
        }

        public List<ChilledWaterPipeGroup> GroupChilledWaterPipes(List<MepElementInfo> pipes, SupportRule rule)
        {
            _logger.LogInfo($"Grouping {pipes.Count} Chilled Water pipes...");
            return _cwGroupingEngine.GroupPipes(pipes, rule);
        }

        public List<SupportCandidate> GenerateChilledWaterSupportCandidates(
            Document doc, 
            List<ChilledWaterPipeGroup> groups, 
            SupportRule rule)
        {
            var candidates = new List<SupportCandidate>();
            int counter = 1;

            foreach (var group in groups)
            {
                var groupCandidates = _cwGroupingEngine.CalculateGroupSupportCandidates(group, rule, ref counter);

                foreach (var cand in groupCandidates)
                {
                    if (rule.ChilledWaterSymbolIdValue > 0)
                    {
                        cand.FamilySymbolId = rule.ChilledWaterSymbolIdValue.ToElementIdCompat();
                    }
                    else if (rule.SelectedSymbolIdValue > 0)
                    {
                        cand.FamilySymbolId = rule.SelectedSymbolIdValue.ToElementIdCompat();
                    }

                    if (rule.DynamicParameters != null && rule.DynamicParameters.Count > 0)
                    {
                        cand.DynamicParameters = rule.DynamicParameters.ToList();
                    }

                    if (rule.DetectStructuralFloor)
                    {
                        _floorService.DetectFloorAndCalculateRod(doc, cand, rule);
                    }

                    candidates.Add(cand);
                }
            }

            return candidates;
        }


        public List<ClashResult> RunClashDetection(Document doc, List<SupportCandidate> candidates, List<MepElementInfo> mepElements, SupportRule rule)

        {
            _logger.LogInfo($"Running clash detection on {candidates.Count} candidates...");
            return _clashDetector.CheckClashes(doc, candidates, mepElements, rule);
        }

        public void UpdatePreview(Document doc, List<SupportCandidate> candidates)
        {
            _previewService.UpdatePreview(doc, candidates);
        }

        public void ClearPreview(Document doc)
        {
            _previewService.ClearPreview(doc);
        }

        public List<CombineServiceGroup> ArrangeCombinedServices(List<MepElementInfo> elements, SupportRule rule)
        {
            _logger.LogInfo($"Arranging combined services for {elements.Count} elements across multiple MEP categories...");
            return _combineEngine.ArrangeServices(elements, rule);
        }

        public List<SupportCandidate> GenerateCombineSupportCandidates(
            Document doc,
            List<CombineServiceGroup> groups,
            SupportRule rule)
        {
            var candidates = new List<SupportCandidate>();
            int counter = 0;

            foreach (var group in groups)
            {
                var groupCandidates = _combineEngine.CalculateCombineSupportCandidates(
                    doc,
                    group,
                    rule,
                    _floorService,
                    ref counter
                );

                foreach (var cand in groupCandidates)
                {
                    if (rule.CombineSymbolIdValue > 0)
                    {
                        cand.FamilySymbolId = rule.CombineSymbolIdValue.ToElementIdCompat();
                    }
                    else if (rule.SelectedSymbolIdValue > 0)
                    {
                        cand.FamilySymbolId = rule.SelectedSymbolIdValue.ToElementIdCompat();
                    }

                    if (rule.DynamicParameters != null && rule.DynamicParameters.Count > 0)
                    {
                        cand.DynamicParameters = rule.DynamicParameters.ToList();
                    }

                    candidates.Add(cand);
                }
            }

            return candidates;
        }

        public PlacementResult PlaceSupports(Document doc, List<SupportCandidate> candidates, SupportRule rule)
        {
            _logger.LogInfo($"Placing supports: {candidates.Count} candidates...");
            return _placementService.PlaceSupports(doc, candidates, rule);
        }

        public List<ElementId> PlaceDiagnosticMarkers(Document doc, List<SupportCandidate> candidates, SupportRule rule)
        {
            _logger.LogInfo($"Placing diagnostic markers for {candidates.Count} candidates...");
            return _placementService.PlaceDiagnosticMarkers(doc, candidates, rule);
        }
        /// <summary>
        /// Returns the actual Z elevation (in mm) of a MEP element's centreline at the
        /// horizontal position of <paramref name="candidatePos"/>.
        /// Uses <see cref="Curve.Project"/> to find the closest point on the element's
        /// centreline, which correctly handles sloped elements and avoids the bug of
        /// always returning <c>StartPoint.Z</c> for every span position.
        /// </summary>
        private static double GetLayerElevationAtPosition(MepElementInfo layerMep, XYZ candidatePos)
        {
            if (layerMep.CenterlineCurve != null)
            {
                try
                {
                    // Project the candidate position onto the layer's centreline curve.
                    // The resulting XYZPoint is the closest point on the curve and its
                    // Z coordinate is the correct elevation at that horizontal span.
                    IntersectionResult? proj = layerMep.CenterlineCurve.Project(candidatePos);
                    if (proj != null)
                        return proj.XYZPoint.Z * 304.8;
                }
                catch
                {
                    // Curve.Project can throw when the projection falls outside the bounded
                    // curve extent. Fall through to the midpoint fallback.
                }
            }

            // Fallback: average of start and end elevations gives a better result
            // than always using StartPoint.Z for all support positions.
            return ((layerMep.StartPoint.Z + layerMep.EndPoint.Z) / 2.0) * 304.8;
        }
    }
}
