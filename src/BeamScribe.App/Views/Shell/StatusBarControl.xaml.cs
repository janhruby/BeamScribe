using System.Windows.Controls;
using BeamScribe.App.Services;

namespace BeamScribe.App.Views.Shell;

public partial class StatusBarControl : UserControl
{
    public StatusBarControl()
    {
        InitializeComponent();
    }

    public void AnnounceValidationError() => LiveRegionHelper.Announce(TransformValidationSummaryText);
}
