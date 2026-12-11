using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows.Input;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using MEP_Hangers.Application.ExternalEvents;
using MEP_Hangers.Application.Workflows;
using MEP_Hangers.Domain.Enums;
using MEP_Hangers.Domain.Interfaces;
using MEP_Hangers.Domain.Models;
using MEP_Hangers.Infrastructure.Configuration;
using MEP_Hangers.Infrastructure.Logging;
using MEP_Hangers.Revit.Selection;

using System.Windows;
using System.Windows.Threading;

namespace MEP_Hangers.UI.ViewModels
{
    public class MainViewModel : INotifyPropertyChanged
    {
        private readonly UIApplication _uiapp;
        private readonly UIDocument _uidoc;
        private readonly Document _doc;
        private readonly IRevitExternalEventBroker _eventBroker;
        private readonly HangerWorkflowManager _workflowManager;
        private readonly IRevitSelectionService _selectionService;
        private readonly IMepElementReader _mepReader;
        private readonly ILogger _logger;
        private readonly IStructuralFloorService _floorService = new MEP_Hangers.Revit.Floors.StructuralFloorService();
        private readonly AppConfigManager _configManager = new AppConfigManager();
        private readonly AppSettings _appSettings;
        private double _lastCalculatedRodHeightMm = 0;
        private double _lastCwCalculatedRodHeightMm = 0;
        private double _lastCombineCalculatedRodHeightMm = 0;

        private string _lastSelectedMepId = "—";
        private string _lastMepLevel = "—";
        private string _lastDetectedFloorId = "—";
        private string _lastDetectedFloorName = "—";
        private string _lastDetectedFloorLevel = "—";
        private double _lastFloorUndersideMm = 0;
        private double _lastRodBottomElevationMm = 0;
        private string _lastFinalRodTopXyz = "—";
        private string _lastFloorConnectionStatus = "—";

        private MepCategory _selectedCategory = MepCategory.Pipe;
        private SelectionScope _selectedScope = SelectionScope.SelectedElements;
        private List<Element> _rawSelectedElements = new();
        private List<MepElementInfo> _analyzedMepElements = new();
        private MepElementDiagnostic? _selectedDiagnostic;

        private ProjectFamilyCategoryInfo? _selectedFamilyCategory;
        private ProjectFamilyInfo? _selectedFamily;
        private ProjectFamilySymbolInfo? _selectedSymbol;

        private string _statusText = "READY";
        private string _statusDetails = "Select category and pick elements in Revit to begin.";
        private bool _isBusy;
        private int _selectedElementsCount;
        private double _totalLengthMeters;

        private SupportCandidate? _selectedCandidate;
        private ClashResult? _selectedClash;
        private string _summarySystem = "-";
        private string _summaryLevel = "-";
        private string _summarySelectionInfo = "-";
        private string _selectedViewMode = "Clash View";
        private string _lastUpdateTime = DateTime.Now.ToString("dd/MM/yyyy hh:mm tt");
        private bool _showSupports = true;
        private bool _showSpacing = true;
        private bool _showFloor = true;
        private bool _showClashes = true;
        private string _rodFixedTo = "Top of Floor (Slab)";
        private double _elevationFromLevelMm = 3200.0;
        private LevelInfo? _selectedLevel;

        // Window reference for hide/show during Revit pick
        private static Window? _mainWindowRef;
        public static void RegisterMainWindow(Window window) => _mainWindowRef = window;

        // Combine Selection Fields
        private List<Element> _combineRawElements = new();
        private List<MepElementInfo> _combineAnalyzedElements = new();
        private ProjectFamilyInfo? _selectedCombineFamily;
        private ProjectFamilySymbolInfo? _selectedCombineSymbol;
        private string _combineFamilyCategory = "Generic Models";
        private int _combineSelectedCount;
        private string _combineStatusSummary = "No elements selected.";

        // Chilled Water Fields
        private List<Element> _chilledWaterRawElements = new();
        private List<MepElementInfo> _chilledWaterAnalyzedPipes = new();
        private ChilledWaterPipeGroup? _selectedChilledWaterGroup;
        private SupportCandidate? _selectedChilledWaterCandidate;
        private ProjectFamilyInfo? _selectedChilledWaterFamily;
        private ProjectFamilySymbolInfo? _selectedChilledWaterSymbol;
        private int _chilledWaterSelectedCount;
        private double _chilledWaterTotalLengthMeters;
        private string _chilledWaterSystemSummary = "Chilled Water (CHWS/CHWR)";
        private string _chilledWaterLevelSummary = "Level 1";

        public MainViewModel(UIApplication uiapp, IRevitExternalEventBroker eventBroker)

        {
            _uiapp = uiapp;
            _uidoc = uiapp.ActiveUIDocument;
            _doc = _uidoc.Document;
            _eventBroker = eventBroker;
            _logger = new FileLogger();
            _workflowManager = new HangerWorkflowManager(_logger);
            _selectionService = new RevitSelectionService();
            _mepReader = _workflowManager.ElementReader;

            SupportRule = new SupportRule();
            _appSettings = _configManager.LoadSettings();
            SupportRule.EnableManualExtraRodHeight = _appSettings.EnableManualExtraRodHeight;
            SupportRule.AdditionalRodHeightMm = _appSettings.AdditionalRodHeightMm;
            MepCategories = new ObservableCollection<MepCategory>((MepCategory[])Enum.GetValues(typeof(MepCategory)));
            SelectionScopes = new ObservableCollection<SelectionScope>((SelectionScope[])Enum.GetValues(typeof(SelectionScope)));

            ProjectFamilyCategories = new ObservableCollection<ProjectFamilyCategoryInfo>();
            AvailableFamilies = new ObservableCollection<ProjectFamilyInfo>();
            AvailableSymbols = new ObservableCollection<ProjectFamilySymbolInfo>();
            AvailableLevels = new ObservableCollection<LevelInfo>();

            Candidates = new ObservableCollection<SupportCandidate>();
            Clashes = new ObservableCollection<ClashResult>();
            ElementDiagnostics = new ObservableCollection<MepElementDiagnostic>();
            SelectedMepProperties = new ObservableCollection<MepPropertyItem>();
            CombineMepProperties = new ObservableCollection<MepPropertyItem>();
            ViewModes = new ObservableCollection<string> { "Candidates View", "Diagnostics View", "Clash View", "All View" };
            RodFixedToOptions = new ObservableCollection<string> { "Top of Floor (Slab)", "Bottom of Slab", "Center of Slab" };
            MultiLayerTypes = new ObservableCollection<string> { "3Layer", "2Layer", "4Layer", "Multi-Tier Hanger" };

            // Initialize Multi-Layer Mapping Items (Layer 1=Lowest, Layer 2=Middle, Layer 3=Highest)
            LayerMappings = new ObservableCollection<LayerMappingItem>
            {
                new LayerMappingItem { LayerNumber = 1, LayerName = "Layer 1", LayerDescription = "Lowest Tray", MepCategory = "Cable Tray", Status = "Pending" },
                new LayerMappingItem { LayerNumber = 2, LayerName = "Layer 2", LayerDescription = "Middle Tray", MepCategory = "Cable Tray", Status = "Pending" },
                new LayerMappingItem { LayerNumber = 3, LayerName = "Layer 3", LayerDescription = "Highest Tray", MepCategory = "Cable Tray", Status = "Pending" }
            };

            // Initialize Boundary Rules Table
            BoundaryRules = new ObservableCollection<BoundaryRuleItem>
            {
                new BoundaryRuleItem { CategoryName = "Cable Tray", Icon = "🔌", IncludeInsulation = false, InsulationText = "—", BoundaryOffsetMm = 0.5, TotalBoundaryPreview = "+ 0.5 mm" },
                new BoundaryRuleItem { CategoryName = "Duct", Icon = "💨", IncludeInsulation = true, InsulationText = "Auto (From Element)", BoundaryOffsetMm = 50.0, TotalBoundaryPreview = "Insulation + 50 mm" },
                new BoundaryRuleItem { CategoryName = "Pipe", Icon = "🚰", IncludeInsulation = true, InsulationText = "Auto (From Element)", BoundaryOffsetMm = 25.0, TotalBoundaryPreview = "Insulation + 25 mm" },
                new BoundaryRuleItem { CategoryName = "Uninsulated Pipe", Icon = "⚪", IncludeInsulation = false, InsulationText = "—", BoundaryOffsetMm = 25.0, TotalBoundaryPreview = "+ 25 mm" }
            };

            // Commands
            PickElementsCommand = new RelayCommand(ExecutePickElements, () => !IsBusy);
            AutoDetectElementsCommand = new RelayCommand(ExecuteAutoDetect, () => !IsBusy);
            ClearSelectionCommand = new RelayCommand(ExecuteClearSelection, () => !IsBusy && SelectedElementsCount > 0);
            RefreshFamiliesCommand = new RelayCommand(ExecuteRefreshFamilies, () => !IsBusy);
            PreviewSupportsCommand = new RelayCommand(ExecutePreviewSupports, () => !IsBusy && SelectedElementsCount > 0 && SelectedSymbol != null);
            CheckClashesCommand = new RelayCommand(ExecuteCheckClashes, () => !IsBusy && Candidates.Count > 0);
            PlaceSupportsCommand = new RelayCommand(ExecutePlaceSupports, () => !IsBusy && Candidates.Count > 0 && SelectedSymbol != null);
            SelectElementInRevitCommand = new RelayCommand<object>(ExecuteSelectElementInRevit);
            ExportReportCommand = new RelayCommand(ExecuteExportReport, () => Candidates.Count > 0 || Clashes.Count > 0);
            EditRulesCommand = new RelayCommand(ExecuteEditRules);
            LoadFamiliesCommand = new RelayCommand(ExecuteRefreshFamilies);
            SettingsCommand = new RelayCommand(() => TaskDialog.Show("Settings", "MEP Hangers v2.0 - Configuration Settings"));
            HelpCommand = new RelayCommand(() => TaskDialog.Show("Help", "MEP Hangers Workflow:\n1. Select MEP Category & Scope\n2. Pick Elements\n3. Select Hanger Family & Type\n4. Configure Spacing & Floor detection\n5. Preview Supports & Check Clashes\n6. Place Supports"));

            // Multi-Layer Commands
            PickLayer1Command = new RelayCommand(() => ExecutePickLayer(1), () => !IsBusy);
            PickLayer2Command = new RelayCommand(() => ExecutePickLayer(2), () => !IsBusy);
            PickLayer3Command = new RelayCommand(() => ExecutePickLayer(3), () => !IsBusy);
            PickLayerParamCommand = new RelayCommand<object>(ExecutePickLayerParam, _ => !IsBusy);
            ValidateMappingCommand = new RelayCommand(ExecuteValidateMapping, () => !IsBusy);
            PreviewLayersCommand = new RelayCommand(ExecutePreviewSupports, () => !IsBusy && SelectedSymbol != null);
            Rotate90Command = new RelayCommand(ExecuteRotate90, () => !IsBusy);

            // Chilled Water Collections & Commands
            ChilledWaterGroups = new ObservableCollection<ChilledWaterPipeGroup>();
            ChilledWaterCandidates = new ObservableCollection<SupportCandidate>();
            ChilledWaterClashes = new ObservableCollection<ClashResult>();
            ChilledWaterFamilies = new ObservableCollection<ProjectFamilyInfo>();
            ChilledWaterSymbols = new ObservableCollection<ProjectFamilySymbolInfo>();

            // Combine Selection Collections
            CombineServiceGroups = new ObservableCollection<CombineServiceGroup>();
            CombineCandidates    = new ObservableCollection<SupportCandidate>();
            CombineClashes       = new ObservableCollection<ClashResult>();
            CombineFamilies      = new ObservableCollection<ProjectFamilyInfo>();
            CombineSymbols       = new ObservableCollection<ProjectFamilySymbolInfo>();

            // Dynamic Parameters Collections
            SelectedTypeParameters = new ObservableCollection<DynamicFamilyParameter>();
            ChilledWaterTypeParameters = new ObservableCollection<DynamicFamilyParameter>();
            CombineTypeParameters = new ObservableCollection<DynamicFamilyParameter>();

            PickChilledWaterPipesCommand = new RelayCommand(ExecutePickChilledWaterPipes, () => !IsBusy);
            PreviewChilledWaterSupportsCommand = new RelayCommand(ExecutePreviewChilledWaterSupports, () => !IsBusy && ChilledWaterGroups.Count > 0 && SelectedChilledWaterSymbol != null);
            CheckChilledWaterClashesCommand = new RelayCommand(ExecuteCheckChilledWaterClashes, () => !IsBusy && ChilledWaterCandidates.Count > 0);
            PlaceChilledWaterSupportsCommand = new RelayCommand(ExecutePlaceChilledWaterSupports, () => !IsBusy && ChilledWaterCandidates.Count > 0 && SelectedChilledWaterSymbol != null);
            ClearChilledWaterCommand = new RelayCommand(ExecuteClearChilledWater, () => !IsBusy && (ChilledWaterGroups.Count > 0 || ChilledWaterCandidates.Count > 0));
            SelectChilledWaterGroupInRevitCommand = new RelayCommand<object>(ExecuteSelectChilledWaterGroup);

            // Combine Selection Commands
            PickCombineElementsCommand        = new RelayCommand(ExecutePickCombineElements, () => !IsBusy);
            CombineSelectionCommand           = new RelayCommand(ExecuteCombineSelection, () => !IsBusy && _combineRawElements.Count > 0);
            ArrangeServicesCommand            = new RelayCommand(ExecuteArrangeServices, () => !IsBusy && CombineServiceGroups.Count > 0);
            PreviewCombineSupportsCommand     = new RelayCommand(ExecutePreviewCombineSupports, () => !IsBusy && CombineServiceGroups.Count > 0 && SelectedCombineSymbol != null);
            CheckCombineClashesCommand        = new RelayCommand(ExecuteCheckCombineClashes, () => !IsBusy && CombineCandidates.Count > 0);
            PlaceCombineSupportsCommand       = new RelayCommand(ExecutePlaceCombineSupports, () => !IsBusy && CombineCandidates.Count > 0 && SelectedCombineSymbol != null);
            ClearCombineSelectionCommand      = new RelayCommand(ExecuteClearCombineSelection, () => !IsBusy);

            // Initial load
            ApplyCategoryDefaults();
            ExecuteRefreshFamilies();
        }

        public SupportRule SupportRule { get; }
        public ObservableCollection<MepCategory> MepCategories { get; }
        public ObservableCollection<SelectionScope> SelectionScopes { get; }
        public ObservableCollection<string> ViewModes { get; }
        public ObservableCollection<string> RodFixedToOptions { get; }
        public ObservableCollection<string> MultiLayerTypes { get; }
        public ObservableCollection<BoundaryRuleItem> BoundaryRules { get; }
        public ObservableCollection<LayerMappingItem> LayerMappings { get; }

        public ObservableCollection<ProjectFamilyCategoryInfo> ProjectFamilyCategories { get; }
        public ObservableCollection<ProjectFamilyInfo> AvailableFamilies { get; }
        public ObservableCollection<ProjectFamilySymbolInfo> AvailableSymbols { get; }
        public ObservableCollection<LevelInfo> AvailableLevels { get; }

        public ObservableCollection<DynamicFamilyParameter> SelectedTypeParameters { get; }
        public ObservableCollection<DynamicFamilyParameter> ChilledWaterTypeParameters { get; }
        public ObservableCollection<DynamicFamilyParameter> CombineTypeParameters { get; }
        public bool HasSelectedTypeParameters => SelectedTypeParameters.Count > 0;
        public bool HasChilledWaterTypeParameters => ChilledWaterTypeParameters.Count > 0;
        public bool HasCombineTypeParameters => CombineTypeParameters.Count > 0;

        public ObservableCollection<SupportCandidate> Candidates { get; }
        public ObservableCollection<ClashResult> Clashes { get; }
        public ObservableCollection<MepElementDiagnostic> ElementDiagnostics { get; }

        // MEP Element Revit Properties panel (populated after pick)
        public ObservableCollection<MepPropertyItem> SelectedMepProperties { get; }

        // Combine MEP Properties panel (populated after Combine pick)
        public ObservableCollection<MepPropertyItem> CombineMepProperties { get; }
        public bool HasCombineMepProperties => CombineMepProperties.Count > 0;

        // Chilled Water Collections
        public ObservableCollection<ChilledWaterPipeGroup> ChilledWaterGroups { get; }
        public ObservableCollection<SupportCandidate> ChilledWaterCandidates { get; }
        public ObservableCollection<ClashResult> ChilledWaterClashes { get; }
        public ObservableCollection<ProjectFamilyInfo> ChilledWaterFamilies { get; }
        public ObservableCollection<ProjectFamilySymbolInfo> ChilledWaterSymbols { get; }


        public bool EnableMultiLayerSupport
        {
            get => SupportRule.EnableMultiLayerSupport;

            set
            {
                if (SupportRule.EnableMultiLayerSupport != value)
                {
                    SupportRule.EnableMultiLayerSupport = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(IsMultiLayerActive));
                }
            }
        }

        public bool IsMultiLayerActive => EnableMultiLayerSupport;

