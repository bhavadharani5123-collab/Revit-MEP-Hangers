using Autodesk.Revit.Attributes;
using Autodesk.Revit.UI;
using MEP_Hangers.Application.ExternalEvents;
using MEP_Hangers.UI.ViewModels;
using MEP_Hangers.UI.Views;
using Nice3point.Revit.Toolkit.External;

namespace MEP_Hangers.Commands
{
    [UsedImplicitly]
    [Transaction(TransactionMode.Manual)]
    public class StartupCommand : ExternalCommand
    {
        private static MainWindow? _mainWindow;

        public override void Execute()
        {
            if (_mainWindow != null && _mainWindow.IsLoaded)
            {
                _mainWindow.Activate();
                return;
            }

            var uiapp = Application;
            var eventBroker = new RevitExternalEventBroker();
            var viewModel = new MainViewModel(uiapp, eventBroker);

            _mainWindow = new MainWindow(viewModel);
            _mainWindow.Show();
        }
    }
}