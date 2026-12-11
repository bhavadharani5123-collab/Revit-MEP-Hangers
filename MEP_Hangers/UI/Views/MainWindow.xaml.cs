using System.Windows;
using MEP_Hangers.UI.ViewModels;

namespace MEP_Hangers.UI.Views
{
    public partial class MainWindow : Window
    {
        public MainWindow(MainViewModel viewModel)
        {
            InitializeComponent();
            DataContext = viewModel;
            // Register window so ViewModel can hide/show it during Revit element picking
            MainViewModel.RegisterMainWindow(this);
        }
    }
}
