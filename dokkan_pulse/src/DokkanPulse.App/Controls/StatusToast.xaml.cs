using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;

namespace DokkanPulse.App.Controls;

/// <summary>
/// Status toast shared by the mod editor and the condition builder. Bind Message (two-way) and
/// IsError. Success messages fade after <see cref="Hold"/> and are then cleared; errors stay
/// until dismissed with ✕ or replaced by the next message.
/// </summary>
public partial class StatusToast : UserControl
{
    public static readonly TimeSpan Hold = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan Fade = TimeSpan.FromMilliseconds(600);

    public static readonly DependencyProperty MessageProperty = DependencyProperty.Register(
        nameof(Message), typeof(string), typeof(StatusToast),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((StatusToast)d).Restart()));

    public static readonly DependencyProperty IsErrorProperty = DependencyProperty.Register(
        nameof(IsError), typeof(bool), typeof(StatusToast), new PropertyMetadata(false, (d, _) => ((StatusToast)d).Restart()));

    public StatusToast() => InitializeComponent();

    public string Message
    {
        get => (string)GetValue(MessageProperty);
        set => SetValue(MessageProperty, value);
    }

    public bool IsError
    {
        get => (bool)GetValue(IsErrorProperty);
        set => SetValue(IsErrorProperty, value);
    }

    /// <summary>Shows the current message fully; a success message then fades out and is cleared.</summary>
    private void Restart()
    {
        BeginAnimation(OpacityProperty, null);
        Opacity = 1;
        var message = Message ?? "";
        Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (message.Length == 0 || IsError) return;

        var fade = new DoubleAnimation(1, 0, Fade) { BeginTime = Hold };
        fade.Completed += (_, _) =>
        {
            // Only clear it if it's still the same message (a newer one restarts the toast).
            if (Message == message && !IsError) Message = "";
        };
        BeginAnimation(OpacityProperty, fade);
    }

    private void Dismiss_Click(object sender, RoutedEventArgs e) => Message = "";
}
