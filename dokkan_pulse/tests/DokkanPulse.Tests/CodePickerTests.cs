using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DokkanPulse.App.Controls;
using DokkanPulse.Core.Codes;

namespace DokkanPulse.Tests;

/// <summary>
/// The dropdown list stays open by itself (StaysOpen="True", so the mouse-up that ends the opening
/// click can't close it) and is closed by the picker. These open a real picker in a window
/// (off-screen, not activated) and check each way of closing it.
/// </summary>
public class CodePickerTests
{
    private static void OnUiThread(Action<Window, CodePicker, Button> test)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var picker = new CodePicker { List = CodeLibrary.Load(TestFiles.RealCodesFolder).Efficacies, Width = 300 };
            var other = new Button { Content = "Somewhere else" };
            var panel = new StackPanel();
            panel.Children.Add(picker);
            panel.Children.Add(other);
            var window = new Window
            {
                Content = panel, Width = 600, Height = 300, Left = -10000, Top = -10000,
                ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.ToolWindow,
            };
            try
            {
                window.Show();
                test(window, picker, other);
            }
            catch (Exception e) { failure = e; }
            finally { window.Close(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) throw new Xunit.Sdk.XunitException("UI test failed: " + failure);
    }

    private static void Open(CodePicker picker)
    {
        picker.Pop.IsOpen = true;
        Assert.True(picker.IsListOpen);
    }

    private static void MouseDownOn(UIElement target) =>
        target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
            { RoutedEvent = UIElement.PreviewMouseDownEvent });

    [Fact]
    public void List_is_not_closed_by_the_popup_itself()
    {
        OnUiThread((_, picker, _) => Assert.True(picker.Pop.StaysOpen));
    }

    [Fact]
    public void Clicking_elsewhere_in_the_window_closes_the_list()
    {
        OnUiThread((_, picker, other) =>
        {
            Open(picker);
            MouseDownOn(other);
            Assert.False(picker.IsListOpen);
        });
    }

    [Fact]
    public void Clicking_the_box_is_not_a_click_outside()
    {
        OnUiThread((_, picker, _) =>
        {
            Open(picker);
            MouseDownOn(picker.Box);
            Assert.True(picker.IsListOpen);
            Assert.True(picker.IsInPicker(picker.Box));
        });
    }

    [Fact]
    public void Pressing_on_an_item_in_the_list_does_not_close_it_before_the_pick()
    {
        OnUiThread((_, picker, other) =>
        {
            picker.Items.ItemsSource = ((CodeList)picker.List!).Entries;
            Open(picker);
            picker.Items.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
            picker.Items.UpdateLayout();
            var item = (UIElement)picker.Items.ItemContainerGenerator.ContainerFromIndex(1);
            Assert.NotNull(item);
            MouseDownOn(item);            // routed on through the window, like a real click in the list
            Assert.True(picker.IsListOpen);
            Assert.True(picker.IsInPicker(picker.Items));
            Assert.False(picker.IsInPicker(other));
        });
    }

    [Fact]
    public void Moving_or_resizing_the_window_closes_the_list()
    {
        OnUiThread((window, picker, _) =>
        {
            Open(picker);
            window.Left += 50;
            Assert.False(picker.IsListOpen);

            Open(picker);
            window.Width += 50;
            window.UpdateLayout();
            Assert.False(picker.IsListOpen);
        });
    }

    private static void WheelOn(UIElement target) =>
        target.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -120) { RoutedEvent = UIElement.PreviewMouseWheelEvent });

    [Fact]
    public void Scrolling_outside_the_picker_closes_the_list()
    {
        OnUiThread((_, picker, other) =>
        {
            Open(picker);
            WheelOn(other);
            Assert.False(picker.IsListOpen);
        });
    }

    [Fact]
    public void Scrolling_inside_the_list_keeps_it_open()
    {
        OnUiThread((_, picker, _) =>
        {
            picker.Items.ItemsSource = ((CodeList)picker.List!).Entries;
            Open(picker);
            picker.Items.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
            picker.Items.UpdateLayout();
            var item = (UIElement)picker.Items.ItemContainerGenerator.ContainerFromIndex(1);
            Assert.NotNull(item);

            WheelOn(item);                // routed on through the window, like a real wheel in the list
            Assert.True(picker.IsListOpen);
            WheelOn(picker.Box);
            Assert.True(picker.IsListOpen);
        });
    }
}
