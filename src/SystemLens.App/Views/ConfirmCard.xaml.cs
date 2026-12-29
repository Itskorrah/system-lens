using System.Windows.Controls;
using System.Windows.Threading;

namespace SystemLens.App.Views;

public partial class ConfirmCard : UserControl
{
    public ConfirmCard()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.NewValue is not null)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Input, () => AcceptButton.Focus()); // So that Enter is enough.
            }
        };
    }
}
