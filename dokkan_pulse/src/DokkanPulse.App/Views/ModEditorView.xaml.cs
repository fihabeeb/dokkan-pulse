using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DokkanPulse.App.ViewModels;
using DokkanPulse.Core.Codes;

namespace DokkanPulse.App.Views;

public partial class ModEditorView : UserControl
{
    /// <summary>How long a success message stays before it fades.</summary>
    private static readonly TimeSpan ToastHold = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan ToastFade = TimeSpan.FromMilliseconds(600);

    public ModEditorView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is ModEditorViewModel old) old.PropertyChanged -= Vm_PropertyChanged;
            if (e.NewValue is ModEditorViewModel vm) vm.PropertyChanged += Vm_PropertyChanged;
        };
        Unloaded += (_, _) => { if (Vm != null) Vm.PropertyChanged -= Vm_PropertyChanged; };
        Loaded += (_, _) => { if (Vm != null) { Vm.PropertyChanged -= Vm_PropertyChanged; Vm.PropertyChanged += Vm_PropertyChanged; } };
    }

    private ModEditorViewModel? Vm => DataContext as ModEditorViewModel;

    // ------------------------------------------------------------------ status toast

    private void Vm_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ModEditorViewModel.Message) or nameof(ModEditorViewModel.MessageIsError))
            RestartToast();
    }

    /// <summary>Shows the current message fully; a success message then fades out and is cleared. Errors stay.</summary>
    private void RestartToast()
    {
        Toast.BeginAnimation(OpacityProperty, null);
        Toast.Opacity = 1;
        if (Vm is not { } vm || vm.Message.Length == 0 || vm.MessageIsError) return;

        var message = vm.Message;
        var fade = new System.Windows.Media.Animation.DoubleAnimation(1, 0, ToastFade) { BeginTime = ToastHold };
        fade.Completed += (_, _) =>
        {
            // Only clear it if it's still the same message (a newer one restarts the toast).
            if (Vm is { } current && current.Message == message && !current.MessageIsError) current.Message = "";
        };
        Toast.BeginAnimation(OpacityProperty, fade);
    }

    private void DismissToast_Click(object sender, RoutedEventArgs e)
    {
        if (Vm != null) Vm.Message = "";
    }

    /// <summary>Tells the details panel which field has focus: the nearest element with a string Tag.</summary>
    private void Form_PreviewGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        for (var d = e.NewFocus as DependencyObject; d != null && d != Form; d = ParentOf(d))
        {
            if (d is FrameworkElement { Tag: string field } && field.Contains('_'))
            {
                Vm?.FocusField(field);
                return;
            }
        }
    }

    private static DependencyObject? ParentOf(DependencyObject d) =>
        d is Visual ? VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);

    /// <summary>An option picked next to eff_value1/2/3 fills that value, then the picker resets.</summary>
    private void OptionPicked(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox { SelectedItem: CodeOption option, Tag: string which } box || Vm == null) return;
        var command = which switch
        {
            "1" => Vm.PickEffValue1Command,
            "2" => Vm.PickEffValue2Command,
            _ => Vm.PickEffValue3Command,
        };
        command.Execute(option);
        box.SelectedItem = null;
    }
}
