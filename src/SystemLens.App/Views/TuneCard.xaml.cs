using System.Windows.Controls;
using System.Windows.Threading;

namespace SystemLens.App.Views;

public partial class TuneCard : UserControl
{
    public TuneCard()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.NewValue is not null)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Input, () => CloseButton.Focus());
            }
        };
    }
}
