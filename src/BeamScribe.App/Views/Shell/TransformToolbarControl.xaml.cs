using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BeamScribe.App.ViewModels;

namespace BeamScribe.App.Views.Shell;

public partial class TransformToolbarControl : UserControl
{
    private MainViewModel? ViewModel => DataContext as MainViewModel;

    public TransformToolbarControl()
    {
        InitializeComponent();
    }

    private void OnTransformBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (ViewModel is not { } vm || e.Key is not (Key.Enter or Key.Escape)) return;

        Action apply;
        string propertyName;

        if (ReferenceEquals(sender, NumXBox))
        {
            apply = () => vm.TransformBar.ApplyPositionOrSize(false, false);
            propertyName = nameof(TransformBarViewModel.NumX);
        }
        else if (ReferenceEquals(sender, NumYBox))
        {
            apply = () => vm.TransformBar.ApplyPositionOrSize(false, false);
            propertyName = nameof(TransformBarViewModel.NumY);
        }
        else if (ReferenceEquals(sender, NumWBox))
        {
            apply = () => vm.TransformBar.ApplyPositionOrSize(true, false);
            propertyName = nameof(TransformBarViewModel.NumW);
        }
        else if (ReferenceEquals(sender, NumHBox))
        {
            apply = () => vm.TransformBar.ApplyPositionOrSize(false, true);
            propertyName = nameof(TransformBarViewModel.NumH);
        }
        else if (ReferenceEquals(sender, NumRotBox))
        {
            apply = vm.TransformBar.ApplyRotation;
            propertyName = nameof(TransformBarViewModel.NumRot);
        }
        else if (ReferenceEquals(sender, NumCornerBox))
        {
            apply = vm.TransformBar.ApplyCornerRadius;
            propertyName = nameof(TransformBarViewModel.NumCornerRadius);
        }
        else
        {
            return;
        }

        if (e.Key == Key.Enter) apply();
        else CancelTransformBoxEdit(sender as TextBox, propertyName);

        e.Handled = true;
    }

    private void OnPositionBoxLostFocus(object sender, RoutedEventArgs e) => ViewModel?.TransformBar.ApplyPositionOrSize(false, false);
    private void OnWidthBoxLostFocus(object sender, RoutedEventArgs e) => ViewModel?.TransformBar.ApplyPositionOrSize(true, false);
    private void OnHeightBoxLostFocus(object sender, RoutedEventArgs e) => ViewModel?.TransformBar.ApplyPositionOrSize(false, true);
    private void OnRotBoxLostFocus(object sender, RoutedEventArgs e) => ViewModel?.TransformBar.ApplyRotation();
    private void OnCornerBoxLostFocus(object sender, RoutedEventArgs e) => ViewModel?.TransformBar.ApplyCornerRadius();

    private void CancelTransformBoxEdit(TextBox? textBox, string propertyName)
    {
        ViewModel?.TransformBar.CancelEdit(propertyName);
        textBox?.SelectAll();
    }
}
