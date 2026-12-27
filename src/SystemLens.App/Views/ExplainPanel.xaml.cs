using System.ComponentModel;
using System.Windows.Controls;
using SystemLens.App.ViewModels;

namespace SystemLens.App.Views;

public partial class ExplainPanel : UserControl
{
    public ExplainPanel()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.NewValue is ExplainViewModel explain)
            {
                explain.PropertyChanged += OnChanged;
            }
        };
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ExplainViewModel.Topic))
        {
            Scroller.ScrollToTop();
        }
    }
}
