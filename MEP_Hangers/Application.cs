using System;
using System.IO;
using System.Reflection;
using System.Windows.Media.Imaging;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.UI;
using MEP_Hangers.Commands;

namespace MEP_Hangers
{
    /// <summary>
    ///     Application entry point — creates the MEP Hangers ribbon tab, panel, and button.
    ///     Uses native Autodesk Revit API for reliability and stability.
    /// </summary>
    [UsedImplicitly]
    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public class App : IExternalApplication
    {
        public Result OnStartup(UIControlledApplication application)
        {
            try
            {
                CreateRibbon(application);
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                TaskDialog.Show("MEP Hangers Startup Error", "Failed to initialize MEP Hangers ribbon: " + ex.Message);
                return Result.Failed;
            }
        }

        public Result OnShutdown(UIControlledApplication application)
        {
            return Result.Succeeded;
        }

        private void CreateRibbon(UIControlledApplication application)
        {
            const string tabName = "MEP Hangers";
            const string panelName = "MEP Hangers";

            // 1. Create or get Ribbon Tab
            try
            {
                application.CreateRibbonTab(tabName);
            }
            catch
            {
                // Tab may already exist if created previously
            }

            // 2. Create or get Ribbon Panel
            RibbonPanel? panel = null;
            try
            {
                var panels = application.GetRibbonPanels(tabName);
                if (panels != null)
                {
                    foreach (var p in panels)
                    {
                        if (string.Equals(p.Name, panelName, StringComparison.OrdinalIgnoreCase))
                        {
                            panel = p;
                            break;
                        }
                    }
                }
            }
            catch
            {
                // Ignore ribbon panel search exception
            }

            if (panel == null)
            {
                try
                {
                    panel = application.CreateRibbonPanel(tabName, panelName);
                }
                catch
                {
                    // Fallback: create panel under standard "Add-Ins" tab if custom tab creation fails
                    panel = application.CreateRibbonPanel(panelName);
                }
            }

            // 3. Add PushButton
            string thisAssemblyPath = Assembly.GetExecutingAssembly().Location;

            var buttonData = new PushButtonData(
                "MEP_Hangers_Startup_Button",
                "MEP\nHangers",
                thisAssemblyPath,
                typeof(StartupCommand).FullName)
            {
                ToolTip = "Open MEP Hangers to automatically detect MEP elements (Pipes, Ducts, Cable Trays) and place support hangers.",
                LongDescription = "Analyzes MEP geometry and boundaries, checks clearances and structural slabs/beams, and automatically places hangers at calculated spacing.",
                LargeImage = LoadPngResource("RibbonIcon32.png"),
                Image = LoadPngResource("RibbonIcon16.png")
            };

            panel.AddItem(buttonData);
        }

        private static BitmapImage? LoadPngResource(string iconFileName)
        {
            try
            {
                var uri = new Uri($"pack://application:,,,/MEP_Hangers;component/Resources/Icons/{iconFileName}", UriKind.Absolute);
                return new BitmapImage(uri);
            }
            catch
            {
                // Fallback: try loading from local Resources\Icons\ directory beside DLL
                try
                {
                    string dir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? "";
                    string localPath = Path.Combine(dir, "Resources", "Icons", iconFileName);
                    if (File.Exists(localPath))
                    {
                        return new BitmapImage(new Uri(localPath, UriKind.Absolute));
                    }
                }
                catch
                {
                    // Ignore fallback failure
                }
            }
            return null;
        }
    }
}

namespace Supports
{
    /// <summary>
    ///     Backwards compatibility alias for older addin manifests referencing Supports.App
    /// </summary>
    [UsedImplicitly]
    public class App : MEP_Hangers.App
    {
    }
}