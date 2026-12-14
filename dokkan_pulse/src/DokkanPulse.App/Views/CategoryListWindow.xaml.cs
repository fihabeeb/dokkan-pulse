using System.Windows;

namespace DokkanPulse.App.Views;

/// <summary>The Categories… list beside the condition builder (non-modal: it stays open while building).</summary>
public partial class CategoryListWindow : Window
{
    public CategoryListWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => List.FocusSearch();
    }
}
