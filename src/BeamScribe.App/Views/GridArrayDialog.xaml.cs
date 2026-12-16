using System.Globalization;
using System.Windows;

namespace BeamScribe.App.Views;

public partial class GridArrayDialog : Window
{
    public int Columns { get; private set; } = 3;
    public int Rows { get; private set; } = 2;
    public double XGapMm { get; private set; } = 5.0;
    public double YGapMm { get; private set; } = 5.0;

    public GridArrayDialog()
    {
        InitializeComponent();
    }

    private void OnOkClick(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(ColsInput.Text, out int cols) || cols < 1 || cols > 100 ||
            !int.TryParse(RowsInput.Text, out int rows) || rows < 1 || rows > 100)
        {
            MessageBox.Show("Rows and Columns must be integers between 1 and 100.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (!double.TryParse(XGapInput.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double xg) ||
            !double.TryParse(YGapInput.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double yg))
        {
            MessageBox.Show("Gaps must be valid numbers in mm.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        Columns = cols;
        Rows = rows;
        XGapMm = xg;
        YGapMm = yg;
        DialogResult = true;
    }
}
