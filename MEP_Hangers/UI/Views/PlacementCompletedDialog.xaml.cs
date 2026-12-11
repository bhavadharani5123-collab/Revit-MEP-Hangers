using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace MEP_Hangers.UI.Views
{
    public partial class PlacementCompletedDialog : Window
    {
        public PlacementCompletedDialog(
            int processedCount,
            int placedCount,
            int skippedCount,
            int errorsCount,
            string? subtitle = null,
            IEnumerable<string>? details = null)
        {
            InitializeComponent();

            ProcessedCountText.Text = processedCount.ToString();
            PlacedCountText.Text = placedCount.ToString();
            SkippedCountText.Text = skippedCount.ToString();
            ErrorsCountText.Text = errorsCount.ToString();

            if (placedCount == 0 && (skippedCount > 0 || errorsCount > 0))
            {
                var red = (SolidColorBrush)new BrushConverter().ConvertFromString("#DC2626")!;
                CornerAccent.Fill = red;
                StatusBadgeCircle.Background = red;
                StatusBadgeIcon.Data = Geometry.Parse("M 31,18 L 31,34 M 31,42 L 31,44");
                TitleText.Text = "Placement Incomplete";
                SubtitleText.Text = subtitle ?? "No supports could be placed. Review the details below.";
            }
            else if (skippedCount > 0 || errorsCount > 0)
            {
                var amber = (SolidColorBrush)new BrushConverter().ConvertFromString("#D97706")!;
                CornerAccent.Fill = amber;
                StatusBadgeCircle.Background = amber;
                TitleText.Text = "Placement Completed with Notices";
                SubtitleText.Text = subtitle ?? "Placement finished with some skipped items or warnings.";
            }
            else
            {
                TitleText.Text = "Placement Completed";
                SubtitleText.Text = subtitle ?? "All selected MEP elements processed successfully.";
            }

            if (details != null)
            {
                var list = new List<string>(details);
                if (list.Count > 0)
                {
                    DetailsText.Text = string.Join("\n", list);
                    DetailsBox.Visibility = System.Windows.Visibility.Visible;
                }
            }
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                DragMove();
            }
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
