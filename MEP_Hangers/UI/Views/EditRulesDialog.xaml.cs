using System.Collections.ObjectModel;
using System.Windows;
using MEP_Hangers.UI.ViewModels;

namespace MEP_Hangers.UI.Views
{
    /// <summary>
    /// Edit Boundary & Clearance Rules – true editable WPF dialog.
    /// </summary>
    public partial class EditRulesDialog : Window
    {
        // The working copy exposed so the caller can read back changes after OK
        public ObservableCollection<BoundaryRuleItem> Rules { get; }

        public EditRulesDialog(ObservableCollection<BoundaryRuleItem> currentRules)
        {
            InitializeComponent();

            // Work on deep copies so Cancel truly discards
            Rules = new ObservableCollection<BoundaryRuleItem>(
                currentRules.Select(r => new BoundaryRuleItem
                {
                    CategoryName       = r.CategoryName,
                    Icon               = r.Icon,
                    BoundaryOffsetMm   = r.BoundaryOffsetMm,
                    IncludeInsulation  = r.IncludeInsulation,
                    InsulationText     = r.InsulationText,
                    TotalBoundaryPreview = r.TotalBoundaryPreview
                }));

            // Keep preview column live as user edits
            foreach (var rule in Rules)
                rule.PropertyChanged += Rule_PropertyChanged;

            RulesGrid.ItemsSource = Rules;
        }

        private void Rule_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (sender is not BoundaryRuleItem r) return;
            if (e.PropertyName == nameof(BoundaryRuleItem.BoundaryOffsetMm) ||
                e.PropertyName == nameof(BoundaryRuleItem.IncludeInsulation))
            {
                UpdatePreview(r);
            }
        }

        private static void UpdatePreview(BoundaryRuleItem r)
        {
            if (r.IncludeInsulation)
                r.TotalBoundaryPreview = $"Insulation + {r.BoundaryOffsetMm:F1} mm";
            else
                r.TotalBoundaryPreview = $"+ {r.BoundaryOffsetMm:F1} mm";
        }

        private void OK_Click(object sender, RoutedEventArgs e)
        {
            // Commit any in-progress cell edit
            RulesGrid.CommitEdit(System.Windows.Controls.DataGridEditingUnit.Row, true);
            DialogResult = true;
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }

        private void ResetDefaults_Click(object sender, RoutedEventArgs e)
        {
            foreach (var r in Rules)
            {
                switch (r.CategoryName)
                {
                    case "Cable Tray":
                        r.BoundaryOffsetMm  = 0.5;
                        r.IncludeInsulation = false;
                        r.InsulationText    = "—";
                        break;
                    case "Duct":
                        r.BoundaryOffsetMm  = 50.0;
                        r.IncludeInsulation = true;
                        r.InsulationText    = "Auto (From Element)";
                        break;
                    case "Pipe":
                        r.BoundaryOffsetMm  = 25.0;
                        r.IncludeInsulation = true;
                        r.InsulationText    = "Auto (From Element)";
                        break;
                    case "Uninsulated Pipe":
                        r.BoundaryOffsetMm  = 25.0;
                        r.IncludeInsulation = false;
                        r.InsulationText    = "—";
                        break;
                }
                UpdatePreview(r);
            }
        }
    }
}
