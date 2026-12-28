using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using SystemLens.App.ViewModels;
using SystemLens.Core.Actions;

namespace SystemLens.App.Views;

public partial class PlanDialog : UserControl
{
    public PlanDialog()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.NewValue is PlanDialogViewModel dialog)
            {
                // The safe choice has the focus first, so Enter never confirms by accident.
                Dispatcher.BeginInvoke(DispatcherPriority.Input, () => CancelButton.Focus());
                dialog.PropertyChanged += (_, change) =>
                {
                    if (change.PropertyName == nameof(PlanDialogViewModel.Phase))
                    {
                        Button next = dialog.Phase == PlanPhase.Running ? StopButton : CloseButton;
                        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => next.Focus());
                    }
                };
            }
        };
    }
}

/// <summary>Visible when every value is true.</summary>
public sealed class AllTrue : IMultiValueConverter
{
    public static AllTrue Instance { get; } = new();

    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) => values.All(v => v is true) ? Visibility.Visible : Visibility.Collapsed;

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Shows the check mark only for a step that ran without a problem.</summary>
public sealed class StepSucceeded : IMultiValueConverter
{
    public static StepSucceeded Instance { get; } = new();

    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
        values is [StepResult { Status: not StepStatus.NotRun }, false] ? Visibility.Visible : Visibility.Collapsed;

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
