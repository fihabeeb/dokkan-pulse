using System.Windows;
using System.Windows.Controls;
using DokkanPulse.App.ViewModels;

namespace DokkanPulse.App.Views;

public partial class CodesView : UserControl
{
    private bool _reverting;

    public CodesView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (Vm is { } vm) ListPicker.SelectedItem = vm.SelectedList;
        };
    }

    private CodesViewModel? Vm => DataContext as CodesViewModel;

    /// <summary>Switching list asks first about unsaved changes; declining puts the selection back.</summary>
    private void ListPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_reverting || Vm is not { } vm || ListPicker.SelectedItem is not CodeListChoice choice) return;
        if (vm.TrySelectList(choice)) return;
        _reverting = true;
        try { ListPicker.SelectedItem = vm.SelectedList; }
        finally { _reverting = false; }
    }
}