        public string SelectedMultiLayerType
        {
            get => SupportRule.MultiLayerSupportType;
            set
            {
                if (SupportRule.MultiLayerSupportType != value)
                {
                    SupportRule.MultiLayerSupportType = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool IsAutomaticMapping
        {
            get => !SupportRule.IsManualLayerMapping;
            set
            {
                SupportRule.IsManualLayerMapping = !value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsManualMapping));
            }
        }

        public bool IsManualMapping
        {
            get => SupportRule.IsManualLayerMapping;
            set
            {
                SupportRule.IsManualLayerMapping = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsAutomaticMapping));
            }
        }

        public MepCategory SelectedCategory
        {
            get => _selectedCategory;
            set
            {
                if (_selectedCategory != value)
                {
                    _selectedCategory = value;
                    OnPropertyChanged();
                    SupportRule.MepCategory = value;
                    ApplyCategoryDefaults();
                    ExecuteClearSelection();
                    FilterFamilyCategoriesForActiveCategory();
                    SummarySelectionInfo = $"{value} Only";

                    // Auto-enable multi-layer option visibility when CableTray is chosen
                    if (value == MepCategory.CableTray)
                    {
                        SupportRule.TargetFamilyCategory = "Generic Models";
                    }
                }
            }
        }

        public bool IsElevationSourceGeometry
        {
            get => SupportRule.ElevationSource == "Actual MEP Geometry";
            set
            {
                if (value)
                {
                    SupportRule.ElevationSource = "Actual MEP Geometry";
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(IsElevationSourceLevel));
                    OnPropertyChanged(nameof(IsElevationSourceManual));
                }
            }
        }

        public bool IsElevationSourceLevel
        {
            get => SupportRule.ElevationSource == "Level";
            set
            {
                if (value)
                {
                    SupportRule.ElevationSource = "Level";
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(IsElevationSourceGeometry));
                    OnPropertyChanged(nameof(IsElevationSourceManual));
                }
            }
        }

        public bool IsElevationSourceManual
        {
            get => SupportRule.ElevationSource == "Manual";
            set
            {
                if (value)
                {
                    SupportRule.ElevationSource = "Manual";
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(IsElevationSourceGeometry));
                    OnPropertyChanged(nameof(IsElevationSourceLevel));
                }
            }
        }

        public bool UseIndividualElementElevation
        {
            get => SupportRule.UseIndividualElementElevation;
            set { SupportRule.UseIndividualElementElevation = value; OnPropertyChanged(); }
        }

        public bool CalculateCenterAutomatically
        {
            get => SupportRule.CalculateCenterAutomatically;
            set { SupportRule.CalculateCenterAutomatically = value; OnPropertyChanged(); }
        }

        public bool IncludeInsulation
        {
            get => SupportRule.IncludeInsulation;
            set { SupportRule.IncludeInsulation = value; OnPropertyChanged(); }
        }

        public double PipeClearanceMm
        {
            get => SupportRule.PipeClearanceMm;
            set { SupportRule.PipeClearanceMm = value; OnPropertyChanged(); }
        }

        public double CableTrayClearanceMm
        {
            get => SupportRule.CableTrayClearanceMm;
            set { SupportRule.CableTrayClearanceMm = value; OnPropertyChanged(); }
        }

        public double DuctClearanceMm
        {
            get => SupportRule.DuctClearanceMm;
            set { SupportRule.DuctClearanceMm = value; OnPropertyChanged(); }
        }

        // Fix Issue 3: Proxy properties for spacing/offset with INotifyPropertyChanged support
        public double SupportSpacingMm
        {
            get => SupportRule.SupportSpacingMm;
            set
            {
                if (Math.Abs(SupportRule.SupportSpacingMm - value) > 0.001)
                {
                    SupportRule.SupportSpacingMm = value;
                    OnPropertyChanged();
                }
            }
        }

        public double FirstOffsetMm
        {
            get => SupportRule.FirstOffsetMm;
            set
            {
                if (Math.Abs(SupportRule.FirstOffsetMm - value) > 0.001)
                {
                    SupportRule.FirstOffsetMm = value;
                    OnPropertyChanged();
                }
            }
        }

        public double LastOffsetMm
        {
            get => SupportRule.LastOffsetMm;
            set
            {
                if (Math.Abs(SupportRule.LastOffsetMm - value) > 0.001)
                {
                    SupportRule.LastOffsetMm = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool PlaceNearBothEnds
        {
            get => SupportRule.PlaceNearBothEnds;
            set { SupportRule.PlaceNearBothEnds = value; OnPropertyChanged(); }
        }

        // Side Clearance (Left & Right) and Support Width adjustable properties
        private double _sideClearanceMm = 10.0;
        public double SideClearanceMm
        {
            get => _sideClearanceMm;
            set
            {
                if (Math.Abs(_sideClearanceMm - value) > 0.001)
                {
                    _sideClearanceMm = value;
                    SupportRule.SideClearanceMm = value;
                    OnPropertyChanged();
                    RecalculateTab1SupportWidth();
                }
            }
        }

        private double _channelOverhangMm = 20.0;
        public double ChannelOverhangMm
        {
            get => _channelOverhangMm;
            set
            {
                if (Math.Abs(_channelOverhangMm - value) > 0.001)
                {
                    _channelOverhangMm = value;
                    SupportRule.ChannelOverhangMm = value;
                    OnPropertyChanged();
                    RecalculateTab1SupportWidth();
                }
            }
        }

        private double _calculatedSupportWidthMm;
        public double CalculatedSupportWidthMm
        {
            get => _calculatedSupportWidthMm;
            set
            {
                if (Math.Abs(_calculatedSupportWidthMm - value) > 0.001)
                {
                    _calculatedSupportWidthMm = value;
                    OnPropertyChanged();
                    // If user manually edits support width directly, back-calculate side clearance: (width - serviceSize) / 2
                    if (_calculatedServiceWidthMm > 0 && value > _calculatedServiceWidthMm)
                    {
                        double computedClr = Math.Round((value - _calculatedServiceWidthMm) / 2.0, 1);
                        _sideClearanceMm = computedClr;
                        SupportRule.SideClearanceMm = computedClr;
                        OnPropertyChanged(nameof(SideClearanceMm));
                    }
                    double totalChannel = value + (2.0 * ChannelOverhangMm);
                    UpdateDynamicParametersFromMep(SelectedTypeParameters, ElevationFromLevelMm, totalChannel, value, ChannelOverhangMm, SideClearanceMm, SelectedLevel, _lastCalculatedRodHeightMm);
                }
            }
        }

        private double _calculatedServiceWidthMm;
        public double CalculatedServiceWidthMm
        {
            get => _calculatedServiceWidthMm;
            set
            {
                if (Math.Abs(_calculatedServiceWidthMm - value) > 0.001)
                {
                    _calculatedServiceWidthMm = value;
                    OnPropertyChanged();
                }
            }
        }

        /// <summary>
        /// Calculated rod height (mm) shown in the UI after element selection.
        /// H = Floor Bottom Elevation − Hanger Connection Elevation
        /// Updates automatically when Standard pick, Chilled Water pick or Combine pick completes.
        /// </summary>
        public double CalculatedRodHeightMm
        {
            get
            {
                // Return the most-recently calculated value across all three modes
                if (_lastCalculatedRodHeightMm > 0)      return Math.Round(_lastCalculatedRodHeightMm, 1);
                if (_lastCwCalculatedRodHeightMm > 0)    return Math.Round(_lastCwCalculatedRodHeightMm, 1);
                if (_lastCombineCalculatedRodHeightMm > 0) return Math.Round(_lastCombineCalculatedRodHeightMm, 1);
                return 0;
            }
        }

        /// <summary>
        /// Display string for CalculatedRodHeightMm shown in the UI.
        /// Shows "— mm" (dash) when no element has been selected yet.
        /// </summary>
        public string CalculatedRodHeightDisplay =>
            CalculatedRodHeightMm > 0
                ? $"{CalculatedRodHeightMm:F0} mm"
                : "— mm";

        // ── 9 User-Requested Floor & Rod Diagnostic Properties ────────────────────
        public string SelectedMepElementIdDisplay => _lastSelectedMepId;
        public string MepLevelDisplay => _lastMepLevel;
        public string DetectedFloorIdDisplay => _lastDetectedFloorId;
        public string DetectedFloorNameDisplay => _lastDetectedFloorName;
        public string DetectedFloorLevelDisplay => _lastDetectedFloorLevel;
        public string ActualFloorUndersideDisplay => _lastFloorUndersideMm > 0 ? $"{_lastFloorUndersideMm:F0} mm" : "—";
        public string RodBottomElevationDisplay => _lastRodBottomElevationMm > 0 ? $"{_lastRodBottomElevationMm:F0} mm" : "—";
        private string _lastActualRodLengthText = "— (Not Placed)";
        public string FinalRodTopXyzDisplay => _lastFinalRodTopXyz;
        public string FloorConnectionStatusDisplay => _lastFloorConnectionStatus;
        public string ActualRodLengthDisplay => _lastActualRodLengthText;

        public void UpdateDiagnosticDisplayFromCandidate(SupportCandidate? cand)
        {
            if (cand == null) return;
            _lastSelectedMepId = cand.MepElementIdText;
            _lastMepLevel = cand.MepLevelText;
            _lastDetectedFloorId = cand.DetectedFloorIdText;
            _lastDetectedFloorName = cand.SlabName;
            _lastDetectedFloorLevel = cand.DetectedFloorLevelText;
            _lastFloorUndersideMm = cand.SlabBottomElevationMm;
            _lastRodBottomElevationMm = cand.RodBottomElevationMm;
            _lastFinalRodTopXyz = cand.FinalRodTopXyzText;
            _lastFloorConnectionStatus = cand.FloorConnectionStatus;
            _lastActualRodLengthText = cand.ActualRodLengthText;
            if (cand.RodLengthMm > 0)
            {
                _lastCalculatedRodHeightMm = cand.RodLengthMm;
            }

            OnPropertyChanged(nameof(SelectedMepElementIdDisplay));
            OnPropertyChanged(nameof(MepLevelDisplay));
            OnPropertyChanged(nameof(DetectedFloorIdDisplay));
            OnPropertyChanged(nameof(DetectedFloorNameDisplay));
            OnPropertyChanged(nameof(DetectedFloorLevelDisplay));
            OnPropertyChanged(nameof(ActualFloorUndersideDisplay));
            OnPropertyChanged(nameof(RodBottomElevationDisplay));
            OnPropertyChanged(nameof(FinalRodTopXyzDisplay));
            OnPropertyChanged(nameof(FloorConnectionStatusDisplay));
            OnPropertyChanged(nameof(ActualRodLengthDisplay));
            OnPropertyChanged(nameof(CalculatedRodHeightMm));
            OnPropertyChanged(nameof(CalculatedRodHeightDisplay));
        }

        public bool EnableManualExtraRodHeight
        {
            get => SupportRule.EnableManualExtraRodHeight;
            set
            {
                if (SupportRule.EnableManualExtraRodHeight != value)
                {
                    SupportRule.EnableManualExtraRodHeight = value;
                    OnPropertyChanged();
                    SaveRodExtraSettings();
                }
            }
        }

        public double AdditionalRodHeightMm
        {
            get => SupportRule.AdditionalRodHeightMm;
            set
            {
                if (Math.Abs(SupportRule.AdditionalRodHeightMm - value) > 0.001)
                {
                    SupportRule.AdditionalRodHeightMm = value;
                    OnPropertyChanged();
                    SaveRodExtraSettings();
                }
            }
        }

        private void SaveRodExtraSettings()
        {
            _appSettings.EnableManualExtraRodHeight = SupportRule.EnableManualExtraRodHeight;
            _appSettings.AdditionalRodHeightMm = SupportRule.AdditionalRodHeightMm;
            _configManager.SaveSettings(_appSettings);
        }

        private int _selectedTabIndex;
        private bool _standardRotate90Degrees = true;

        public int SelectedTabIndex
        {
            get => _selectedTabIndex;
            set
            {
                if (_selectedTabIndex != value)
                {
                    if (_selectedTabIndex == 0)
                    {
                        _standardRotate90Degrees = SupportRule.Rotate90Degrees;
                    }
                    _selectedTabIndex = value;
                    OnPropertyChanged();

                    // Turn off 90-degree rotation for Chilled Water (1) and Combine Selection (2)
                    if (value == 1 || value == 2)
                    {
                        Rotate90Degrees = false;
                    }
                    else if (value == 0)
                    {
                        Rotate90Degrees = _standardRotate90Degrees;
                    }
                }
            }
        }

        public bool Rotate90Degrees
        {
            get => SupportRule.Rotate90Degrees;
            set
            {
                if (SupportRule.Rotate90Degrees != value)
                {
                    SupportRule.Rotate90Degrees = value;
                    if (_selectedTabIndex == 0)
                    {
                        _standardRotate90Degrees = value;
                    }
                    OnPropertyChanged();
                }
            }
        }

        public SelectionScope SelectedScope
        {
            get => _selectedScope;
            set
            {
                if (_selectedScope != value)
                {
                    _selectedScope = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(IsScopeSelectedElements));
                    OnPropertyChanged(nameof(IsScopeActiveView));
                    OnPropertyChanged(nameof(IsScopeEntireModel));
                }
            }
        }

        public bool IsScopeSelectedElements
        {
            get => SelectedScope == SelectionScope.SelectedElements;
            set { if (value) SelectedScope = SelectionScope.SelectedElements; }
        }

        public bool IsScopeActiveView
        {
            get => SelectedScope == SelectionScope.ActiveView;
            set { if (value) SelectedScope = SelectionScope.ActiveView; }
        }

        public bool IsScopeEntireModel
        {
            get => SelectedScope == SelectionScope.EntireModel;
            set { if (value) SelectedScope = SelectionScope.EntireModel; }
        }

        public ProjectFamilyCategoryInfo? SelectedFamilyCategory
        {
            get => _selectedFamilyCategory;
            set
            {
                _selectedFamilyCategory = value;
                OnPropertyChanged();
                UpdateAvailableFamilies();
            }
        }

        public ProjectFamilyInfo? SelectedFamily
        {
            get => _selectedFamily;
            set
            {
                _selectedFamily = value;
                OnPropertyChanged();
                UpdateAvailableSymbols();
            }
        }

        public ProjectFamilySymbolInfo? SelectedSymbol
        {
            get => _selectedSymbol;
            set
            {
                _selectedSymbol = value;
                OnPropertyChanged();
                if (value != null)
                {
                    SupportRule.SelectedFamilyName = value.FamilyName;
                    SupportRule.SelectedTypeName = value.SymbolName;
                    SupportRule.SelectedSymbolIdValue = value.SymbolId.GetIdValue();
                }
                LoadParametersForSelectedSymbol(value);
            }
        }

        /// <summary>
        /// Recalculates Tab 1 support width and rod centers from current MEP element size + SideClearanceMm (left & right).
        /// </summary>
        public void RecalculateTab1SupportWidth()
        {
            if (_analyzedMepElements == null || _analyzedMepElements.Count == 0) return;

            var firstElem = _analyzedMepElements.FirstOrDefault();
            if (firstElem == null) return;

            double serviceWidth = firstElem.Category switch
            {
                MepCategory.CableTray => firstElem.WidthMm,
                MepCategory.Duct => firstElem.Shape == DuctShape.Round 
                    ? firstElem.DiameterMm + (2 * firstElem.InsulationThicknessMm)
                    : firstElem.WidthMm + (2 * firstElem.InsulationThicknessMm),
                MepCategory.Pipe => firstElem.DiameterMm + (2 * firstElem.InsulationThicknessMm),
                _ => firstElem.WidthMm > 0 ? firstElem.WidthMm : firstElem.DiameterMm
            };

            CalculatedServiceWidthMm = serviceWidth;
            double rodCenters = serviceWidth + (2.0 * SideClearanceMm);
            double totalChannel = rodCenters + (2.0 * ChannelOverhangMm);
            _calculatedSupportWidthMm = rodCenters;
            OnPropertyChanged(nameof(CalculatedSupportWidthMm));

            UpdateDynamicParametersFromMep(SelectedTypeParameters, ElevationFromLevelMm, totalChannel, rodCenters, ChannelOverhangMm, SideClearanceMm, SelectedLevel, _lastCalculatedRodHeightMm);
        }

        /// <summary>
        /// Calibrates and populates dynamic family parameters (Offset from Host, Elevation from Level, CHANNEL 1- BOS, WIDTH, HANGER CHANNEL LENGTH, Overhang, Clearance)
        /// from the analyzed MEP element dimensions and elevations.
        /// </summary>
        private void UpdateDynamicParametersFromMep(
            ObservableCollection<DynamicFamilyParameter> parameters,
            double hangerElevFromLevelMm,
            double channelLengthMm,
            double rodCentersMm = 0,
            double overhangMm = 0,
            double clearanceMm = 0,
            LevelInfo? hostLevel = null,
            double calculatedRodHeightMm = 0)
        {
            if (parameters == null || parameters.Count == 0) return;

            if (overhangMm <= 0) overhangMm = 20.0;
            if (clearanceMm <= 0) clearanceMm = 10.0;
            if (rodCentersMm <= 0 && channelLengthMm > (2 * overhangMm))
            {
                rodCentersMm = channelLengthMm - (2 * overhangMm);
            }
            else if (rodCentersMm <= 0)
            {
                rodCentersMm = channelLengthMm;
            }

            bool hasChannelLengthParam = parameters.Any(p =>
                p.Name.Equals("HANGER CHANNEL LENGTH", StringComparison.OrdinalIgnoreCase) ||
                p.Name.Equals("HANGER_CHANNEL_LENGTH", StringComparison.OrdinalIgnoreCase) ||
                p.Name.Equals("Hanger Channel Length", StringComparison.OrdinalIgnoreCase) ||
                p.Name.Equals("Channel Length", StringComparison.OrdinalIgnoreCase) ||
                p.Name.Equals("Bearer Length", StringComparison.OrdinalIgnoreCase) ||
                p.Name.Equals("Trapeze Length", StringComparison.OrdinalIgnoreCase) ||
                p.Name.Equals("Frame Width", StringComparison.OrdinalIgnoreCase) ||
                p.Name.Equals("Overall Width", StringComparison.OrdinalIgnoreCase) ||
                p.Name.Equals("Span", StringComparison.OrdinalIgnoreCase) ||
                p.Name.Equals("Group Span", StringComparison.OrdinalIgnoreCase) ||
                p.Name.Equals("Length", StringComparison.OrdinalIgnoreCase));

            foreach (var p in parameters)
            {
                string name = p.Name.Trim();

                // Level / Host parameter
                if (p.StorageType == StorageType.ElementId || p.StorageType == StorageType.String)
                {
                    if (name.Equals("Level", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Host", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Reference Level", StringComparison.OrdinalIgnoreCase))
                    {
                        if (hostLevel != null && !string.IsNullOrWhiteSpace(hostLevel.Name))
                        {
                            p.StringValue = hostLevel.Name;
                        }
                    }
                }

                if (p.StorageType == StorageType.Double)
                {
                    p.IsReadOnly = false; // Ensure user can edit in UI

                    // Elevation and Offset parameters
                    if (name.Equals("Elevation from Level", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Offset from Host", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Elevation", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Offset", StringComparison.OrdinalIgnoreCase) ||
                        name.IndexOf("CHANNEL 1- BOS", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        name.IndexOf("CHANNEL 1 - BOS", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        name.IndexOf("BOS 1", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        (name.IndexOf("BOS", StringComparison.OrdinalIgnoreCase) >= 0 && name.IndexOf("2", StringComparison.OrdinalIgnoreCase) < 0 && name.IndexOf("3", StringComparison.OrdinalIgnoreCase) < 0))
                    {
                        p.DisplayDoubleValue = Math.Round(hangerElevFromLevelMm, 1);
                    }
                    // Channel Length (Overall bearer channel width)
                    else if (channelLengthMm > 0 && (
                        name.Equals("HANGER CHANNEL LENGTH", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("HANGER_CHANNEL_LENGTH", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Hanger Channel Length", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Channel Length", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Bearer Length", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Trapeze Length", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Frame Width", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Overall Width", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Group Span", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Span", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Length", StringComparison.OrdinalIgnoreCase)))
                    {
                        p.DisplayDoubleValue = Math.Round(channelLengthMm, 1);
                    }
                    // Rod Centers / WIDTH (distance between rods) — also covers tray/duct/pipe width params
                    else if (rodCentersMm > 0 && (
                        name.Equals("WIDTH", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Width", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("W", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Rod Centers", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Rod_Centers", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Rod Spacing", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Rod_Spacing", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("C-C Rods", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Rod Center to Center", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("RoundWidth", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Round Width", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Tray Width", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("TrayWidth", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Tray_Width", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Cable Tray Width", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("CableTrayWidth", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Duct Width", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("DuctWidth", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Pipe Diameter", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Pipe Size", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Trapeze Width", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Bearer Width", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Support Width", StringComparison.OrdinalIgnoreCase)))
                    {
                        double wVal = hasChannelLengthParam ? rodCentersMm : channelLengthMm;
                        p.DisplayDoubleValue = Math.Round(wVal, 1);
                        // Ensure placement step 8 uses this computed value, not the family default
                        p.IsModifiedByUser = false;
                    }
                    // Overhang
                    else if (overhangMm > 0 && (
                        name.Equals("Overhang", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Channel Overhang", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Channel_Overhang", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Beam Overhang", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Extension", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Rod to End", StringComparison.OrdinalIgnoreCase)))
                    {
                        p.DisplayDoubleValue = Math.Round(overhangMm, 1);
                    }
                    // Clearance
                    else if (clearanceMm > 0 && (
                        name.Equals("Rod-to-Service Clearance", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Pipe to Rod Clearance", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Pipe_Rod_Clearance", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Side Clearance", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Rod Clearance", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Clearance", StringComparison.OrdinalIgnoreCase)))
                    {
                        p.DisplayDoubleValue = Math.Round(clearanceMm, 1);
                    }
                    // Threaded Rod Height / Length (Fixed to Floor Bottom Elevation - Hanger Connection Elevation)
                    else if (calculatedRodHeightMm > 0 && IsRodLengthParameterName(name))
                    {
                        p.DisplayDoubleValue = Math.Round(calculatedRodHeightMm, 1);
                        p.IsModifiedByUser = false;
                    }
                }
            }

            SupportRule.DynamicParameters = parameters.ToList();
        }

        private static bool IsRodLengthParameterName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            string n = name.ToLowerInvariant();
            if (n.Contains("dia") || n.Contains("center") || n.Contains("spacing") || n.Contains("clearance") || n.Contains("overhang"))
                return false;

            if (n.Contains("rod") && (n.Contains("length") || n.Contains("height") || n.Contains("drop") ||
                                      n.Contains("ext") || n.Contains("size") || n.Contains("dim") ||
                                      n.EndsWith("1") || n.EndsWith("2") || n.EndsWith("l") || n.EndsWith("r") ||
                                      n.EndsWith(" left") || n.EndsWith(" right")))
            {
                return true;
            }

            return n.Equals("rod length") || n.Equals("rodlength") || n.Equals("rod_length") ||
                   n.Equals("hanger length") || n.Equals("drop length") || n.Equals("drop height") ||
                   n.Equals("hanger height") || n.Equals("rod height") || n.Equals("hanger rod length") ||
                   n.Equals("hanger_rod_length") || n.Equals("rod") || n.Equals("rod 1") || n.Equals("rod 2") ||
                   n.Equals("rod1") || n.Equals("rod2") || n.Equals("rod 1 length") || n.Equals("rod 2 length") ||
                   n.Equals("rod_1_length") || n.Equals("rod_2_length");
        }

        public void LoadParametersForSelectedSymbol(ProjectFamilySymbolInfo? symbolInfo)
        {
            var dispatcher = _mainWindowRef?.Dispatcher ?? System.Windows.Application.Current?.Dispatcher;
            Action action = () =>
            {
                SelectedTypeParameters.Clear();
                if (symbolInfo == null || symbolInfo.SymbolId == ElementId.InvalidElementId)
                {
                    OnPropertyChanged(nameof(HasSelectedTypeParameters));
                    return;
                }

                try
                {
                    var parameters = _workflowManager.GetSymbolDimensionParameters(_doc, symbolInfo.SymbolId);
                    foreach (var p in parameters)
                    {
                        p.PropertyChanged += (s, e) =>
                        {
                            SupportRule.DynamicParameters = SelectedTypeParameters.ToList();
                        };
                        SelectedTypeParameters.Add(p);
                    }
                    OnPropertyChanged(nameof(HasSelectedTypeParameters));

                    // If elements have already been picked, immediately calibrate dynamic parameters!
                    if (_analyzedMepElements.Count > 0)
                    {
                        var firstElem = _analyzedMepElements.First();
                        double hostFloorElevationMm = SelectedLevel != null && !SelectedLevel.IsAuto
                            ? SelectedLevel.ElevationMm
                            : firstElem.LevelElevationMm;
                        double relBottomMm = firstElem.WorldBottomElevationMm - hostFloorElevationMm;

                        double rodClrMm = SupportRule.SideClearanceMm > 0 ? SupportRule.SideClearanceMm : 10.0;
                        double ovhMm = SupportRule.ChannelOverhangMm > 0 ? SupportRule.ChannelOverhangMm : 20.0;
                        double hElev = firstElem.Category == MepCategory.CableTray
                            ? relBottomMm - 2.5
                            : relBottomMm - (firstElem.Category == MepCategory.Pipe ? SupportRule.PipeClearanceMm : SupportRule.DuctClearanceMm);

                        double serviceWidth = firstElem.Category switch
                        {
                            MepCategory.CableTray => firstElem.WidthMm,
                            MepCategory.Duct => firstElem.Shape == DuctShape.Round 
                                ? firstElem.DiameterMm + (2 * firstElem.InsulationThicknessMm)
                                : firstElem.WidthMm + (2 * firstElem.InsulationThicknessMm),
                            MepCategory.Pipe => firstElem.DiameterMm + (2 * firstElem.InsulationThicknessMm),
                            _ => firstElem.WidthMm > 0 ? firstElem.WidthMm : firstElem.DiameterMm
                        };
                        CalculatedServiceWidthMm = serviceWidth;
                        double hRodCenters = serviceWidth + (2 * rodClrMm);
                        double hWidth = hRodCenters + (2 * ovhMm);
                        CalculatedSupportWidthMm = hRodCenters;
                        UpdateDynamicParametersFromMep(SelectedTypeParameters, hElev, hWidth, hRodCenters, ovhMm, rodClrMm, SelectedLevel, _lastCalculatedRodHeightMm);
                    }
                    else
                    {
                        SupportRule.DynamicParameters = SelectedTypeParameters.ToList();
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError($"Failed to load parameters for symbol {symbolInfo.SymbolName}", ex);
                }
                finally
                {
                    OnPropertyChanged(nameof(HasSelectedTypeParameters));
                }
            };

            if (dispatcher != null && !dispatcher.CheckAccess())
            {
                dispatcher.Invoke(action);
            }
            else
            {
                action();
            }
        }

        public LevelInfo? SelectedLevel

        {
            get => _selectedLevel;
            set
            {
                _selectedLevel = value;
                OnPropertyChanged();
                if (value != null)
                {
                    SupportRule.TargetLevelIdValue = value.LevelId != ElementId.InvalidElementId ? value.LevelId.GetIdValue() : 0;
                    SupportRule.TargetLevelName = value.Name;
                }
            }
        }

        public string StatusText
        {
            get => _statusText;
            set { _statusText = value; OnPropertyChanged(); }
        }

        public string StatusDetails
        {
            get => _statusDetails;
            set { _statusDetails = value; OnPropertyChanged(); }
        }

        public bool IsBusy
        {
            get => _isBusy;
            set { _isBusy = value; OnPropertyChanged(); }
        }

        public int SelectedElementsCount
        {
            get => _selectedElementsCount;
            set { _selectedElementsCount = value; OnPropertyChanged(); }
        }

        public double TotalLengthMeters
        {
            get => _totalLengthMeters;
            set { _totalLengthMeters = value; OnPropertyChanged(); }
        }

        public string SummarySystem
        {
            get => _summarySystem;
            set { _summarySystem = value; OnPropertyChanged(); }
        }

        public string SummaryLevel
        {
            get => _summaryLevel;
            set { _summaryLevel = value; OnPropertyChanged(); }
        }

        public string SummarySelectionInfo
        {
            get => _summarySelectionInfo;
            set { _summarySelectionInfo = value; OnPropertyChanged(); }
        }

        public string SelectedViewMode
        {
            get => _selectedViewMode;
            set
            {
                _selectedViewMode = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsDiagnosticsView));
                OnPropertyChanged(nameof(IsCandidatesView));
                OnPropertyChanged(nameof(IsClashView));
            }
        }

        public bool IsDiagnosticsView => SelectedViewMode == "Diagnostics View";
        public bool IsCandidatesView => SelectedViewMode == "Candidates View" || SelectedViewMode == "All View";
        public bool IsClashView => SelectedViewMode == "Clash View" || SelectedViewMode == "All View";

        public MepElementDiagnostic? SelectedDiagnostic
        {
            get => _selectedDiagnostic;
            set { _selectedDiagnostic = value; OnPropertyChanged(); }
        }

        public int SupportedElementsCount => ElementDiagnostics.Count(d => d.IsSupported);
        public int UnsupportedElementsCount => ElementDiagnostics.Count(d => !d.IsSupported);

        public string LastUpdateTime
        {
            get => _lastUpdateTime;
            set { _lastUpdateTime = value; OnPropertyChanged(); }
        }

        public string RodFixedTo
        {
            get => _rodFixedTo;
            set
            {
                _rodFixedTo = value;
                if (SupportRule != null)
                {
                    SupportRule.RodFixedTo = value;
                }
                OnPropertyChanged();
            }
        }

        public double ElevationFromLevelMm
        {
            get => _elevationFromLevelMm;
            set { _elevationFromLevelMm = value; OnPropertyChanged(); }
        }

        public bool ShowSupports
        {
            get => _showSupports;
            set { _showSupports = value; OnPropertyChanged(); }
        }

        public bool ShowSpacing
        {
            get => _showSpacing;
            set { _showSpacing = value; OnPropertyChanged(); }
        }

        public bool ShowFloor
        {
            get => _showFloor;
            set { _showFloor = value; OnPropertyChanged(); }
        }

        public bool ShowClashes
        {
            get => _showClashes;
            set { _showClashes = value; OnPropertyChanged(); }
        }

        public int SupportsToPlaceCount => Candidates.Count;
        public int ClashesFoundCount => Clashes.Count(c => c.ClashStatus == ClashStatus.Clash);
        public int ClearSupportsCount => Candidates.Count(c => c.Status == SupportStatus.Clear || c.Status == SupportStatus.Placed);
        public int WarningsCount => Candidates.Count(c => c.Status == SupportStatus.Warning) + Clashes.Count(c => c.ClashStatus == ClashStatus.Warning);

        public void NotifyCountsChanged()
        {
            OnPropertyChanged(nameof(SupportsToPlaceCount));
            OnPropertyChanged(nameof(ClashesFoundCount));
            OnPropertyChanged(nameof(ClearSupportsCount));
            OnPropertyChanged(nameof(WarningsCount));
            LastUpdateTime = DateTime.Now.ToString("dd/MM/yyyy hh:mm tt");
        }

        public SupportCandidate? SelectedCandidate
        {
            get => _selectedCandidate;
            set
            {
                _selectedCandidate = value;
                OnPropertyChanged();
                if (value != null) UpdateDiagnosticDisplayFromCandidate(value);
            }
        }

        public ClashResult? SelectedClash
        {
            get => _selectedClash;
            set { _selectedClash = value; OnPropertyChanged(); }
        }

        // Chilled Water Properties
        public ChilledWaterPipeGroup? SelectedChilledWaterGroup
        {
            get => _selectedChilledWaterGroup;
            set { _selectedChilledWaterGroup = value; OnPropertyChanged(); }
        }

        public SupportCandidate? SelectedChilledWaterCandidate
        {
            get => _selectedChilledWaterCandidate;
            set
            {
                _selectedChilledWaterCandidate = value;
                OnPropertyChanged();
                if (value != null) UpdateDiagnosticDisplayFromCandidate(value);
            }
        }

        private SupportCandidate? _selectedCombineCandidate;
        public SupportCandidate? SelectedCombineCandidate
        {
            get => _selectedCombineCandidate;
            set
            {
                _selectedCombineCandidate = value;
                OnPropertyChanged();
                if (value != null) UpdateDiagnosticDisplayFromCandidate(value);
            }
        }

        public ProjectFamilyInfo? SelectedChilledWaterFamily
        {
            get => _selectedChilledWaterFamily;
            set
            {
                _selectedChilledWaterFamily = value;
                OnPropertyChanged();
                UpdateChilledWaterSymbols();
            }
        }

        public ProjectFamilySymbolInfo? SelectedChilledWaterSymbol
        {
            get => _selectedChilledWaterSymbol;
            set
            {
                _selectedChilledWaterSymbol = value;
                OnPropertyChanged();
                if (value != null)
                {
                    SupportRule.ChilledWaterFamilyName = value.FamilyName;
                    SupportRule.ChilledWaterTypeName = value.SymbolName;
                    SupportRule.ChilledWaterSymbolIdValue = value.SymbolId.GetIdValue();
                }
                LoadParametersForSelectedChilledWaterSymbol(value);
            }
        }

        public void LoadParametersForSelectedChilledWaterSymbol(ProjectFamilySymbolInfo? symbolInfo)
        {
            var dispatcher = _mainWindowRef?.Dispatcher ?? System.Windows.Application.Current?.Dispatcher;
            Action action = () =>
            {
                ChilledWaterTypeParameters.Clear();
                if (symbolInfo == null || symbolInfo.SymbolId == ElementId.InvalidElementId)
                {
                    OnPropertyChanged(nameof(HasChilledWaterTypeParameters));
                    return;
                }

                try
                {
                    var parameters = _workflowManager.GetSymbolDimensionParameters(_doc, symbolInfo.SymbolId);
                    foreach (var p in parameters)
                    {
                        p.PropertyChanged += (s, e) =>
                        {
                            SupportRule.DynamicParameters = ChilledWaterTypeParameters.ToList();
                        };
                        ChilledWaterTypeParameters.Add(p);
                    }
                    OnPropertyChanged(nameof(HasChilledWaterTypeParameters));

                    // If chilled water pipes have already been picked, immediately calibrate dynamic parameters!
                    if (_chilledWaterAnalyzedPipes.Count > 0)
                    {
                        double hostFloorElevationMm = SelectedLevel != null && !SelectedLevel.IsAuto
                            ? SelectedLevel.ElevationMm
                            : (_chilledWaterAnalyzedPipes.FirstOrDefault()?.LevelElevationMm ?? 0.0);
                        double minWorldBottomMm = _chilledWaterAnalyzedPipes.Min(p => p.WorldBottomElevationMm);
                        double cwHangerElevMm = (minWorldBottomMm - hostFloorElevationMm) - SupportRule.ChilledWaterBottomClearanceMm;

                        double cwClrMm = SupportRule.ChilledWaterPipeToRodClearanceMm > 0 ? SupportRule.ChilledWaterPipeToRodClearanceMm : 10.0;
                        double cwOvhMm = SupportRule.ChilledWaterChannelOverhangMm > 0 ? SupportRule.ChilledWaterChannelOverhangMm : 20.0;
                        double cwWidthMm = SelectedChilledWaterGroup?.TotalBoundingSpanMm ?? (600.0 + (2 * cwOvhMm));
                        double cwRodCentersMm = SelectedChilledWaterGroup != null 
                            ? (SelectedChilledWaterGroup.TransverseSpanMm + (2 * cwClrMm)) 
                            : (cwWidthMm - (2 * cwOvhMm));
                        UpdateDynamicParametersFromMep(ChilledWaterTypeParameters, cwHangerElevMm, cwWidthMm, cwRodCentersMm, cwOvhMm, cwClrMm, SelectedLevel, _lastCwCalculatedRodHeightMm);
                    }
                    else
                    {
                        SupportRule.DynamicParameters = ChilledWaterTypeParameters.ToList();
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError($"Failed to load chilled water parameters for symbol {symbolInfo.SymbolName}", ex);
                }
                finally
                {
                    OnPropertyChanged(nameof(HasChilledWaterTypeParameters));
                }
            };

            if (dispatcher != null && !dispatcher.CheckAccess())
            {
                dispatcher.Invoke(action);
            }
            else
            {
                action();
            }
        }

        public int ChilledWaterSelectedElementsCount

        {
            get => _chilledWaterSelectedCount;
            set { _chilledWaterSelectedCount = value; OnPropertyChanged(); }
        }

        public double ChilledWaterTotalLengthMeters
        {
            get => _chilledWaterTotalLengthMeters;
            set { _chilledWaterTotalLengthMeters = value; OnPropertyChanged(); }
        }

        public string ChilledWaterSystemSummary
        {
            get => _chilledWaterSystemSummary;
            set { _chilledWaterSystemSummary = value; OnPropertyChanged(); }
        }

        public string ChilledWaterLevelSummary
        {
            get => _chilledWaterLevelSummary;
            set { _chilledWaterLevelSummary = value; OnPropertyChanged(); }
        }

        // Chilled Water Rule Proxy Properties
        public bool GroupParallelPipes
        {
            get => SupportRule.GroupParallelPipes;
            set { SupportRule.GroupParallelPipes = value; OnPropertyChanged(); }
        }

        public bool SameDirection
        {
            get => SupportRule.SameDirection;
            set { SupportRule.SameDirection = value; OnPropertyChanged(); }
        }

        public bool SameElevation
        {
            get => SupportRule.SameElevation;
            set { SupportRule.SameElevation = value; OnPropertyChanged(); }
        }

        public bool CenterSupportOnPipeGroup
        {
            get => SupportRule.CenterSupportOnPipeGroup;
            set { SupportRule.CenterSupportOnPipeGroup = value; OnPropertyChanged(); }
        }

        public bool MaintainPipeSeparation
        {
            get => SupportRule.MaintainPipeSeparation;
            set { SupportRule.MaintainPipeSeparation = value; OnPropertyChanged(); }
        }

        public bool FollowSlopedPipes
        {
            get => SupportRule.FollowSlopedPipes;
            set { SupportRule.FollowSlopedPipes = value; OnPropertyChanged(); }
        }

        public double ChilledWaterElevationToleranceMm
        {
            get => SupportRule.ChilledWaterElevationToleranceMm;
            set { SupportRule.ChilledWaterElevationToleranceMm = value; OnPropertyChanged(); }
        }

        public double ChilledWaterMaxPipeSpacingMm
        {
            get => SupportRule.ChilledWaterMaxPipeSpacingMm;
            set { SupportRule.ChilledWaterMaxPipeSpacingMm = value; OnPropertyChanged(); }
        }

        public double ChilledWaterBoundaryOffsetMm
        {
            get => SupportRule.ChilledWaterBoundaryOffsetMm;
            set { SupportRule.ChilledWaterBoundaryOffsetMm = value; OnPropertyChanged(); }
        }

        public double ChilledWaterPipeToRodClearanceMm
        {
            get => SupportRule.ChilledWaterPipeToRodClearanceMm;
            set { SupportRule.ChilledWaterPipeToRodClearanceMm = value; OnPropertyChanged(); }
        }

        public double ChilledWaterChannelOverhangMm
        {
            get => SupportRule.ChilledWaterChannelOverhangMm;
            set { SupportRule.ChilledWaterChannelOverhangMm = value; OnPropertyChanged(); }
        }

        public double ChilledWaterBottomClearanceMm
        {
            get => SupportRule.ChilledWaterBottomClearanceMm;
            set { SupportRule.ChilledWaterBottomClearanceMm = value; OnPropertyChanged(); }
        }

        public double ChilledWaterRingClearanceMm
        {
            get => SupportRule.ChilledWaterRingClearanceMm;
            set
            {
                SupportRule.ChilledWaterRingClearanceMm = value;
                OnPropertyChanged();
                NotifyRingCalculationChanged();
            }
        }

        public double ChilledWaterDefaultInsulationMm
        {
            get => SupportRule.ChilledWaterDefaultInsulationThicknessMm;
            set
            {
                SupportRule.ChilledWaterDefaultInsulationThicknessMm = value;
                OnPropertyChanged();
                NotifyRingCalculationChanged();
            }
        }

        private double _chilledWaterSamplePipeOdMm = 100.0;
        public double ChilledWaterSamplePipeOdMm
        {
            get => _chilledWaterSamplePipeOdMm;
            set
            {
                _chilledWaterSamplePipeOdMm = value;
                OnPropertyChanged();
                NotifyRingCalculationChanged();
            }
        }

        // Live Calculated Properties for Ring Clearances
        public double CalculatedOuterDiaInclInsulationMm => ChilledWaterSamplePipeOdMm + (ChilledWaterDefaultInsulationMm * 2.0);
        public double CalculatedRequiredRingInnerDiaMm => CalculatedOuterDiaInclInsulationMm + (ChilledWaterRingClearanceMm * 2.0);
        public double CalculatedRequiredRingInnerRadiusMm => CalculatedRequiredRingInnerDiaMm / 2.0;

        public void NotifyRingCalculationChanged()
        {
            OnPropertyChanged(nameof(CalculatedOuterDiaInclInsulationMm));
            OnPropertyChanged(nameof(CalculatedRequiredRingInnerDiaMm));
            OnPropertyChanged(nameof(CalculatedRequiredRingInnerRadiusMm));
        }

        public double ChilledWaterFirstOffsetMm
        {
            get => SupportRule.ChilledWaterFirstOffsetMm;
            set { SupportRule.ChilledWaterFirstOffsetMm = value; OnPropertyChanged(); }
        }

        public double ChilledWaterSupportSpacingMm
        {
            get => SupportRule.ChilledWaterSupportSpacingMm;
            set { SupportRule.ChilledWaterSupportSpacingMm = value; OnPropertyChanged(); }
        }


        public int ChilledWaterGroupsCount => ChilledWaterGroups.Count;
        public int ChilledWaterSupportsToPlaceCount => ChilledWaterCandidates.Count;
        public int ChilledWaterClashesFoundCount => ChilledWaterClashes.Count(c => c.ClashStatus == ClashStatus.Clash);
        public int ChilledWaterClearCount => ChilledWaterCandidates.Count(c => c.Status == SupportStatus.Clear || c.Status == SupportStatus.Placed);
        public int ChilledWaterWarningsCount => ChilledWaterCandidates.Count(c => c.Status == SupportStatus.Warning) + ChilledWaterClashes.Count(c => c.ClashStatus == ClashStatus.Warning);

        public void NotifyChilledWaterCountsChanged()
        {
            OnPropertyChanged(nameof(ChilledWaterGroupsCount));
            OnPropertyChanged(nameof(ChilledWaterSupportsToPlaceCount));
            OnPropertyChanged(nameof(ChilledWaterClashesFoundCount));
            OnPropertyChanged(nameof(ChilledWaterClearCount));
            OnPropertyChanged(nameof(ChilledWaterWarningsCount));
            LastUpdateTime = DateTime.Now.ToString("dd/MM/yyyy hh:mm tt");
        }

        // Commands
        public ICommand PickElementsCommand { get; }
        public ICommand AutoDetectElementsCommand { get; }
        public ICommand ClearSelectionCommand { get; }
        public ICommand RefreshFamiliesCommand { get; }
        public ICommand PreviewSupportsCommand { get; }
        public ICommand CheckClashesCommand { get; }
        public ICommand PlaceSupportsCommand { get; }
        public ICommand SelectElementInRevitCommand { get; }
        public ICommand ExportReportCommand { get; }
        public ICommand EditRulesCommand { get; }
        public ICommand LoadFamiliesCommand { get; }
        public ICommand SettingsCommand { get; }
        public ICommand HelpCommand { get; }
        public ICommand Rotate90Command { get; }

        // Multi-Layer Commands
        public ICommand PickLayer1Command { get; }
        public ICommand PickLayer2Command { get; }
        public ICommand PickLayer3Command { get; }
        public ICommand PickLayerParamCommand { get; }
        public ICommand ValidateMappingCommand { get; }
        public ICommand PreviewLayersCommand { get; }

        // Chilled Water Commands
        public ICommand PickChilledWaterPipesCommand { get; }
        public ICommand PreviewChilledWaterSupportsCommand { get; }
        public ICommand CheckChilledWaterClashesCommand { get; }
        public ICommand PlaceChilledWaterSupportsCommand { get; }
        public ICommand ClearChilledWaterCommand { get; }
        public ICommand SelectChilledWaterGroupInRevitCommand { get; }

        // Combine Selection Commands
        public ICommand PickCombineElementsCommand { get; }
        public ICommand CombineSelectionCommand { get; }
        public ICommand ArrangeServicesCommand { get; }
        public ICommand PreviewCombineSupportsCommand { get; }
        public ICommand CheckCombineClashesCommand { get; }
        public ICommand PlaceCombineSupportsCommand { get; }
        public ICommand ClearCombineSelectionCommand { get; }

        // Combine Selection Collections
        public ObservableCollection<CombineServiceGroup> CombineServiceGroups { get; }
        public ObservableCollection<SupportCandidate> CombineCandidates { get; }
        public ObservableCollection<ClashResult> CombineClashes { get; }
        public ObservableCollection<ProjectFamilyInfo> CombineFamilies { get; }
        public ObservableCollection<ProjectFamilySymbolInfo> CombineSymbols { get; }

        public int CombineSelectedCount
        {
            get => _combineSelectedCount;
            set { _combineSelectedCount = value; OnPropertyChanged(); }
        }

        public string CombineStatusSummary
        {
            get => _combineStatusSummary;
            set { _combineStatusSummary = value; OnPropertyChanged(); }
        }

        public string CombineFamilyCategoryFilter
        {
            get => _combineFamilyCategory;
            set
            {
                _combineFamilyCategory = value;
                OnPropertyChanged();
                UpdateCombineFamiliesForCategory();
            }
        }

        public ProjectFamilyInfo? SelectedCombineFamily
        {
            get => _selectedCombineFamily;
            set
            {
                _selectedCombineFamily = value;
                OnPropertyChanged();
                UpdateCombineSymbols();
            }
        }

        public ProjectFamilySymbolInfo? SelectedCombineSymbol
        {
            get => _selectedCombineSymbol;
            set
            {
                _selectedCombineSymbol = value;
                OnPropertyChanged();
                if (value != null)
                {
                    SupportRule.CombineFamilyName   = value.FamilyName;
                    SupportRule.CombineTypeName      = value.SymbolName;
                    SupportRule.CombineSymbolIdValue = value.SymbolId.GetIdValue();
                }
                LoadParametersForCombineSymbol(value);
            }
        }

        public void LoadParametersForCombineSymbol(ProjectFamilySymbolInfo? symbolInfo)
        {
            var dispatcher = _mainWindowRef?.Dispatcher ?? System.Windows.Application.Current?.Dispatcher;
            Action action = () =>
            {
                CombineTypeParameters.Clear();
                if (symbolInfo == null || symbolInfo.SymbolId == ElementId.InvalidElementId)
                {
                    OnPropertyChanged(nameof(HasCombineTypeParameters));
                    return;
                }

                try
                {
                    var parameters = _workflowManager.GetSymbolDimensionParameters(_doc, symbolInfo.SymbolId);
                    foreach (var p in parameters)
                    {
                        p.PropertyChanged += (s, e) =>
                        {
                            SupportRule.DynamicParameters = CombineTypeParameters.ToList();
                        };
                        CombineTypeParameters.Add(p);
                    }
                    OnPropertyChanged(nameof(HasCombineTypeParameters));

                    // If combine elements have already been picked, immediately calibrate dynamic parameters!
                    if (_combineAnalyzedElements.Count > 0)
                    {
                        double hostFloorElevationMm = SelectedLevel != null && !SelectedLevel.IsAuto
                            ? SelectedLevel.ElevationMm
                            : (_combineAnalyzedElements.FirstOrDefault()?.LevelElevationMm ?? 0.0);

                        double combineElevMm = _combineAnalyzedElements.Min(e =>
                        {
                            double relBot = e.WorldBottomElevationMm - hostFloorElevationMm;
                            return e.Category == MepCategory.CableTray 
                                ? (relBot - 2.5) 
                                : (relBot - (e.Category == MepCategory.Pipe ? SupportRule.PipeClearanceMm : SupportRule.DuctClearanceMm));
                        });

                        double combClrMm = SupportRule.CombineRodToServiceClearanceMm > 0 ? SupportRule.CombineRodToServiceClearanceMm : 10.0;
                        double combOvhMm = SupportRule.CombineChannelOverhangMm > 0 ? SupportRule.CombineChannelOverhangMm : 20.0;
                        double combineWidthMm = CombineServiceGroups.Count > 0 
                            ? CombineServiceGroups[0].FrameWidthMm 
                            : (_combineAnalyzedElements.Sum(e => e.WidthMm > 0 ? e.WidthMm : (e.DiameterMm > 0 ? e.DiameterMm : 100.0)) + (2 * combClrMm) + (2 * combOvhMm));
                        double combineRodCentersMm = CombineServiceGroups.Count > 0
                            ? CombineServiceGroups[0].RodCentersSpanMm
                            : (combineWidthMm - (2 * combOvhMm));
                        UpdateDynamicParametersFromMep(CombineTypeParameters, combineElevMm, combineWidthMm, combineRodCentersMm, combOvhMm, combClrMm, SelectedLevel, _lastCombineCalculatedRodHeightMm);
                    }
                    else
                    {
                        SupportRule.DynamicParameters = CombineTypeParameters.ToList();
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError($"Failed to load parameters for combine symbol {symbolInfo.SymbolName}", ex);
                }
                finally
                {
                    OnPropertyChanged(nameof(HasCombineTypeParameters));
                }
            };

            if (dispatcher != null && !dispatcher.CheckAccess())
            {
                dispatcher.Invoke(action);
            }
            else
            {
                action();
            }
        }

        // SupportRule proxy properties for Combine tab spacing
        public double CombineSupportSpacingMm
        {
            get => SupportRule.CombineSupportSpacingMm;
            set { SupportRule.CombineSupportSpacingMm = value; OnPropertyChanged(); }
        }
        public double CombineFirstOffsetMm
        {
            get => SupportRule.CombineFirstOffsetMm;
            set { SupportRule.CombineFirstOffsetMm = value; OnPropertyChanged(); }
        }
        public double CombineLastOffsetMm
        {
            get => SupportRule.CombineLastOffsetMm;
            set { SupportRule.CombineLastOffsetMm = value; OnPropertyChanged(); }
        }
        public double CombineRodToServiceClearanceMm
        {
            get => SupportRule.CombineRodToServiceClearanceMm;
            set { SupportRule.CombineRodToServiceClearanceMm = value; OnPropertyChanged(); }
        }
        public double CombineChannelOverhangMm
        {
            get => SupportRule.CombineChannelOverhangMm;
            set { SupportRule.CombineChannelOverhangMm = value; OnPropertyChanged(); }
        }
        public double CombineElevationToleranceMm
        {
            get => SupportRule.CombineElevationToleranceMm;
            set { SupportRule.CombineElevationToleranceMm = value; OnPropertyChanged(); }
        }
        public double CombineMaxServiceSpacingMm
        {
            get => SupportRule.CombineMaxServiceSpacingMm;
            set { SupportRule.CombineMaxServiceSpacingMm = value; OnPropertyChanged(); }
        }

        // Tab 1 proxy properties for new spacing options
        public bool SelectContinuousRun
        {
            get => SupportRule.SelectContinuousRun;
            set { SupportRule.SelectContinuousRun = value; OnPropertyChanged(); }
        }
        public double FittingAvoidanceOffsetMm
        {
            get => SupportRule.FittingAvoidanceOffsetMm;
            set { SupportRule.FittingAvoidanceOffsetMm = Math.Max(30, Math.Min(60, value)); OnPropertyChanged(); }
        }

        public int CombineGroupsCount     => CombineServiceGroups.Count;
        public int CombineSupportsCount   => CombineCandidates.Count;
        public int CombineClashesCount    => CombineClashes.Count(c => c.ClashStatus == ClashStatus.Clash);

        public void NotifyCombineCountsChanged()
        {
            OnPropertyChanged(nameof(CombineGroupsCount));
            OnPropertyChanged(nameof(CombineSupportsCount));
            OnPropertyChanged(nameof(CombineClashesCount));
        }

        private void UpdateCombineFamiliesForCategory()
        {
            CombineFamilies.Clear();
            var targetCats = new[] { _combineFamilyCategory, "Generic Models", "Structural Framing", "Pipe Accessories", "Mechanical Equipment" };
            foreach (var cat in ProjectFamilyCategories.Where(c => targetCats.Any(t => c.CategoryName.Equals(t, StringComparison.OrdinalIgnoreCase))))
            {
                foreach (var fam in cat.Families)
                {
                    if (!CombineFamilies.Any(f => f.FamilyName == fam.FamilyName))
                        CombineFamilies.Add(fam);
                }
            }
            SelectedCombineFamily = CombineFamilies.FirstOrDefault();
        }

        private void UpdateCombineSymbols()
        {
            CombineSymbols.Clear();
            if (SelectedCombineFamily != null)
            {
                foreach (var sym in SelectedCombineFamily.Symbols)
                    CombineSymbols.Add(sym);
            }
            SelectedCombineSymbol = CombineSymbols.FirstOrDefault();
        }

        // ── Edit Rules ────────────────────────────────────────────────────────
        private void ExecuteEditRules()
        {
            var dlg = new MEP_Hangers.UI.Views.EditRulesDialog(BoundaryRules)
            {
                Owner = _mainWindowRef
            };
            if (dlg.ShowDialog() == true)
            {
                // Apply edited rules back to BoundaryRules collection
                for (int i = 0; i < dlg.Rules.Count && i < BoundaryRules.Count; i++)
                {
                    BoundaryRules[i].BoundaryOffsetMm   = dlg.Rules[i].BoundaryOffsetMm;
                    BoundaryRules[i].IncludeInsulation  = dlg.Rules[i].IncludeInsulation;
                    BoundaryRules[i].InsulationText     = dlg.Rules[i].InsulationText;
                    BoundaryRules[i].TotalBoundaryPreview = dlg.Rules[i].TotalBoundaryPreview;
                }
                // Sync active SupportRule values based on current category
                ApplyBoundaryRuleToSupportRule();
                StatusDetails = "Boundary & Clearance rules updated.";
            }
        }

        private void ApplyBoundaryRuleToSupportRule()
        {
            string catName = SelectedCategory switch
            {
                MepCategory.Pipe      => "Pipe",
                MepCategory.Duct      => "Duct",
                MepCategory.CableTray => "Cable Tray",
                _                     => ""
            };
            var rule = BoundaryRules.FirstOrDefault(r => r.CategoryName.Equals(catName, StringComparison.OrdinalIgnoreCase));
            if (rule != null)
            {
                SupportRule.BoundaryOffsetMm  = rule.BoundaryOffsetMm;
                SupportRule.IncludeInsulation = rule.IncludeInsulation;
            }
        }

        // ── Combine Selection ─────────────────────────────────────────────────
        private void ExecutePickCombineElements()
        {
            StatusText    = "PICKING";
            StatusDetails = "Pick MEP elements (Pipes, Ducts, Cable Trays) in Revit for Combine Selection...";
            IsBusy = true;

            _mainWindowRef?.Dispatcher.Invoke(() => _mainWindowRef?.Hide());

            _eventBroker.QueueAction(app =>
            {
                try
                {
                    var elements = _mepReader.PickCombineElements(app.ActiveUIDocument,
                        "Pick MEP elements for Combine Support (Ctrl = multi-select, Tab = whole run, Esc = done)");
                    _combineRawElements = elements;

                    // Analyze immediately so we can display MEP properties for the selected elements
                    if (elements.Count > 0)
                    {
                        _combineAnalyzedElements = _workflowManager.AnalyzeMepElements(elements, SupportRule);

                        var firstElem = _combineAnalyzedElements.FirstOrDefault();

                        // Find matching level (read-only — safe from background thread)
                        LevelInfo? combineMatchedLevel = null;
                        if (firstElem != null && firstElem.LevelId != ElementId.InvalidElementId)
                        {
                            combineMatchedLevel = AvailableLevels.FirstOrDefault(l => l.LevelId == firstElem.LevelId)
                                               ?? AvailableLevels.FirstOrDefault(l => l.Name.Equals(firstElem.LevelName, StringComparison.OrdinalIgnoreCase));
                        }

                        double combineHostElevMm = combineMatchedLevel?.ElevationMm ?? firstElem?.LevelElevationMm ?? 0.0;

                        double combineElevMm = _combineAnalyzedElements.Min(e =>
                        {
                            double relBot = e.WorldBottomElevationMm - combineHostElevMm;
                            return e.Category == MepCategory.CableTray
                                ? (relBot - 2.5)
                                : (relBot - (e.Category == MepCategory.Pipe ? SupportRule.PipeClearanceMm : SupportRule.DuctClearanceMm));
                        });
                        double combClrMm = SupportRule.CombineRodToServiceClearanceMm > 0 ? SupportRule.CombineRodToServiceClearanceMm : 10.0;
                        double combOvhMm = SupportRule.CombineChannelOverhangMm > 0 ? SupportRule.CombineChannelOverhangMm : 20.0;
                        double rawServicesSpan = _combineAnalyzedElements.Sum(e => e.WidthMm > 0 ? e.WidthMm : (e.DiameterMm > 0 ? e.DiameterMm : 100.0));
                        double combineRodCentersMm = rawServicesSpan + (2.0 * combClrMm);
                        double combineWidthMm = combineRodCentersMm + (2.0 * combOvhMm);

                        // Compute Rod Height from actual floor bottom directly above combine selection
                        double combSampleRodHeightMm = 0.0;
                        SupportCandidate? capturedCombCand = null;
                        if (_combineAnalyzedElements.Count > 0 && _doc != null)
                        {
                            try
                            {
                                var primaryElem = _combineAnalyzedElements.OrderBy(e => e.WorldBottomElevationMm).FirstOrDefault();
                                XYZ combTestPoint = primaryElem?.StartPoint ?? XYZ.Zero;
                                if (primaryElem?.CenterlineCurve != null && primaryElem.LengthMm > 0)
                                {
                                    double sampleDistMm = Math.Min(Math.Max(SupportRule.FirstOffsetMm, 100.0), primaryElem.LengthMm * 0.5);
                                    double normParam = sampleDistMm / primaryElem.LengthMm;
                                    combTestPoint = primaryElem.CenterlineCurve.Evaluate(normParam, true);
                                }

                                double minWorldBottomMm = _combineAnalyzedElements.Min(e => e.WorldBottomElevationMm);
                                double combHangerConnWorldElevFt = (minWorldBottomMm - combClrMm) / 304.8;
                                var combSampleCand = new SupportCandidate
                                {
                                    MepElementId = primaryElem?.ElementId ?? ElementId.InvalidElementId,
                                    LevelId = primaryElem?.LevelId ?? ElementId.InvalidElementId,
                                    LevelName = primaryElem?.LevelName ?? string.Empty,
                                    FamilySymbolId = SelectedCombineSymbol?.SymbolId ?? ElementId.InvalidElementId,
                                    IsCombineGroup = true,
                                    Position = new XYZ(combTestPoint.X, combTestPoint.Y, combHangerConnWorldElevFt),
                                    CenterlinePosition = combTestPoint
                                };
                                _floorService.DetectFloorAndCalculateRod(_doc, combSampleCand, SupportRule);
                                if (combSampleCand.RodLengthMm > 0)
                                {
                                    combSampleRodHeightMm = combSampleCand.RodLengthMm;
                                }
                                capturedCombCand = combSampleCand;
                            }
                            catch { }
                        }
                        var capturedCombRodHeight = combSampleRodHeightMm;
                        var capturedCombineCand = capturedCombCand;

                        // Capture for Dispatcher closure
                        var capturedCombineElems   = _combineAnalyzedElements.ToList();
                        var capturedCombineLevel   = combineMatchedLevel;
                        var capturedCombineElev    = combineElevMm;
                        var capturedCombineWidth   = combineWidthMm;
                        var capturedCombineRodCenters = combineRodCentersMm;
                        int capturedCombineCount   = elements.Count;

                        // ── ALL UI writes on Dispatcher ─────────────────────────────────
                        (_mainWindowRef?.Dispatcher ?? System.Windows.Application.Current?.Dispatcher)?.Invoke(() =>
                        {
                            if ((SelectedLevel == null || SelectedLevel.IsAuto) && capturedCombineLevel != null)
                            {
                                SelectedLevel = capturedCombineLevel;
                                SupportRule.TargetLevelIdValue = capturedCombineLevel.LevelId.GetIdValue();
                                SupportRule.TargetLevelName    = capturedCombineLevel.Name;
                            }

                            if (capturedCombineCand != null)
                            {
                                UpdateDiagnosticDisplayFromCandidate(capturedCombineCand);
                            }

                            PopulateCombineMepProperties(capturedCombineElems);
                            _lastCombineCalculatedRodHeightMm = capturedCombRodHeight;
                            OnPropertyChanged(nameof(CalculatedRodHeightMm));
                            OnPropertyChanged(nameof(CalculatedRodHeightDisplay));
                            ElevationFromLevelMm = Math.Round(capturedCombineElev, 1);
                            UpdateDynamicParametersFromMep(CombineTypeParameters, capturedCombineElev, capturedCombineWidth, capturedCombineRodCenters, combOvhMm, combClrMm, SelectedLevel, capturedCombRodHeight);

                            CombineSelectedCount  = capturedCombineCount;
                            CombineStatusSummary  = $"{capturedCombineCount} element(s) selected. Click 'Combine Selection' to group.";
                            StatusText    = "READY";
                            StatusDetails = $"Combine pick: {capturedCombineCount} elements selected.";
                        });
                    }
                    else
                    {
                        (_mainWindowRef?.Dispatcher ?? System.Windows.Application.Current?.Dispatcher)?.Invoke(() =>
                        {
                            CombineSelectedCount  = 0;
                            CombineStatusSummary  = "No elements selected.";
                            StatusText    = "READY";
                            StatusDetails = "Combine pick: 0 elements selected.";
                        });
                    }
                }
                finally
                {
                    IsBusy = false;
                    _mainWindowRef?.Dispatcher.BeginInvoke(() =>
                    {
                        _mainWindowRef?.Show();
                        _mainWindowRef?.Activate();
                    });
                }
            }, "PickCombineElements");
        }

        private void ExecuteCombineSelection()
        {
            if (_combineRawElements.Count == 0) return;

            StatusText    = "ANALYZING";
            StatusDetails = "Analyzing and grouping combined MEP elements...";
            IsBusy = true;

            _eventBroker.QueueAction(app =>
            {
                try
                {
                    _combineAnalyzedElements = _workflowManager.AnalyzeMepElements(_combineRawElements, SupportRule);

                    var groups = _workflowManager.ArrangeCombinedServices(_combineAnalyzedElements, SupportRule);

                    // Compute elevation on background thread (safe — read-only)
                    double combClrMm = SupportRule.CombineRodToServiceClearanceMm > 0 ? SupportRule.CombineRodToServiceClearanceMm : 10.0;
                    double combOvhMm = SupportRule.CombineChannelOverhangMm > 0 ? SupportRule.CombineChannelOverhangMm : 20.0;
                    double csHostElevMm   = SelectedLevel != null && !SelectedLevel.IsAuto
                        ? SelectedLevel.ElevationMm
                        : (_combineAnalyzedElements.FirstOrDefault()?.LevelElevationMm ?? 0.0);
                    double csHangerElevMm = 0.0;
                    double csWidthMm      = 0.0;
                    double csRodCentersMm = 0.0;
                    if (groups.Count > 0)
                    {
                        var firstGrp  = groups[0];
                        csHangerElevMm = firstGrp.MinBottomElevationMm - csHostElevMm;
                        csWidthMm      = firstGrp.FrameWidthMm > 0 ? firstGrp.FrameWidthMm : (firstGrp.TotalLateralSpanMm + (2 * combClrMm) + (2 * combOvhMm));
                        csRodCentersMm = firstGrp.RodCentersSpanMm > 0 ? firstGrp.RodCentersSpanMm : (csWidthMm - (2 * combOvhMm));
                    }
                    var capturedCombineElems2 = _combineAnalyzedElements.ToList();

                    // ── ALL UI writes on Dispatcher ─────────────────────────────────────
                    (_mainWindowRef?.Dispatcher ?? System.Windows.Application.Current?.Dispatcher)?.Invoke(() =>
                    {
                        CombineServiceGroups.Clear();
                        foreach (var g in groups) CombineServiceGroups.Add(g);

                        PopulateCombineMepProperties(capturedCombineElems2);

                        if (CombineServiceGroups.Count > 0)
                        {
                            ElevationFromLevelMm = Math.Round(csHangerElevMm, 1);
                            UpdateDynamicParametersFromMep(CombineTypeParameters, csHangerElevMm, csWidthMm, csRodCentersMm, combOvhMm, combClrMm, SelectedLevel, _lastCombineCalculatedRodHeightMm);
                        }

                        CombineStatusSummary = $"{CombineServiceGroups.Count} service group(s) identified.";
                        StatusText    = "READY";
                        StatusDetails = $"Combine: {CombineServiceGroups.Count} service group(s) across {capturedCombineElems2.Count} elements.";
                        NotifyCombineCountsChanged();
                    });
                }
                finally { IsBusy = false; }
            }, "CombineSelection");
        }

        private void ExecuteArrangeServices()
        {
            if (CombineServiceGroups.Count == 0) return;

            StatusText    = "ARRANGING";
            StatusDetails = "Re-arranging and re-clustering services...";
            IsBusy = true;

            _eventBroker.QueueAction(app =>
            {
                try
                {
                    var groups = _workflowManager.ArrangeCombinedServices(_combineAnalyzedElements, SupportRule);

                    // ── UI writes on Dispatcher ─────────────────────────────────────────
                    (_mainWindowRef?.Dispatcher ?? System.Windows.Application.Current?.Dispatcher)?.Invoke(() =>
                    {
                        CombineServiceGroups.Clear();
                        foreach (var g in groups) CombineServiceGroups.Add(g);

                        CombineStatusSummary = $"{CombineServiceGroups.Count} group(s) arranged.";
                        StatusText    = "READY";
                        StatusDetails = $"Arrange complete: {CombineServiceGroups.Count} group(s) identified.";
                        NotifyCombineCountsChanged();
                    });
                }
                finally { IsBusy = false; }
            }, "ArrangeServices");
        }

        private void ExecutePreviewCombineSupports()
        {
            if (CombineServiceGroups.Count == 0 || SelectedCombineSymbol == null) return;

            StatusText    = "PREVIEW READY";
            StatusDetails = "Calculating combine support locations...";
            IsBusy = true;

            _eventBroker.QueueAction(app =>
            {
                try
                {
                    var candidates = _workflowManager.GenerateCombineSupportCandidates(
                        app.ActiveUIDocument.Document, CombineServiceGroups.ToList(), SupportRule);

                    CombineCandidates.Clear();
                    foreach (var c in candidates) CombineCandidates.Add(c);

                    _workflowManager.UpdatePreview(app.ActiveUIDocument.Document, candidates);
                    UpdateDiagnosticDisplayFromCandidate(candidates.FirstOrDefault());

                    int slabCount = candidates.Count(c => c.SlabId != ElementId.InvalidElementId);
                    CombineStatusSummary = $"{candidates.Count} support location(s) calculated ({slabCount} with slab).";
                    StatusText    = "READY";
                    StatusDetails = CombineStatusSummary;
                    NotifyCombineCountsChanged();
                }
                finally { IsBusy = false; }
            }, "PreviewCombineSupports");
        }

        private void ExecuteCheckCombineClashes()
        {
            if (CombineCandidates.Count == 0) return;

            StatusText    = "CHECKING";
            StatusDetails = "Checking combine support candidates for clashes...";
            IsBusy = true;

            _eventBroker.QueueAction(app =>
            {
                try
                {
                    var clashes = _workflowManager.RunClashDetection(
                        app.ActiveUIDocument.Document, CombineCandidates.ToList(), _combineAnalyzedElements, SupportRule);

                    CombineClashes.Clear();
                    foreach (var c in clashes) CombineClashes.Add(c);

                    CombineStatusSummary = $"{CombineClashes.Count} clash(es) found.";
                    StatusText    = CombineClashes.Count > 0 ? "CLASHES FOUND" : "READY";
                    StatusDetails = CombineStatusSummary;
                    NotifyCombineCountsChanged();
                }
                finally { IsBusy = false; }
            }, "CheckCombineClashes");
        }

        private void ExecutePlaceCombineSupports()
        {
            if (CombineCandidates.Count == 0 || SelectedCombineSymbol == null) return;

            StatusText    = "PLACING";
            StatusDetails = "Placing combine (trapeze) support families in Revit model...";
            IsBusy = true;

            _eventBroker.QueueAction(app =>
            {
                try
                {
                    SupportRule.DynamicParameters = CombineTypeParameters.ToList();
                    foreach (var c in CombineCandidates)
                    {
                        c.DynamicParameters = CombineTypeParameters.ToList();
                    }

                    var result = _workflowManager.PlaceSupports(
                        app.ActiveUIDocument.Document, CombineCandidates.ToList(), SupportRule);
                    _workflowManager.ClearPreview(app.ActiveUIDocument.Document);
                    UpdateDiagnosticDisplayFromCandidate(SelectedCombineCandidate ?? CombineCandidates.FirstOrDefault());

                    StatusText    = "COMPLETED";
                    StatusDetails = $"Combine placement: {result.TotalPlaced} placed, {result.TotalSkipped} skipped, {result.TotalClashes} clashes.";
                    NotifyCombineCountsChanged();

                    var placedIds = CombineCandidates
                        .Where(c => c.PlacedInstanceId != ElementId.InvalidElementId)
                        .Select(c => c.PlacedInstanceId).ToList();

                    if (placedIds.Count > 0)
                    {
                        try
                        {
                            app.ActiveUIDocument.Selection.SetElementIds(placedIds);
                        }
                        catch { }
                    }

                    var placedLevels = CombineCandidates
                        .Where(c => c.PlacedInstanceId != ElementId.InvalidElementId && !string.IsNullOrWhiteSpace(c.LevelName))
                        .Select(c => c.LevelName)
                        .Distinct()
                        .ToList();
                    string floorText = placedLevels.Count > 0 ? string.Join(", ", placedLevels) : (SelectedLevel?.Name ?? "N/A");

                    var gapWarnings = CombineCandidates
                        .Where(c => c.PlacedInstanceId != ElementId.InvalidElementId && !c.IsRodGeometryVerified)
                        .Select(c => $"Support {c.SupportId}: {c.FloorConnectionStatus} (Slab #{c.SlabId.GetIdValue()} @ {c.SlabBottomElevationMm:F0} mm)")
                        .Take(5)
                        .ToList();

                    ShowPlacementCompletedDialog(
                        processedCount: result.TotalProcessed,
                        placedCount: result.TotalPlaced,
                        skippedCount: result.TotalSkipped,
                        errorsCount: result.TotalClashes + gapWarnings.Count,
                        subtitle: result.TotalPlaced > 0 && result.TotalSkipped == 0 && gapWarnings.Count == 0
                            ? "All selected MEP elements processed successfully."
                            : $"Placed on Floor / Level: {floorText}",
                        details: result.TotalPlaced == 0
                            ? result.Messages.Take(5)
                            : gapWarnings);

                    if (placedIds.Count > 0)
                    {
                        try { app.ActiveUIDocument.ShowElements(placedIds); } catch { }
                    }
                }
                finally { IsBusy = false; }
            }, "PlaceCombineSupports");
        }

        private void ExecuteClearCombineSelection()
        {
            _combineRawElements.Clear();
            _combineAnalyzedElements.Clear();
            CombineServiceGroups.Clear();
            CombineCandidates.Clear();
            CombineClashes.Clear();
            CombineMepProperties.Clear();
            CombineSelectedCount = 0;
            CombineStatusSummary = "No elements selected.";

            _eventBroker.QueueAction(app =>
            {
                _workflowManager.ClearPreview(app.ActiveUIDocument.Document);
            }, "ClearCombinePreview");

            StatusText    = "READY";
            StatusDetails = "Combine selection cleared.";
            NotifyCombineCountsChanged();
            OnPropertyChanged(nameof(HasCombineMepProperties));
        }

        private void ApplyCategoryDefaults()
        {
            switch (SelectedCategory)
            {
                case MepCategory.Pipe:
                    SupportRule.TargetFamilyCategory = "Pipe Accessories";
                    SupportRule.BoundaryOffsetMm = 25.0;
                    SupportRule.IncludeInsulation = true;
                    break;
                case MepCategory.Duct:
                    SupportRule.TargetFamilyCategory = "Duct Accessories";
                    SupportRule.BoundaryOffsetMm = 50.0;
                    SupportRule.IncludeInsulation = true;
                    break;
                case MepCategory.CableTray:
                    SupportRule.TargetFamilyCategory = "Generic Models";
                    SupportRule.BoundaryOffsetMm = 0.5;
                    SupportRule.IncludeInsulation = false;
                    break;
            }
            OnPropertyChanged(nameof(SupportRule));
        }

        private void ExecuteAutoDetect()
        {
            if (SelectedScope == SelectionScope.SelectedElements)
            {
                SelectedScope = SelectionScope.ActiveView;
                OnPropertyChanged(nameof(IsScopeActiveView));
                OnPropertyChanged(nameof(IsScopeSelectedElements));
                OnPropertyChanged(nameof(IsScopeEntireModel));
            }
            ExecutePickElements();
        }

        private void ExecutePickElements()
        {
            StatusText = "ANALYZING";
            StatusDetails = SelectedScope == SelectionScope.SelectedElements
                ? $"Selecting {SelectedCategory} elements in Revit..."
                : $"Auto-detecting {SelectedCategory} elements ({SelectedScope})...";
            IsBusy = true;

            // For interactive selection: hide window so Revit viewport is fully accessible
            bool isInteractive = SelectedScope == SelectionScope.SelectedElements;
            if (isInteractive)
            {
                _mainWindowRef?.Dispatcher.Invoke(() => _mainWindowRef?.Hide());
            }

            _eventBroker.QueueAction(app =>
            {
                try
                {
                    var elements = _mepReader.GetElements(app.ActiveUIDocument, SelectedCategory, SelectedScope);
                    _rawSelectedElements = elements;
                    _analyzedMepElements = _workflowManager.AnalyzeMepElements(elements, SupportRule);

                    int pickedCountBg   = _analyzedMepElements.Count;
                    double totalLenBg   = _analyzedMepElements.Sum(e => e.LengthMm) / 1000.0;

                    var firstElem = _analyzedMepElements.FirstOrDefault();

                    // ── Compute host level and hanger elevation on background thread ──────
                    // Find matching level (read-only access to AvailableLevels — safe from background)
                    LevelInfo? matchedLevelForPick = null;
                    if (firstElem != null && firstElem.LevelId != ElementId.InvalidElementId)
                    {
                        matchedLevelForPick = AvailableLevels.FirstOrDefault(l => l.LevelId == firstElem.LevelId)
                                           ?? AvailableLevels.FirstOrDefault(l => l.Name.Equals(firstElem.LevelName, StringComparison.OrdinalIgnoreCase));
                    }

                    double hostFloorElevationMm = matchedLevelForPick?.ElevationMm
                                               ?? firstElem?.LevelElevationMm
                                               ?? 0.0;

                    double clrMm = SupportRule.SideClearanceMm > 0 ? SupportRule.SideClearanceMm : 10.0;
                    double ovhMm = SupportRule.ChannelOverhangMm > 0 ? SupportRule.ChannelOverhangMm : 20.0;
                    double tab1HangerElevMm = 0.0;
                    double tab1RodCentersMm = 0.0;
                    double tab1WidthMm = 0.0;
                    double capturedServiceWidth = 0.0;
                    if (firstElem != null)
                    {
                        double relBottomMm = firstElem.WorldBottomElevationMm - hostFloorElevationMm;
                        tab1HangerElevMm = firstElem.Category == MepCategory.CableTray
                            ? relBottomMm - 2.5
                            : relBottomMm - (firstElem.Category == MepCategory.Pipe ? SupportRule.PipeClearanceMm : SupportRule.DuctClearanceMm);

                        capturedServiceWidth = firstElem.Category switch
                        {
                            MepCategory.CableTray => firstElem.WidthMm,
                            MepCategory.Duct => firstElem.Shape == DuctShape.Round 
                                ? firstElem.DiameterMm + (2 * firstElem.InsulationThicknessMm)
                                : firstElem.WidthMm + (2 * firstElem.InsulationThicknessMm),
                            MepCategory.Pipe => firstElem.DiameterMm + (2 * firstElem.InsulationThicknessMm),
                            _ => firstElem.WidthMm > 0 ? firstElem.WidthMm : firstElem.DiameterMm
                        };
                        tab1RodCentersMm = capturedServiceWidth + (2 * clrMm);
                        tab1WidthMm = tab1RodCentersMm + (2 * ovhMm);
                    }

                    // Generate Diagnostic records (safe on background thread — read-only)
                    var diags = _workflowManager.GenerateElementDiagnostics(_analyzedMepElements, Candidates.ToList(), SupportRule);
                    int supported  = diags.Count(d => d.IsSupported);
                    int unsupported = diags.Count(d => !d.IsSupported);

                    // Compute Rod Height from actual floor bottom directly above element
                    double sampleRodHeightMm = 0.0;
                    SupportCandidate? capturedSampleCand = null;
                    if (firstElem != null && _doc != null)
                    {
                        try
                        {
                            double connClrMm = firstElem.Category == MepCategory.CableTray ? 2.5 : (firstElem.Category == MepCategory.Pipe ? SupportRule.PipeClearanceMm : SupportRule.DuctClearanceMm);
                            XYZ testPoint = firstElem.StartPoint;
                            if (firstElem.CenterlineCurve != null && firstElem.LengthMm > 0)
                            {
                                double sampleDistMm = Math.Min(Math.Max(SupportRule.FirstOffsetMm, 100.0), firstElem.LengthMm * 0.5);
                                double normParam = sampleDistMm / firstElem.LengthMm;
                                testPoint = firstElem.CenterlineCurve.Evaluate(normParam, true);
                            }

                            double ductBottomZ = (testPoint.Z * 304.8) - ((firstElem.HeightMm > 0 ? firstElem.HeightMm : firstElem.DiameterMm) / 2.0) - (SupportRule.IncludeInsulation ? firstElem.InsulationThicknessMm : 0.0);
                            double hangerConnectionWorldElevFt = (ductBottomZ - connClrMm) / 304.8;
                            var sampleCand = new SupportCandidate
                            {
                                MepElementId = firstElem.ElementId,
                                LevelId = firstElem.LevelId,
                                LevelName = firstElem.LevelName,
                                FamilySymbolId = SelectedSymbol?.SymbolId ?? ElementId.InvalidElementId,
                                Position = new XYZ(testPoint.X, testPoint.Y, hangerConnectionWorldElevFt),
                                CenterlinePosition = testPoint
                            };
                            _floorService.DetectFloorAndCalculateRod(_doc, sampleCand, SupportRule);
                            if (sampleCand.RodLengthMm > 0)
                            {
                                sampleRodHeightMm = sampleCand.RodLengthMm;
                            }
                            capturedSampleCand = sampleCand;
                        }
                        catch { }
                    }

                    // Capture locals for Dispatcher closure
                    int pickedCount        = pickedCountBg;
                    double totalLen        = totalLenBg;
                    var capturedElev       = tab1HangerElevMm;
                    var capturedWidth      = tab1WidthMm;
                    var capturedRodCenters = tab1RodCentersMm;
                    var capturedLevel      = matchedLevelForPick;
                    var capturedElements   = _analyzedMepElements.ToList();
                    var capturedDiags      = diags;
                    var capturedRodHeight  = sampleRodHeightMm;
                    var capturedCand       = capturedSampleCand;
                    string catStr          = SelectedCategory.ToString();
                    string summarySystem   = string.IsNullOrWhiteSpace(firstElem?.SystemName) ? (SelectedCategory == MepCategory.CableTray ? "Power / Data" : "CHWS") : firstElem!.SystemName;
                    string summaryLvl      = string.IsNullOrWhiteSpace(firstElem?.LevelName) ? "Level 1" : firstElem!.LevelName;
                    string summaryInfo     = $"{SelectedCategory}s ({SelectedScope})";

                    // ── ALL UI writes must go through the Dispatcher ─────────────────────
                    (_mainWindowRef?.Dispatcher ?? System.Windows.Application.Current?.Dispatcher)?.Invoke(() =>
                    {
                        SelectedElementsCount = pickedCountBg;
                        TotalLengthMeters     = totalLenBg;
                        SummarySystem       = summarySystem;
                        SummaryLevel        = summaryLvl;
                        SummarySelectionInfo = summaryInfo;

                        // Auto-select host level
                        if ((SelectedLevel == null || SelectedLevel.IsAuto) && capturedLevel != null)
                        {
                            SelectedLevel = capturedLevel;
                            SupportRule.TargetLevelIdValue = capturedLevel.LevelId.GetIdValue();
                            SupportRule.TargetLevelName    = capturedLevel.Name;
                        }

                        _lastCalculatedRodHeightMm = capturedRodHeight;
                        if (capturedCand != null)
                        {
                            _lastSelectedMepId = capturedCand.MepElementIdText;
                            _lastMepLevel = capturedCand.MepLevelText;
                            _lastDetectedFloorId = capturedCand.DetectedFloorIdText;
                            _lastDetectedFloorName = capturedCand.SlabName;
                            _lastDetectedFloorLevel = capturedCand.DetectedFloorLevelText;
                            _lastFloorUndersideMm = capturedCand.SlabBottomElevationMm;
                            _lastRodBottomElevationMm = capturedCand.RodBottomElevationMm;
                            _lastFinalRodTopXyz = capturedCand.FinalRodTopXyzText;
                            _lastFloorConnectionStatus = capturedCand.FloorConnectionStatus;

                            OnPropertyChanged(nameof(SelectedMepElementIdDisplay));
                            OnPropertyChanged(nameof(MepLevelDisplay));
                            OnPropertyChanged(nameof(DetectedFloorIdDisplay));
                            OnPropertyChanged(nameof(DetectedFloorNameDisplay));
                            OnPropertyChanged(nameof(DetectedFloorLevelDisplay));
                            OnPropertyChanged(nameof(ActualFloorUndersideDisplay));
                            OnPropertyChanged(nameof(RodBottomElevationDisplay));
                            OnPropertyChanged(nameof(FinalRodTopXyzDisplay));
                            OnPropertyChanged(nameof(FloorConnectionStatusDisplay));
                        }

                        OnPropertyChanged(nameof(CalculatedRodHeightMm));
                        OnPropertyChanged(nameof(CalculatedRodHeightDisplay));
                        ElevationFromLevelMm = Math.Round(capturedElev, 1);
                        CalculatedServiceWidthMm = capturedServiceWidth;
                        CalculatedSupportWidthMm = capturedRodCenters;

                        // Update dynamic parameters on UI thread
                        UpdateDynamicParametersFromMep(SelectedTypeParameters, capturedElev, capturedWidth, capturedRodCenters, ovhMm, clrMm, SelectedLevel, capturedRodHeight);

                        // Populate MEP properties panel
                        PopulateMepProperties(capturedElements);

                        // Multi-Layer mapping
                        if (SelectedCategory == MepCategory.CableTray && capturedElements.Count >= 2)
                        {
                            var sortedByElev = capturedElements.OrderBy(m => m.StartPoint.Z).ToList();
                            for (int i = 0; i < Math.Min(sortedByElev.Count, LayerMappings.Count); i++)
                            {
                                LayerMappings[i].MepElementId = sortedByElev[i].ElementId;
                                LayerMappings[i].ElevationMm  = sortedByElev[i].StartPoint.Z * 304.8;
                                LayerMappings[i].Status       = "Mapped";
                                LayerMappings[i].IsAssigned    = true;
                            }
                        }

                        // Diagnostics
                        ElementDiagnostics.Clear();
                        foreach (var d in capturedDiags) ElementDiagnostics.Add(d);

                        StatusText    = "READY";
                        StatusDetails = $"Processed {pickedCount} {catStr} elements ({totalLen:F1} m). Supported: {supported}, Unsupported: {unsupported}.";
                        NotifyCountsChanged();
                        OnPropertyChanged(nameof(SupportedElementsCount));
                        OnPropertyChanged(nameof(UnsupportedElementsCount));
                        OnPropertyChanged(nameof(ElementDiagnostics));
                    });
                }
                finally
                {
                    IsBusy = false;
                    // Restore window after pick completes
                    if (isInteractive)
                    {
                        _mainWindowRef?.Dispatcher.BeginInvoke(() =>
                        {
                            _mainWindowRef?.Show();
                            _mainWindowRef?.Activate();
                        });
                    }
                }
            }, "PickElements");
        }

        private enum ElevationOverrideType { Bottom, Middle, Top }
        private static readonly Regex _numberRegex = new Regex(@"[-+]?[0-9]*\.?[0-9]+", RegexOptions.Compiled);

        private bool TryParseElevationInput(string input, double hostLevelElevationMm, double originalWorldElevMm, out double worldElevMm, out double relElevMm)
        {
            worldElevMm = 0.0;
            relElevMm = 0.0;
            if (string.IsNullOrWhiteSpace(input)) return false;

            // Check if dual elevation format: "<rel> mm (Level) | <world> mm (World)"
            if (input.Contains('|'))
            {
                var parts = input.Split('|');
                var mRel = _numberRegex.Match(parts[0]);
                var mWorld = parts.Length > 1 ? _numberRegex.Match(parts[1]) : Match.Empty;

                double pRel = 0.0;
                double pWorld = 0.0;
                bool hasRel = mRel.Success && double.TryParse(mRel.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out pRel);
                bool hasWorld = mWorld.Success && double.TryParse(mWorld.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out pWorld);

                if (hasRel && hasWorld)
                {
                    // Check if world was changed by the user compared to original
                    if (Math.Abs(pWorld - originalWorldElevMm) > 0.05)
                    {
                        worldElevMm = pWorld;
                        relElevMm = worldElevMm - hostLevelElevationMm;
                    }
                    else
                    {
                        relElevMm = pRel;
                        worldElevMm = hostLevelElevationMm + relElevMm;
                    }
                    return true;
                }
                if (hasWorld)
                {
                    worldElevMm = pWorld;
                    relElevMm = worldElevMm - hostLevelElevationMm;
                    return true;
                }
                if (hasRel)
                {
                    relElevMm = pRel;
                    worldElevMm = hostLevelElevationMm + relElevMm;
                    return true;
                }
                return false;
            }

            // Single number entered (e.g. "3725", "-21142", "3750 mm")
            var match = _numberRegex.Match(input);
            if (!match.Success || !double.TryParse(match.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double val))
                return false;

            if (hostLevelElevationMm != 0)
            {
                if (val < 0 && hostLevelElevationMm > 0)
                {
                    // Negative value when level is positive indicates level-relative
                    relElevMm = val;
                    worldElevMm = hostLevelElevationMm + relElevMm;
                    return true;
                }
                if (val > 0 && Math.Abs(val - hostLevelElevationMm) > Math.Abs(val))
                {
                    // Value is closer to world coordinate
                    worldElevMm = val;
                    relElevMm = worldElevMm - hostLevelElevationMm;
                    return true;
                }
            }

            worldElevMm = val;
            relElevMm = val - hostLevelElevationMm;
            return true;
        }

        private void ApplyTab1ElevationOverride(string input, ElevationOverrideType type, double hostLevelElevationMm, double originalWorldElevMm)
        {
            if (string.IsNullOrWhiteSpace(input)) return;
            if (!TryParseElevationInput(input, hostLevelElevationMm, originalWorldElevMm, out double worldElevMm, out double relElevMm))
                return;

            foreach (var elem in _analyzedMepElements)
            {
                if (type == ElevationOverrideType.Bottom)
                {
                    elem.BottomElevationMm = relElevMm;
                }
                else if (type == ElevationOverrideType.Middle)
                {
                    elem.MiddleElevationMm = relElevMm;
                }
                else if (type == ElevationOverrideType.Top)
                {
                    elem.TopElevationMm = relElevMm;
                }
            }

            foreach (var cand in Candidates)
            {
                if (type == ElevationOverrideType.Bottom)
                {
                    cand.ElevationMm = worldElevMm;
                    cand.BottomBoundaryElevationMm = worldElevMm;
                    cand.ElevationFromLevelMm = relElevMm;
                    cand.Position = new XYZ(cand.Position.X, cand.Position.Y, worldElevMm / 304.8);
                }
                else if (type == ElevationOverrideType.Middle)
                {
                    cand.CenterlinePosition = new XYZ(cand.CenterlinePosition.X, cand.CenterlinePosition.Y, worldElevMm / 304.8);
                }
            }
            OnPropertyChanged(nameof(Candidates));
        }

        private void ApplyTab1LevelOverride(string levelName)
        {
            if (string.IsNullOrWhiteSpace(levelName)) return;
            var trimmed = levelName.Trim();
            var matchedLvl = AvailableLevels.FirstOrDefault(l =>
                l.Name.Equals(trimmed, StringComparison.OrdinalIgnoreCase) ||
                trimmed.Contains(l.Name, StringComparison.OrdinalIgnoreCase) ||
                l.Name.Contains(trimmed, StringComparison.OrdinalIgnoreCase));

            if (matchedLvl != null)
            {
                SelectedLevel = matchedLvl;
                SupportRule.TargetLevelIdValue = matchedLvl.LevelId.GetIdValue();
                SupportRule.TargetLevelName = matchedLvl.Name;

                foreach (var cand in Candidates)
                {
                    cand.LevelId = matchedLvl.LevelId;
                    cand.LevelName = matchedLvl.Name;
                    cand.ElevationFromLevelMm = cand.ElevationMm - matchedLvl.ElevationMm;
                }
                StatusDetails = $"Tab 1 reference level overridden to: {matchedLvl.Name}";
            }
        }

        private void ApplyCombineElevationOverride(string input, ElevationOverrideType type, double hostLevelElevationMm, double originalWorldElevMm)
        {
            if (string.IsNullOrWhiteSpace(input)) return;
            if (!TryParseElevationInput(input, hostLevelElevationMm, originalWorldElevMm, out double worldElevMm, out double relElevMm))
                return;

            foreach (var group in CombineServiceGroups)
            {
                switch (type)
                {
                    case ElevationOverrideType.Bottom:
                        group.MinBottomElevationMm = worldElevMm;
                        group.AverageElevationMm = (group.MinBottomElevationMm + group.MaxTopElevationMm) / 2.0;
                        break;
                    case ElevationOverrideType.Middle:
                        group.AverageElevationMm = worldElevMm;
                        break;
                    case ElevationOverrideType.Top:
                        group.MaxTopElevationMm = worldElevMm;
                        group.AverageElevationMm = (group.MinBottomElevationMm + group.MaxTopElevationMm) / 2.0;
                        break;
                }
            }

            foreach (var elem in _combineAnalyzedElements)
            {
                if (type == ElevationOverrideType.Bottom)
                {
                    elem.BottomElevationMm = relElevMm;
                }
                else if (type == ElevationOverrideType.Middle)
                {
                    elem.MiddleElevationMm = relElevMm;
                }
                else if (type == ElevationOverrideType.Top)
                {
                    elem.TopElevationMm = relElevMm;
                }
            }

            if (CombineCandidates.Count > 0)
            {
                foreach (var cand in CombineCandidates)
                {
                    if (type == ElevationOverrideType.Bottom)
                    {
                        cand.ElevationMm = worldElevMm;
                        cand.BottomBoundaryElevationMm = worldElevMm;
                        cand.ElevationFromLevelMm = relElevMm;
                        cand.Position = new XYZ(cand.Position.X, cand.Position.Y, worldElevMm / 304.8);
                    }
                    else if (type == ElevationOverrideType.Middle)
                    {
                        cand.CenterlinePosition = new XYZ(cand.CenterlinePosition.X, cand.CenterlinePosition.Y, worldElevMm / 304.8);
                    }
                }
                OnPropertyChanged(nameof(CombineCandidates));
            }
        }

        private void ApplyCombineLevelOverride(string levelName)
        {
            if (string.IsNullOrWhiteSpace(levelName)) return;
            var trimmed = levelName.Trim();
            var matchedLvl = AvailableLevels.FirstOrDefault(l =>
                l.Name.Equals(trimmed, StringComparison.OrdinalIgnoreCase) ||
                trimmed.Contains(l.Name, StringComparison.OrdinalIgnoreCase) ||
                l.Name.Contains(trimmed, StringComparison.OrdinalIgnoreCase));

            if (matchedLvl != null)
            {
                SelectedLevel = matchedLvl;
                SupportRule.TargetLevelIdValue = matchedLvl.LevelId.GetIdValue();
                SupportRule.TargetLevelName = matchedLvl.Name;

                foreach (var group in CombineServiceGroups)
                {
                    group.LevelId = matchedLvl.LevelId;
                    group.LevelName = matchedLvl.Name;
                }

                foreach (var cand in CombineCandidates)
                {
                    cand.LevelId = matchedLvl.LevelId;
                    cand.LevelName = matchedLvl.Name;
                    cand.ElevationFromLevelMm = cand.ElevationMm - matchedLvl.ElevationMm;
                }
                StatusDetails = $"Combine reference level overridden to: {matchedLvl.Name}";
            }
        }

        /// <summary>Populate the MEP Properties panel with real Revit-read values for all selected elements.</summary>
        private void PopulateMepProperties(List<MepElementInfo> elements)
        {
            SelectedMepProperties.Clear();
            if (elements.Count == 0) return;

            if (elements.Count == 1)
            {
                var e = elements[0];
                SelectedMepProperties.Add(new MepPropertyItem("Element ID", e.ElementId.GetIdValue().ToString(), isEditable: false));
                SelectedMepProperties.Add(new MepPropertyItem("Category", e.CategoryName, isEditable: false));
                SelectedMepProperties.Add(new MepPropertyItem("Family", e.FamilyName, isEditable: false));
                SelectedMepProperties.Add(new MepPropertyItem("Type", e.TypeName, isEditable: false));
                SelectedMepProperties.Add(new MepPropertyItem("System", string.IsNullOrEmpty(e.SystemName) ? "—" : e.SystemName, isEditable: true));
                SelectedMepProperties.Add(new MepPropertyItem("Reference Level", e.LevelName, isEditable: true, isHeader: false, onValueChanged: newLvl => ApplyTab1LevelOverride(newLvl)));
                SelectedMepProperties.Add(new MepPropertyItem("Level Elevation", $"{e.LevelElevationMm:F1} mm", isEditable: true));

                // Primary elevation readouts: Upper (Top), Middle, Bottom elevations
                SelectedMepProperties.Add(new MepPropertyItem(
                    "Bottom Elevation",
                    $"{e.BottomElevationMm:F1} mm (Level) | {e.WorldBottomElevationMm:F1} mm (World)",
                    isEditable: true,
                    isHeader: false,
                    onValueChanged: newVal => ApplyTab1ElevationOverride(newVal, ElevationOverrideType.Bottom, e.LevelElevationMm, e.WorldBottomElevationMm)));

                SelectedMepProperties.Add(new MepPropertyItem(
                    "Middle Elevation",
                    $"{e.MiddleElevationMm:F1} mm (Level) | {e.WorldMiddleElevationMm:F1} mm (World)",
                    isEditable: true,
                    isHeader: false,
                    onValueChanged: newVal => ApplyTab1ElevationOverride(newVal, ElevationOverrideType.Middle, e.LevelElevationMm, e.WorldMiddleElevationMm)));

                SelectedMepProperties.Add(new MepPropertyItem(
                    "Upper Elevation",
                    $"{e.TopElevationMm:F1} mm (Level) | {e.WorldTopElevationMm:F1} mm (World)",
                    isEditable: true,
                    isHeader: false,
                    onValueChanged: newVal => ApplyTab1ElevationOverride(newVal, ElevationOverrideType.Top, e.LevelElevationMm, e.WorldTopElevationMm)));

                if (e.DiameterMm > 0)
                    SelectedMepProperties.Add(new MepPropertyItem("Diameter", $"{e.DiameterMm:F1} mm", isEditable: true));
                if (e.WidthMm > 0)
                    SelectedMepProperties.Add(new MepPropertyItem("Width", $"{e.WidthMm:F1} mm", isEditable: true));
                if (e.HeightMm > 0)
                    SelectedMepProperties.Add(new MepPropertyItem("Height", $"{e.HeightMm:F1} mm", isEditable: true));
                if (e.Category == MepCategory.Duct && e.Shape != Domain.Enums.DuctShape.Unknown)
                    SelectedMepProperties.Add(new MepPropertyItem("Duct Shape", e.Shape.ToString(), isEditable: true));
                SelectedMepProperties.Add(new MepPropertyItem("Length", $"{e.LengthMm:F1} mm", isEditable: true));
                if (e.InsulationThicknessMm > 0)
                    SelectedMepProperties.Add(new MepPropertyItem("Insulation Thickness", $"{e.InsulationThicknessMm:F1} mm", isEditable: true));

                double serviceWidth = e.Category switch
                {
                    MepCategory.CableTray => e.WidthMm,
                    MepCategory.Duct => e.Shape == DuctShape.Round
                        ? e.DiameterMm + (2 * e.InsulationThicknessMm)
                        : e.WidthMm + (2 * e.InsulationThicknessMm),
                    MepCategory.Pipe => e.DiameterMm + (2 * e.InsulationThicknessMm),
                    _ => e.WidthMm > 0 ? e.WidthMm : e.DiameterMm
                };
                SelectedMepProperties.Add(new MepPropertyItem("Service Size", $"{serviceWidth:F1} mm", isEditable: false));
                SelectedMepProperties.Add(new MepPropertyItem("Side Clearance (Left & Right)", $"{SideClearanceMm:F1} mm", isEditable: true, isHeader: false, onValueChanged: newVal =>
                {
                    if (double.TryParse(newVal.Replace("mm", "").Trim(), out double parsed))
                    {
                        SideClearanceMm = parsed;
                    }
                }));
                SelectedMepProperties.Add(new MepPropertyItem("Support Width", $"{CalculatedSupportWidthMm:F1} mm", isEditable: true, isHeader: false, onValueChanged: newVal =>
                {
                    if (double.TryParse(newVal.Replace("mm", "").Trim(), out double parsed))
                    {
                        CalculatedSupportWidthMm = parsed;
                    }
                }));

                SelectedMepProperties.Add(new MepPropertyItem("Is Sloped", e.IsSloped ? $"Yes ({e.Slope * 100:F2}%)": "No", isEditable: true));
                SelectedMepProperties.Add(new MepPropertyItem("Boundary", e.BoundaryStatus, isEditable: true));
                if (!string.IsNullOrEmpty(e.FittingsDetails))
                    SelectedMepProperties.Add(new MepPropertyItem("Connected Fittings", e.FittingsDetails, isEditable: true));
            }
            else
            {
                // Multi-element summary
                SelectedMepProperties.Add(new MepPropertyItem("Elements Selected", elements.Count.ToString(), isEditable: false));
                SelectedMepProperties.Add(new MepPropertyItem("Category", elements[0].CategoryName, isEditable: false));
                SelectedMepProperties.Add(new MepPropertyItem("Reference Level", elements[0].LevelName, isEditable: true, isHeader: false, onValueChanged: newLvl => ApplyTab1LevelOverride(newLvl)));
                SelectedMepProperties.Add(new MepPropertyItem("Total Length", $"{elements.Sum(x => x.LengthMm):F1} mm", isEditable: true));
                double avgBottomRel = elements.Where(x => x.BottomElevationMm != 0).Select(x => x.BottomElevationMm).DefaultIfEmpty(0).Average();
                double avgMiddleRel = elements.Where(x => x.MiddleElevationMm != 0).Select(x => x.MiddleElevationMm).DefaultIfEmpty(0).Average();
                double avgTopRel = elements.Where(x => x.TopElevationMm != 0).Select(x => x.TopElevationMm).DefaultIfEmpty(0).Average();
                double avgBottomWorld = elements.Select(x => x.WorldBottomElevationMm).DefaultIfEmpty(0).Average();
                double avgMiddleWorld = elements.Select(x => x.WorldMiddleElevationMm).DefaultIfEmpty(0).Average();
                double avgTopWorld = elements.Select(x => x.WorldTopElevationMm).DefaultIfEmpty(0).Average();

                double hostLvlElev = elements[0].LevelElevationMm;

                SelectedMepProperties.Add(new MepPropertyItem(
                    "Avg. Bottom Elevation",
                    $"{avgBottomRel:F1} mm (Level) | {avgBottomWorld:F1} mm (World)",
                    isEditable: true,
                    isHeader: false,
                    onValueChanged: newVal => ApplyTab1ElevationOverride(newVal, ElevationOverrideType.Bottom, hostLvlElev, avgBottomWorld)));

                SelectedMepProperties.Add(new MepPropertyItem(
                    "Avg. Middle Elevation",
                    $"{avgMiddleRel:F1} mm (Level) | {avgMiddleWorld:F1} mm (World)",
                    isEditable: true,
                    isHeader: false,
                    onValueChanged: newVal => ApplyTab1ElevationOverride(newVal, ElevationOverrideType.Middle, hostLvlElev, avgMiddleWorld)));

                SelectedMepProperties.Add(new MepPropertyItem(
                    "Avg. Upper Elevation",
                    $"{avgTopRel:F1} mm (Level) | {avgTopWorld:F1} mm (World)",
                    isEditable: true,
                    isHeader: false,
                    onValueChanged: newVal => ApplyTab1ElevationOverride(newVal, ElevationOverrideType.Top, hostLvlElev, avgTopWorld)));

                if (elements[0].DiameterMm > 0)
                    SelectedMepProperties.Add(new MepPropertyItem("Diameter", $"{elements[0].DiameterMm:F1} mm (first)", isEditable: true));
                if (elements[0].WidthMm > 0)
                    SelectedMepProperties.Add(new MepPropertyItem("Width", $"{elements[0].WidthMm:F1} mm (first)", isEditable: true));
                if (elements[0].HeightMm > 0)
                    SelectedMepProperties.Add(new MepPropertyItem("Height", $"{elements[0].HeightMm:F1} mm (first)", isEditable: true));

                var firstElem = elements[0];
                double multiServiceWidth = firstElem.Category switch
                {
                    MepCategory.CableTray => firstElem.WidthMm,
                    MepCategory.Duct => firstElem.Shape == DuctShape.Round
                        ? firstElem.DiameterMm + (2 * firstElem.InsulationThicknessMm)
                        : firstElem.WidthMm + (2 * firstElem.InsulationThicknessMm),
                    MepCategory.Pipe => firstElem.DiameterMm + (2 * firstElem.InsulationThicknessMm),
                    _ => firstElem.WidthMm > 0 ? firstElem.WidthMm : firstElem.DiameterMm
                };
                SelectedMepProperties.Add(new MepPropertyItem("Service Size", $"{multiServiceWidth:F1} mm (first)", isEditable: false));
                SelectedMepProperties.Add(new MepPropertyItem("Side Clearance (Left & Right)", $"{SideClearanceMm:F1} mm", isEditable: true, isHeader: false, onValueChanged: newVal =>
                {
                    if (double.TryParse(newVal.Replace("mm", "").Trim(), out double parsed))
                    {
                        SideClearanceMm = parsed;
                    }
                }));
                SelectedMepProperties.Add(new MepPropertyItem("Support Width", $"{CalculatedSupportWidthMm:F1} mm", isEditable: true, isHeader: false, onValueChanged: newVal =>
                {
                    if (double.TryParse(newVal.Replace("mm", "").Trim(), out double parsed))
                    {
                        CalculatedSupportWidthMm = parsed;
                    }
                }));

                int sloped = elements.Count(x => x.IsSloped);
                if (sloped > 0)
                    SelectedMepProperties.Add(new MepPropertyItem("Sloped Elements", sloped.ToString(), isEditable: true));
            }

            OnPropertyChanged(nameof(SelectedMepProperties));
            OnPropertyChanged(nameof(HasMepProperties));
        }

        public bool HasMepProperties => SelectedMepProperties.Count > 0;

        /// <summary>Populate the Combine MEP Properties panel with real Revit-read values for all combined selected elements.</summary>
        private void PopulateCombineMepProperties(List<MepElementInfo> elements)
        {
            CombineMepProperties.Clear();
            if (elements.Count == 0) { OnPropertyChanged(nameof(HasCombineMepProperties)); return; }

            // Header: selection summary
            CombineMepProperties.Add(new MepPropertyItem("Elements Selected", elements.Count.ToString(), isEditable: false));

            // Per-category breakdown
            var byCategory = elements.GroupBy(e => e.CategoryName).ToList();
            foreach (var grp in byCategory)
                CombineMepProperties.Add(new MepPropertyItem($"  — {grp.Key}", $"{grp.Count()} element(s)", isEditable: false));

            // Level
            var lvlDistinct = elements.Select(e => e.LevelName).Distinct().ToList();
            CombineMepProperties.Add(new MepPropertyItem("Reference Level(s)", string.Join(", ", lvlDistinct), isEditable: true, isHeader: false, onValueChanged: newLvl => ApplyCombineLevelOverride(newLvl)));

            // Slope Status & Geometry Analysis
            var slopedElems = elements.Where(e => e.IsSloped).ToList();
            if (slopedElems.Count > 0)
            {
                double maxSlopeDeg = slopedElems.Max(e => Math.Abs(e.SlopeDegrees));
                double maxSlopeRatio = slopedElems.Max(e => Math.Abs(e.Slope));
                CombineMepProperties.Add(new MepPropertyItem("Slope Status", $"Sloped ({slopedElems.Count}/{elements.Count} elements, {maxSlopeDeg:F2}°, Ratio {maxSlopeRatio:F4})", isEditable: true));
            }
            else
            {
                CombineMepProperties.Add(new MepPropertyItem("Slope Status", "Horizontal (0.00°)", isEditable: true));
            }

            // World elevations (bottom, middle, top)
            double minBottomWorld = elements.Min(e => e.WorldBottomElevationMm);
            double maxTopWorld    = elements.Max(e => e.WorldTopElevationMm);
            double avgMiddleWorld = elements.Average(e => e.WorldMiddleElevationMm);

            double minBottomRel = elements.Min(e => e.BottomElevationMm);
            double maxTopRel    = elements.Max(e => e.TopElevationMm);
            double avgMiddleRel = elements.Average(e => e.MiddleElevationMm);

            double hostLevelElevationMm = elements.FirstOrDefault()?.LevelElevationMm ?? 0.0;

            CombineMepProperties.Add(new MepPropertyItem(
                "Bottom Elevation (Min)",
                $"{minBottomRel:F1} mm (Level) | {minBottomWorld:F1} mm (World)",
                isEditable: true,
                isHeader: false,
                onValueChanged: newVal => ApplyCombineElevationOverride(newVal, ElevationOverrideType.Bottom, hostLevelElevationMm, minBottomWorld)));

            CombineMepProperties.Add(new MepPropertyItem(
                "Middle Elevation (Avg)",
                $"{avgMiddleRel:F1} mm (Level) | {avgMiddleWorld:F1} mm (World)",
                isEditable: true,
                isHeader: false,
                onValueChanged: newVal => ApplyCombineElevationOverride(newVal, ElevationOverrideType.Middle, hostLevelElevationMm, avgMiddleWorld)));

            CombineMepProperties.Add(new MepPropertyItem(
                "Top Elevation (Max)",
                $"{maxTopRel:F1} mm (Level) | {maxTopWorld:F1} mm (World)",
                isEditable: true,
                isHeader: false,
                onValueChanged: newVal => ApplyCombineElevationOverride(newVal, ElevationOverrideType.Top, hostLevelElevationMm, maxTopWorld)));

            // Detailed per-element listing (up to 20 elements)\
            int limit = Math.Min(elements.Count, 20);
            CombineMepProperties.Add(new MepPropertyItem("─── Per-Element Details ───", "", isEditable: false, isHeader: true));
            for (int i = 0; i < limit; i++)
            {
                var e = elements[i];
                string dims = e.DiameterMm > 0 ? $"Ø{e.DiameterMm:F0}mm" : $"{e.WidthMm:F0}×{e.HeightMm:F0}mm";
                string row  = $"{e.CategoryName} | {dims} | Bot={e.WorldBottomElevationMm:F0}mm | Mid={e.WorldMiddleElevationMm:F0}mm | Top={e.WorldTopElevationMm:F0}mm";
                CombineMepProperties.Add(new MepPropertyItem($"  [{i + 1}] ID {e.ElementId.GetIdValue()}", row, isEditable: true));
            }
            if (elements.Count > limit)
                CombineMepProperties.Add(new MepPropertyItem("  ...", $"({elements.Count - limit} more elements)", isEditable: false));

            // Total run length
            CombineMepProperties.Add(new MepPropertyItem("Total Length", $"{elements.Sum(e => e.LengthMm):F1} mm", isEditable: true));

            OnPropertyChanged(nameof(CombineMepProperties));
            OnPropertyChanged(nameof(HasCombineMepProperties));
        }

        private void ExecutePickLayer(int layerNumber)
        {
            StatusText = "PICKING";
            StatusDetails = $"Pick Cable Tray in Revit for Layer {layerNumber}...";
            IsBusy = true;

            _eventBroker.QueueAction(app =>
            {
                try
                {
                    var elem = _selectionService.PickSingleElement(app.ActiveUIDocument, MepCategory.CableTray, $"Pick Cable Tray for Layer {layerNumber}");
                    if (elem != null)
                    {
                        var analyzed = _workflowManager.AnalyzeMepElements(new List<Element> { elem }, SupportRule);
                        var mepInfo = analyzed.FirstOrDefault();
                        
                        var layer = LayerMappings.FirstOrDefault(l => l.LayerNumber == layerNumber);
                        if (layer != null)
                        {
                            layer.MepElementId = elem.Id;
                            layer.MepCategory = "Cable Tray";
                            layer.ElevationMm = mepInfo != null ? (mepInfo.StartPoint.Z * 304.8) : 0;
                            layer.Status = "Mapped";
                            layer.IsAssigned = true;
                        }

                        // Add to analyzed elements list if not present
                        if (mepInfo != null && !_analyzedMepElements.Any(m => m.ElementId == elem.Id))
                        {
                            _analyzedMepElements.Add(mepInfo);
                            _rawSelectedElements.Add(elem);
                            SelectedElementsCount = _analyzedMepElements.Count;
                            TotalLengthMeters = _analyzedMepElements.Sum(e => e.LengthMm) / 1000.0;
                            SummarySelectionInfo = "Cable Trays (Multi-Layer)";
                        }

                        StatusText = "READY";
                        StatusDetails = $"Layer {layerNumber} assigned to Cable Tray ID {elem.Id.GetIdValue()}.";
                        NotifyCountsChanged();
                    }
                }
                finally
                {
                    IsBusy = false;
                }
            }, "PickLayer");
        }

        private void ExecutePickLayerParam(object? param)
        {
            if (param is int layerNum)
            {
                ExecutePickLayer(layerNum);
            }
            else if (param is LayerMappingItem item)
            {
                ExecutePickLayer(item.LayerNumber);
            }
            else if (int.TryParse(param?.ToString(), out int parsedNum))
            {
                ExecutePickLayer(parsedNum);
            }
        }

        private void ExecuteValidateMapping()
        {
            var assignedLayers = LayerMappings.Where(l => l.IsAssigned).OrderBy(l => l.LayerNumber).ToList();
            if (assignedLayers.Count < 3)
            {
                TaskDialog.Show("Validation Warning", $"Please assign all 3 layers. Currently {assignedLayers.Count}/3 mapped.");
                return;
            }

            if (SupportRule.ValidateLayerOrder)
            {
                var l1 = assignedLayers.FirstOrDefault(l => l.LayerNumber == 1);
                var l2 = assignedLayers.FirstOrDefault(l => l.LayerNumber == 2);
                var l3 = assignedLayers.FirstOrDefault(l => l.LayerNumber == 3);

                if (l1 != null && l2 != null && l3 != null)
                {
                    if (l1.ElevationMm > l2.ElevationMm || l2.ElevationMm > l3.ElevationMm)
                    {
                        var td = new TaskDialog("Layer Elevation Order Check");
                        td.MainInstruction = "Layer elevations are not strictly Lowest → Highest.";
                        td.MainContent = $"Layer 1: {l1.ElevationMm:F0} mm\nLayer 2: {l2.ElevationMm:F0} mm\nLayer 3: {l3.ElevationMm:F0} mm\n\nWould you like to auto-order them from lowest to highest?";
                        td.CommonButtons = TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No;
                        if (td.Show() == TaskDialogResult.Yes)
                        {
                            var sorted = assignedLayers.OrderBy(l => l.ElevationMm).ToList();
                            for (int i = 0; i < sorted.Count; i++)
                            {
                                var target = LayerMappings.FirstOrDefault(m => m.LayerNumber == (i + 1));
                                if (target != null)
                                {
                                    target.MepElementId = sorted[i].MepElementId;
                                    target.ElevationMm = sorted[i].ElevationMm;
                                    target.Status = "Validated";
                                }
                            }
                        }
                    }
                }
            }

            foreach (var l in LayerMappings)
            {
                if (l.IsAssigned) l.Status = "Validated";
            }

            StatusText = "READY";
            StatusDetails = "3-Layer mapping successfully validated. Ready for Preview / Placement.";
            TaskDialog.Show("Layer Mapping Validated", "All 3 Cable Tray layers have been validated successfully!\n\nLayer 1 (Lowest Tray)\nLayer 2 (Middle Tray)\nLayer 3 (Highest Tray)\n\nYou can now click PREVIEW SUPPORTS or PLACE SUPPORTS.");
        }

        private void ExecuteClearSelection()
        {
            _rawSelectedElements.Clear();
            _analyzedMepElements.Clear();
            Candidates.Clear();
            Clashes.Clear();
            SelectedElementsCount = 0;
            TotalLengthMeters = 0;
            SummarySystem = "-";
            SummaryLevel = "-";
            SummarySelectionInfo = "-";
            foreach (var l in LayerMappings)
            {
                l.MepElementId = ElementId.InvalidElementId;
                l.ElevationMm = 0;
                l.Status = "Pending";
                l.IsAssigned = false;
            }
            StatusText = "READY";
            StatusDetails = "Selection cleared.";
            NotifyCountsChanged();
        }

        private void ExecuteRefreshFamilies()
        {
            _eventBroker.QueueAction(app =>
            {
                var doc = app.ActiveUIDocument.Document;
                var categories = _workflowManager.ScanFamilies(doc);
                ProjectFamilyCategories.Clear();
                foreach (var c in categories) ProjectFamilyCategories.Add(c);
                FilterFamilyCategoriesForActiveCategory();

                // Scan all project Levels for host selection (real building floors only)
                var levels = new FilteredElementCollector(doc)
                    .OfClass(typeof(Level))
                    .Cast<Level>()
                    .Where(Revit.Placement.SupportPlacementService.IsRealBuildingFloorLevel)
                    .OrderBy(l => l.Elevation)
                    .ToList();

                AvailableLevels.Clear();
                AvailableLevels.Add(new LevelInfo { Name = "Auto (from MEP Element)", IsAuto = true, LevelId = ElementId.InvalidElementId });
                foreach (var lvl in levels)
                {
                    AvailableLevels.Add(new LevelInfo { Name = lvl.Name, LevelId = lvl.Id, ElevationMm = lvl.Elevation * 304.8 });
                }

                // If active view is a Floor Plan, default to the active view's level
                LevelInfo? defaultViewLevel = null;
                if (_uidoc?.ActiveView is ViewPlan vpInit && vpInit.GenLevel != null)
                {
                    defaultViewLevel = AvailableLevels.FirstOrDefault(l => l.LevelId == vpInit.GenLevel.Id);
                }
                SelectedLevel = defaultViewLevel ?? AvailableLevels.First();

                // Populate Chilled Water Families (Pipe Accessories, Generic Models, Telephone/Communication/Data Devices, etc.)
                ChilledWaterFamilies.Clear();
                var cwCats = ProjectFamilyCategories.Where(c => 
                    c.CategoryName.Equals("Pipe Accessories", StringComparison.OrdinalIgnoreCase) ||
                    c.CategoryName.Equals("Generic Models", StringComparison.OrdinalIgnoreCase) ||
                    c.CategoryName.Equals("Telephone Devices", StringComparison.OrdinalIgnoreCase) ||
                    c.CategoryName.Equals("Communication Devices", StringComparison.OrdinalIgnoreCase) ||
                    c.CategoryName.Equals("Data Devices", StringComparison.OrdinalIgnoreCase) ||
                    c.CategoryName.IndexOf("Telephone", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    c.CategoryName.IndexOf("Communication", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    c.CategoryName.IndexOf("Hanger", StringComparison.OrdinalIgnoreCase) >= 0).ToList();

                if (cwCats.Count == 0) cwCats = ProjectFamilyCategories.ToList();

                foreach (var cat in cwCats)
                {
                    foreach (var fam in cat.Families)
                    {
                        if (!ChilledWaterFamilies.Any(f => f.FamilyName == fam.FamilyName))
                        {
                            ChilledWaterFamilies.Add(fam);
                        }
                    }
                }

                SelectedChilledWaterFamily = ChilledWaterFamilies.FirstOrDefault();

                // Populate Combine Families (all trapeze-capable categories incl. Structural Framing & Device categories)
                CombineFamilies.Clear();
                var combineCats = ProjectFamilyCategories.Where(c =>
                    c.CategoryName.Equals("Generic Models", StringComparison.OrdinalIgnoreCase) ||
                    c.CategoryName.Equals("Structural Framing", StringComparison.OrdinalIgnoreCase) ||
                    c.CategoryName.Equals("Pipe Accessories", StringComparison.OrdinalIgnoreCase) ||
                    c.CategoryName.Equals("Mechanical Equipment", StringComparison.OrdinalIgnoreCase) ||
                    c.CategoryName.Equals("Telephone Devices", StringComparison.OrdinalIgnoreCase) ||
                    c.CategoryName.Equals("Communication Devices", StringComparison.OrdinalIgnoreCase) ||
                    c.CategoryName.Equals("Data Devices", StringComparison.OrdinalIgnoreCase) ||
                    c.CategoryName.IndexOf("Telephone", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    c.CategoryName.IndexOf("Communication", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    c.CategoryName.IndexOf("Hanger", StringComparison.OrdinalIgnoreCase) >= 0).ToList();

                if (combineCats.Count == 0) combineCats = ProjectFamilyCategories.ToList();

                foreach (var cat in combineCats)
                {
                    foreach (var fam in cat.Families)
                    {
                        if (!CombineFamilies.Any(f => f.FamilyName == fam.FamilyName))
                            CombineFamilies.Add(fam);
                    }
                }
                SelectedCombineFamily = CombineFamilies.FirstOrDefault();
            }, "RefreshFamilies");
        }

        private void FilterFamilyCategoriesForActiveCategory()
        {
            if (ProjectFamilyCategories.Count == 0) return;

            string targetCategoryName = SupportRule.TargetFamilyCategory;
            var matchedCat = ProjectFamilyCategories.FirstOrDefault(c => c.CategoryName.Equals(targetCategoryName, StringComparison.OrdinalIgnoreCase))
                             ?? ProjectFamilyCategories.FirstOrDefault();

            SelectedFamilyCategory = matchedCat;
        }

        private void UpdateAvailableFamilies()
        {
            AvailableFamilies.Clear();
            if (SelectedFamilyCategory != null)
            {
                foreach (var fam in SelectedFamilyCategory.Families)
                {
                    AvailableFamilies.Add(fam);
                }
            }
            SelectedFamily = AvailableFamilies.FirstOrDefault();
        }

        private void UpdateAvailableSymbols()
        {
            AvailableSymbols.Clear();
            if (SelectedFamily != null)
            {
                foreach (var sym in SelectedFamily.Symbols)
                {
                    AvailableSymbols.Add(sym);
                }
            }
            SelectedSymbol = AvailableSymbols.FirstOrDefault();
        }

        private void UpdateChilledWaterSymbols()
        {
            ChilledWaterSymbols.Clear();
            if (SelectedChilledWaterFamily != null)
            {
                foreach (var sym in SelectedChilledWaterFamily.Symbols)
                {
                    ChilledWaterSymbols.Add(sym);
                }
            }
            SelectedChilledWaterSymbol = ChilledWaterSymbols.FirstOrDefault();
        }


        private void ExecutePreviewSupports()
        {
            if (_rawSelectedElements.Count > 0)
            {
                _analyzedMepElements = _workflowManager.AnalyzeMepElements(_rawSelectedElements, SupportRule);
            }

            if (_analyzedMepElements.Count == 0 || SelectedSymbol == null) return;

            StatusText = "PREVIEW READY";
            StatusDetails = "Calculating support locations and generating visual preview...";
            IsBusy = true;

            _eventBroker.QueueAction(app =>
            {
                try
                {
                    if (_rawSelectedElements.Count > 0)
                    {
                        _analyzedMepElements = _workflowManager.AnalyzeMepElements(_rawSelectedElements, SupportRule);
                    }

                    List<SupportCandidate> calculatedCandidates;

                    if (EnableMultiLayerSupport && LayerMappings.Any(l => l.IsAssigned))
                    {
                        calculatedCandidates = _workflowManager.GenerateMultiLayerSupportCandidates(
                            app.ActiveUIDocument.Document, 
                            LayerMappings.ToList(), 
                            _analyzedMepElements, 
                            SupportRule);
                    }
                    else
                    {
                        calculatedCandidates = _workflowManager.GenerateSupportCandidates(
                            app.ActiveUIDocument.Document, 
                            _analyzedMepElements, 
                            SupportRule);
                    }

                    Candidates.Clear();
                    foreach (var cand in calculatedCandidates)
                    {
                        Candidates.Add(cand);
                    }

                    // Refresh diagnostics with calculated candidate counts
                    var diags = _workflowManager.GenerateElementDiagnostics(_analyzedMepElements, calculatedCandidates, SupportRule);
                    ElementDiagnostics.Clear();
                    foreach (var d in diags)
                    {
                        ElementDiagnostics.Add(d);
                    }

                    _workflowManager.UpdatePreview(app.ActiveUIDocument.Document, calculatedCandidates);
                    UpdateDiagnosticDisplayFromCandidate(calculatedCandidates.FirstOrDefault());

                    int slabCount = calculatedCandidates.Count(c => c.SlabId != ElementId.InvalidElementId);
                    StatusDetails = $"Calculated {calculatedCandidates.Count} support locations. ({slabCount} structural floors attached).";
                    NotifyCountsChanged();
                    OnPropertyChanged(nameof(SupportedElementsCount));
                    OnPropertyChanged(nameof(UnsupportedElementsCount));
                    OnPropertyChanged(nameof(ElementDiagnostics));
                }
                finally
                {
                    IsBusy = false;
                }
            }, "PreviewSupports");
        }

        private void ExecuteCheckClashes()
        {
            if (Candidates.Count == 0) return;

            StatusText = "CLASHES FOUND";
            StatusDetails = "Checking support candidates for geometric interferences...";
            IsBusy = true;

            _eventBroker.QueueAction(app =>
            {
                try
                {
                    var foundClashes = _workflowManager.RunClashDetection(app.ActiveUIDocument.Document, Candidates.ToList(), _analyzedMepElements, SupportRule);

                    Clashes.Clear();
                    foreach (var c in foundClashes) Clashes.Add(c);

                    StatusDetails = $"Clash check complete: {Clashes.Count} interferences detected.";
                    NotifyCountsChanged();
                }
                finally
                {
                    IsBusy = false;
                }
            }, "CheckClashes");
        }

        private void ExecutePlaceSupports()
        {
            if (Candidates.Count == 0 || SelectedSymbol == null) return;

            StatusText = "PLACING";
            StatusDetails = "Placing hanger families in Revit model...";
            IsBusy = true;

            _eventBroker.QueueAction(app =>
            {
                try
                {
                    SupportRule.DynamicParameters = SelectedTypeParameters.ToList();
                    foreach (var c in Candidates)
                    {
                        c.DynamicParameters = SelectedTypeParameters.ToList();
                    }

                    var result = _workflowManager.PlaceSupports(app.ActiveUIDocument.Document, Candidates.ToList(), SupportRule);
                    _workflowManager.ClearPreview(app.ActiveUIDocument.Document);
                    _workflowManager.UpdateDiagnosticsPlacement(ElementDiagnostics.ToList(), result, Candidates.ToList());
                    UpdateDiagnosticDisplayFromCandidate(SelectedCandidate ?? Candidates.FirstOrDefault());

                    StatusText = "COMPLETED";
                    StatusDetails = $"Placement complete: {result.TotalPlaced} placed, {result.TotalSkipped} skipped, {result.TotalClashes} clashes.";
                    NotifyCountsChanged();
                    OnPropertyChanged(nameof(ElementDiagnostics));

                    var placedIds = Candidates
                        .Where(c => c.PlacedInstanceId != ElementId.InvalidElementId)
                        .Select(c => c.PlacedInstanceId)
                        .ToList();

                    if (placedIds.Count > 0)
                    {
                        try
                        {
                            app.ActiveUIDocument.Selection.SetElementIds(placedIds);
                        }
                        catch { }
                    }

                    int unsupp = ElementDiagnostics.Count(d => !d.IsSupported);
                    var placedLevels = Candidates
                        .Where(c => c.PlacedInstanceId != ElementId.InvalidElementId && !string.IsNullOrWhiteSpace(c.LevelName))
                        .Select(c => c.LevelName)
                        .Distinct()
                        .ToList();
                    string floorText = placedLevels.Count > 0 ? string.Join(", ", placedLevels) : (SelectedLevel?.Name ?? "N/A");

                    var gapWarnings = Candidates
                        .Where(c => c.PlacedInstanceId != ElementId.InvalidElementId && !c.IsRodGeometryVerified)
                        .Select(c => $"Support {c.SupportId}: {c.FloorConnectionStatus} (Slab #{c.SlabId.GetIdValue()} @ {c.SlabBottomElevationMm:F0} mm)")
                        .Take(5)
                        .ToList();

                    ShowPlacementCompletedDialog(
                        processedCount: result.TotalProcessed,
                        placedCount: result.TotalPlaced,
                        skippedCount: result.TotalSkipped,
                        errorsCount: result.TotalClashes + gapWarnings.Count,
                        subtitle: result.TotalPlaced > 0 && result.TotalSkipped == 0 && gapWarnings.Count == 0
                            ? "All selected MEP elements processed successfully."
                            : $"Placed on Floor / Level: {floorText}",
                        details: result.TotalPlaced == 0
                            ? result.Messages.Take(5)
                            : gapWarnings);

                    if (placedIds.Count > 0)
                    {
                        try { app.ActiveUIDocument.ShowElements(placedIds); } catch { }
                    }
                }
                finally
                {
                    IsBusy = false;
                }
            }, "PlaceSupports");
        }

        private void ShowPlacementCompletedDialog(
            int processedCount,
            int placedCount,
            int skippedCount,
            int errorsCount,
            string? subtitle,
            IEnumerable<string>? details)
        {
            var detailList = details?.ToList() ?? new List<string>();
            Action showAction = () =>
            {
                var dlg = new Views.PlacementCompletedDialog(
                    processedCount, placedCount, skippedCount, errorsCount, subtitle, detailList);
                if (_mainWindowRef != null && _mainWindowRef.IsVisible)
                {
                    dlg.Owner = _mainWindowRef;
                }
                dlg.ShowDialog();
            };

            var dispatcher = _mainWindowRef?.Dispatcher ?? System.Windows.Application.Current?.Dispatcher;
            if (dispatcher != null && !dispatcher.CheckAccess())
            {
                dispatcher.Invoke(showAction);
            }
            else
            {
                showAction();
            }
        }

        private void ExecuteExportReport()
        {
            TaskDialog.Show("Export Report", $"Report generated successfully:\n\nSupports: {Candidates.Count}\nClashes: {Clashes.Count}\nTotal Elements: {SelectedElementsCount}");
        }

        private void ExecuteRotate90()
        {
            Rotate90Degrees = !Rotate90Degrees;

            var placedIds = Candidates
                .Where(c => c.PlacedInstanceId != ElementId.InvalidElementId)
                .Select(c => c.PlacedInstanceId)
                .ToList();

            if (placedIds.Count > 0)
            {
                _eventBroker.QueueAction(app =>
                {
                    var doc = app.ActiveUIDocument.Document;
                    using (var t = new Transaction(doc, "Rotate Supports 90°"))
                    {
                        t.Start();
                        foreach (var id in placedIds)
                        {
                            var inst = doc.GetElement(id) as FamilyInstance;
                            if (inst != null && inst.Location is LocationPoint lp)
                            {
                                Line axis = Line.CreateBound(lp.Point, lp.Point + XYZ.BasisZ);
                                ElementTransformUtils.RotateElement(doc, id, axis, Math.PI / 2.0);
                            }
                        }
                        t.Commit();
                    }
                    doc.Regenerate();
                    TaskDialog.Show("Rotated", $"Rotated {placedIds.Count} placed supports by 90°.");
                }, "RotatePlacedSupports90");
            }
            else if (_analyzedMepElements.Count > 0 && SelectedSymbol != null)
            {
                ExecutePreviewSupports();
            }
        }

        private void ExecutePickChilledWaterPipes()
        {
            StatusText = "ANALYZING";
            StatusDetails = "Picking Chilled Water pipes in Revit...";
            IsBusy = true;

            _eventBroker.QueueAction(app =>
            {
                try
                {
                    var pipes = _selectionService.GetElements(app.ActiveUIDocument, MepCategory.Pipe, SelectedScope);
                    _chilledWaterRawElements = pipes;
                    _chilledWaterAnalyzedPipes = _workflowManager.AnalyzeMepElements(pipes, SupportRule);

                    var firstPipe = _chilledWaterAnalyzedPipes.FirstOrDefault();

                    // Find matching level (read-only access — safe from background thread)
                    LevelInfo? cwMatchedLevel = null;
                    if (firstPipe != null && firstPipe.LevelId != ElementId.InvalidElementId)
                    {
                        cwMatchedLevel = AvailableLevels.FirstOrDefault(l => l.LevelId == firstPipe.LevelId)
                                      ?? AvailableLevels.FirstOrDefault(l => l.Name.Equals(firstPipe.LevelName, StringComparison.OrdinalIgnoreCase));
                    }

                    double cwHostElevMm = cwMatchedLevel?.ElevationMm ?? firstPipe?.LevelElevationMm ?? 0.0;

                    double cwHangerElevMm = 0.0;
                    double cwWidthMm = 600.0;
                    if (_chilledWaterAnalyzedPipes.Count > 0)
                    {
                        double minWorldBottomMm = _chilledWaterAnalyzedPipes.Min(p => p.WorldBottomElevationMm);
                        cwHangerElevMm = (minWorldBottomMm - cwHostElevMm) - SupportRule.ChilledWaterBottomClearanceMm;
                    }

                    // Group pipes (safe on background thread)
                    var groups = _workflowManager.GroupChilledWaterPipes(_chilledWaterAnalyzedPipes, SupportRule);
                    double cwClrMm = SupportRule.ChilledWaterPipeToRodClearanceMm > 0 ? SupportRule.ChilledWaterPipeToRodClearanceMm : 10.0;
                    double cwOvhMm = SupportRule.ChilledWaterChannelOverhangMm > 0 ? SupportRule.ChilledWaterChannelOverhangMm : 20.0;
                    double rawSpan = groups.FirstOrDefault()?.TransverseSpanMm ?? 400.0;
                    double cwRodCentersMm = rawSpan + (2.0 * cwClrMm);
                    double cwChannelLenMm = cwRodCentersMm + (2.0 * cwOvhMm);
                    cwWidthMm = groups.FirstOrDefault()?.TotalBoundingSpanMm ?? cwChannelLenMm;

                    int cwCount  = _chilledWaterAnalyzedPipes.Count;
                    double cwLen = _chilledWaterAnalyzedPipes.Sum(p => p.LengthMm) / 1000.0;
                    string cwSys = string.IsNullOrWhiteSpace(firstPipe?.SystemName) ? "Chilled Water (CHWS/CHWR)" : firstPipe!.SystemName;
                    string cwLvl = cwMatchedLevel?.Name ?? (string.IsNullOrWhiteSpace(firstPipe?.LevelName) ? "Level 1" : firstPipe!.LevelName);

                    // Compute Rod Height from actual floor bottom directly above pipe group
                    double cwSampleRodHeightMm = 0.0;
                    SupportCandidate? capturedCwCand = null;
                    if (_chilledWaterAnalyzedPipes.Count > 0 && _doc != null)
                    {
                        try
                        {
                            var firstP = _chilledWaterAnalyzedPipes.First();
                            XYZ cwTestPoint = firstP.StartPoint;
                            if (firstP.CenterlineCurve != null && firstP.LengthMm > 0)
                            {
                                double sampleDistMm = Math.Min(Math.Max(SupportRule.ChilledWaterFirstOffsetMm, 100.0), firstP.LengthMm * 0.5);
                                double normParam = sampleDistMm / firstP.LengthMm;
                                cwTestPoint = firstP.CenterlineCurve.Evaluate(normParam, true);
                            }

                            double minWorldBottomMm = _chilledWaterAnalyzedPipes.Min(p => p.WorldBottomElevationMm);
                            double cwHangerConnWorldElevFt = (minWorldBottomMm - SupportRule.ChilledWaterBottomClearanceMm) / 304.8;
                            var cwSampleCand = new SupportCandidate
                            {
                                MepElementId = firstP.ElementId,
                                LevelId = firstP.LevelId,
                                LevelName = firstP.LevelName,
                                FamilySymbolId = SelectedChilledWaterSymbol?.SymbolId ?? ElementId.InvalidElementId,
                                IsChilledWaterGroup = true,
                                Position = new XYZ(cwTestPoint.X, cwTestPoint.Y, cwHangerConnWorldElevFt),
                                CenterlinePosition = cwTestPoint
                            };
                            _floorService.DetectFloorAndCalculateRod(_doc, cwSampleCand, SupportRule);
                            if (cwSampleCand.RodLengthMm > 0)
                            {
                                cwSampleRodHeightMm = cwSampleCand.RodLengthMm;
                            }
                            capturedCwCand = cwSampleCand;
                        }
                        catch { }
                    }
                    var capturedCwRodHeight = cwSampleRodHeightMm;
                    var capturedChilledWaterCand = capturedCwCand;

                    // ── ALL UI writes on Dispatcher ─────────────────────────────────────
                    (_mainWindowRef?.Dispatcher ?? System.Windows.Application.Current?.Dispatcher)?.Invoke(() =>
                    {
                        ChilledWaterSelectedElementsCount = cwCount;
                        ChilledWaterTotalLengthMeters     = cwLen;
                        ChilledWaterSystemSummary         = cwSys;
                        ChilledWaterLevelSummary          = cwLvl;

                        if ((SelectedLevel == null || SelectedLevel.IsAuto) && cwMatchedLevel != null)
                        {
                            SelectedLevel = cwMatchedLevel;
                            SupportRule.TargetLevelIdValue = cwMatchedLevel.LevelId.GetIdValue();
                            SupportRule.TargetLevelName    = cwMatchedLevel.Name;
                        }

                        if (capturedChilledWaterCand != null)
                        {
                            UpdateDiagnosticDisplayFromCandidate(capturedChilledWaterCand);
                        }

                        ChilledWaterGroups.Clear();
                        foreach (var g in groups) ChilledWaterGroups.Add(g);
                        SelectedChilledWaterGroup = ChilledWaterGroups.FirstOrDefault();

                        _lastCwCalculatedRodHeightMm = capturedCwRodHeight;
                        OnPropertyChanged(nameof(CalculatedRodHeightMm));
                        OnPropertyChanged(nameof(CalculatedRodHeightDisplay));
                        ElevationFromLevelMm = Math.Round(cwHangerElevMm, 1);
                        UpdateDynamicParametersFromMep(ChilledWaterTypeParameters, cwHangerElevMm, cwWidthMm, cwRodCentersMm, cwOvhMm, cwClrMm, SelectedLevel, capturedCwRodHeight);

                        StatusText    = "READY";
                        StatusDetails = $"Detected {ChilledWaterGroups.Count} qualifying pipe group(s) across {cwCount} pipes ({cwLen:F1} m).";
                        NotifyChilledWaterCountsChanged();
                    });
                }
                finally
                {
                    IsBusy = false;
                }
            }, "PickChilledWaterPipes");
        }

        private void ExecutePreviewChilledWaterSupports()
        {
            if (_chilledWaterRawElements.Count > 0)
            {
                _chilledWaterAnalyzedPipes = _workflowManager.AnalyzeMepElements(_chilledWaterRawElements, SupportRule);
                var groups = _workflowManager.GroupChilledWaterPipes(_chilledWaterAnalyzedPipes, SupportRule);
                ChilledWaterGroups.Clear();
                foreach (var g in groups) ChilledWaterGroups.Add(g);
            }

            if (ChilledWaterGroups.Count == 0 || SelectedChilledWaterSymbol == null) return;

            StatusText = "PREVIEW READY";
            StatusDetails = "Calculating common support locations and generating 3D multi-pipe trapeze preview...";
            IsBusy = true;

            _eventBroker.QueueAction(app =>
            {
                try
                {
                    var calculatedCandidates = _workflowManager.GenerateChilledWaterSupportCandidates(
                        app.ActiveUIDocument.Document,
                        ChilledWaterGroups.ToList(),
                        SupportRule);

                    ChilledWaterCandidates.Clear();
                    Candidates.Clear();
                    foreach (var cand in calculatedCandidates)
                    {
                        ChilledWaterCandidates.Add(cand);
                        Candidates.Add(cand);
                    }

                    _workflowManager.UpdatePreview(app.ActiveUIDocument.Document, calculatedCandidates);
                    UpdateDiagnosticDisplayFromCandidate(calculatedCandidates.FirstOrDefault());

                    int slabCount = calculatedCandidates.Count(c => c.SlabId != ElementId.InvalidElementId);
                    StatusDetails = $"Calculated {calculatedCandidates.Count} common support locations for {ChilledWaterGroups.Count} pipe group(s) ({slabCount} structural floors attached).";
                    NotifyChilledWaterCountsChanged();
                    NotifyCountsChanged();
                }
                finally
                {
                    IsBusy = false;
                }
            }, "PreviewChilledWaterSupports");
        }

        private void ExecuteCheckChilledWaterClashes()
        {
            if (ChilledWaterCandidates.Count == 0) return;

            StatusText = "CLASHES FOUND";
            StatusDetails = "Checking common support candidates for geometric interferences...";
            IsBusy = true;

            _eventBroker.QueueAction(app =>
            {
                try
                {
                    var foundClashes = _workflowManager.RunClashDetection(
                        app.ActiveUIDocument.Document, 
                        ChilledWaterCandidates.ToList(), 
                        _chilledWaterAnalyzedPipes, 
                        SupportRule);

                    ChilledWaterClashes.Clear();
                    Clashes.Clear();
                    foreach (var c in foundClashes)
                    {
                        ChilledWaterClashes.Add(c);
                        Clashes.Add(c);
                    }

                    StatusDetails = $"Clash check complete: {ChilledWaterClashes.Count} interferences detected.";
                    NotifyChilledWaterCountsChanged();
                    NotifyCountsChanged();
                }
                finally
                {
                    IsBusy = false;
                }
            }, "CheckChilledWaterClashes");
        }

        private void ExecutePlaceChilledWaterSupports()
        {
            if (ChilledWaterCandidates.Count == 0 || SelectedChilledWaterSymbol == null) return;

            StatusText = "PLACING";
            StatusDetails = "Placing common multi-pipe hanger families in Revit model...";
            IsBusy = true;

            _eventBroker.QueueAction(app =>
            {
                try
                {
                    SupportRule.DynamicParameters = ChilledWaterTypeParameters.ToList();
                    foreach (var c in ChilledWaterCandidates)
                    {
                        c.DynamicParameters = ChilledWaterTypeParameters.ToList();
                    }

                    var result = _workflowManager.PlaceSupports(
                        app.ActiveUIDocument.Document, 
                        ChilledWaterCandidates.ToList(), 
                        SupportRule);
                    _workflowManager.ClearPreview(app.ActiveUIDocument.Document);
                    UpdateDiagnosticDisplayFromCandidate(SelectedChilledWaterCandidate ?? ChilledWaterCandidates.FirstOrDefault());

                    StatusText = "COMPLETED";
                    StatusDetails = $"Placement complete: {result.TotalPlaced} common support(s) placed, {result.TotalSkipped} skipped, {result.TotalClashes} clashes.";
                    NotifyChilledWaterCountsChanged();
                    NotifyCountsChanged();

                    var placedIds = ChilledWaterCandidates
                        .Where(c => c.PlacedInstanceId != ElementId.InvalidElementId)
                        .Select(c => c.PlacedInstanceId)
                        .ToList();

                    if (placedIds.Count > 0)
                    {
                        try
                        {
                            app.ActiveUIDocument.Selection.SetElementIds(placedIds);
                        }
                        catch { }
                    }

                    var placedLevels = ChilledWaterCandidates
                        .Where(c => c.PlacedInstanceId != ElementId.InvalidElementId && !string.IsNullOrWhiteSpace(c.LevelName))
                        .Select(c => c.LevelName)
                        .Distinct()
                        .ToList();
                    string floorText = placedLevels.Count > 0 ? string.Join(", ", placedLevels) : (SelectedLevel?.Name ?? "N/A");

                    ShowPlacementCompletedDialog(
                        processedCount: result.TotalProcessed,
                        placedCount: result.TotalPlaced,
                        skippedCount: result.TotalSkipped,
                        errorsCount: result.TotalClashes,
                        subtitle: result.TotalPlaced > 0 && result.TotalSkipped == 0
                            ? "All selected MEP elements processed successfully."
                            : $"Placed on Floor / Level: {floorText}",
                        details: result.TotalPlaced == 0 ? result.Messages.Take(5) : null);

                    if (placedIds.Count > 0)
                    {
                        try { app.ActiveUIDocument.ShowElements(placedIds); } catch { }
                    }
                }
                finally
                {
                    IsBusy = false;
                }
            }, "PlaceChilledWaterSupports");
        }

        private void ExecuteClearChilledWater()
        {
            _chilledWaterRawElements.Clear();
            _chilledWaterAnalyzedPipes.Clear();
            ChilledWaterGroups.Clear();
            ChilledWaterCandidates.Clear();
            ChilledWaterClashes.Clear();
            ChilledWaterSelectedElementsCount = 0;
            ChilledWaterTotalLengthMeters = 0;
            ChilledWaterSystemSummary = "-";
            ChilledWaterLevelSummary = "-";

            _eventBroker.QueueAction(app =>
            {
                _workflowManager.ClearPreview(app.ActiveUIDocument.Document);
            }, "ClearChilledWaterPreview");

            StatusText = "READY";
            StatusDetails = "Chilled Water selection cleared.";
            NotifyChilledWaterCountsChanged();
        }

        private void ExecuteSelectChilledWaterGroup(object? parameter)
        {
            var idsToSelect = new List<ElementId>();

            if (parameter is ChilledWaterPipeGroup group)
            {
                idsToSelect.AddRange(group.PipeIds);
            }
            else if (parameter is SupportCandidate cand)
            {
                if (cand.ContainedPipeIds != null && cand.ContainedPipeIds.Count > 0)
                {
                    idsToSelect.AddRange(cand.ContainedPipeIds);
                }
                else if (cand.MepElementId != ElementId.InvalidElementId)
                {
                    idsToSelect.Add(cand.MepElementId);
                }
            }

            if (idsToSelect.Count > 0)
            {
                _eventBroker.QueueAction(app =>
                {
                    app.ActiveUIDocument.Selection.SetElementIds(idsToSelect);
                    app.ActiveUIDocument.ShowElements(idsToSelect.First());
                }, "SelectChilledWaterGroupInRevit");
            }
        }

        private void ExecuteSelectElementInRevit(object? parameter)
        {
            ElementId? idToSelect = null;

            if (parameter is ElementId id) idToSelect = id;
            else if (parameter is ClashResult clash) idToSelect = clash.ClashElementId;
            else if (parameter is SupportCandidate candidate) idToSelect = candidate.MepElementId;

            if (idToSelect != null && idToSelect != ElementId.InvalidElementId)
            {
                _eventBroker.QueueAction(app =>
                {
                    app.ActiveUIDocument.Selection.SetElementIds(new List<ElementId> { idToSelect });
                    app.ActiveUIDocument.ShowElements(idToSelect);
                }, "SelectElementInRevit");
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }


    public class BoundaryRuleItem : INotifyPropertyChanged
    {
        private string _categoryName = string.Empty;
        private string _icon = string.Empty;
        private bool _includeInsulation;
        private string _insulationText = "—";
        private double _boundaryOffsetMm;
        private string _totalBoundaryPreview = string.Empty;

        public string CategoryName
        {
            get => _categoryName;
            set { _categoryName = value; OnPropertyChanged(); }
        }

        public string Icon
        {
            get => _icon;
            set { _icon = value; OnPropertyChanged(); }
        }

        public bool IncludeInsulation
        {
            get => _includeInsulation;
            set { _includeInsulation = value; OnPropertyChanged(); }
        }

        public string InsulationText
        {
            get => _insulationText;
            set { _insulationText = value; OnPropertyChanged(); }
        }

        public double BoundaryOffsetMm
        {
            get => _boundaryOffsetMm;
            set { _boundaryOffsetMm = value; OnPropertyChanged(); }
        }

        public string TotalBoundaryPreview
        {
            get => _totalBoundaryPreview;
            set { _totalBoundaryPreview = value; OnPropertyChanged(); }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }

    public class LevelInfo
    {
        public ElementId LevelId { get; set; } = ElementId.InvalidElementId;
        public string Name { get; set; } = string.Empty;
        public double ElevationMm { get; set; }
        public bool IsAuto { get; set; }
        public override string ToString() => Name;
    }

    /// <summary>A key/value row shown in the MEP Properties panel, supporting in-place editing.</summary>
    public class MepPropertyItem : INotifyPropertyChanged
    {
        private string _label = string.Empty;
        private string _value = string.Empty;
        private bool _isEditable = true;
        private bool _isHeader = false;

        public string Label
        {
            get => _label;
            set { _label = value; OnPropertyChanged(); }
        }

        public string Value
        {
            get => _value;
            set
            {
                if (_value != value)
                {
                    _value = value;
                    OnPropertyChanged();
                    OnValueChanged?.Invoke(value);
                }
            }
        }

        public bool IsEditable
        {
            get => _isEditable;
            set { _isEditable = value; OnPropertyChanged(); }
        }

        public bool IsHeader
        {
            get => _isHeader;
            set { _isHeader = value; OnPropertyChanged(); }
        }

        public Action<string>? OnValueChanged { get; set; }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        public MepPropertyItem(string label, string value, bool isEditable = true, bool isHeader = false, Action<string>? onValueChanged = null)
        {
            _label = label;
            _value = value;
            _isEditable = isEditable;
            _isHeader = isHeader;
            OnValueChanged = onValueChanged;
        }
    }
}
