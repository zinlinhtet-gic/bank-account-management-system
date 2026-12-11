using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using bams.desktop.ViewModels;
using Bams.Desktop.Components.NavBar;

namespace bams.desktop.Utils;

internal static class DesktopActivityLog
{
    internal static void Register()
    {
        // Observe activation before instance handlers can navigate, close a dialog, or clear the session.
        EventManager.RegisterClassHandler(typeof(ButtonBase), ButtonBase.ClickEvent,
            new RoutedEventHandler(OnClick), handledEventsToo: true);
        EventManager.RegisterClassHandler(typeof(MenuItem), MenuItem.ClickEvent,
            new RoutedEventHandler(OnClick), handledEventsToo: true);
    }

    private static void OnClick(object sender, RoutedEventArgs args)
    {
        if (ReferenceEquals(sender, args.OriginalSource))
            RecordClick((Control)sender);
    }

    internal static void RecordClick(Control control, string? action = null)
    {
        if (!AppLog.IsEnabled) return;
        try
        {
            string label = AppLog.ActivityField(action ?? ActionLabel(control));
            string screen = AppLog.ActivityField(ScreenName(control));
            AppLog.WriteActivity($"Click \"{label}\" in \"{screen}\"");
        }
        catch (Exception error)
        {
            Debug.WriteLine($"Could not record desktop activity: {error.Message}");
        }
    }

    private static string ActionLabel(Control control)
    {
        string accessibleName = AutomationProperties.GetName(control);
        if (!string.IsNullOrWhiteSpace(accessibleName)) return accessibleName;
        if (control.DataContext is NavItem nav) return nav.Label;
        if (control is MenuItem { Header: string header }) return header;
        if (control is ButtonBase button)
        {
            // A bound row caption can contain account numbers or customer data. Use the action instead.
            if (!BindingOperations.IsDataBound(button, ContentControl.ContentProperty))
            {
                if (button.Content is string caption) return caption;
                if (button.Content is TextBlock text && !BindingOperations.IsDataBound(text, TextBlock.TextProperty))
                    return text.Text;
            }
            if (button.ToolTip is string hint && !BindingOperations.IsDataBound(button, FrameworkElement.ToolTipProperty))
                return hint;
            string? command = BindingOperations.GetBinding(button, ButtonBase.CommandProperty)?.Path?.Path;
            if (!string.IsNullOrEmpty(command))
            {
                string action = command.Split('.')[^1];
                if (action.EndsWith("Command", StringComparison.Ordinal) && action.Length > "Command".Length)
                    return action[..^"Command".Length];
            }
        }
        return string.IsNullOrEmpty(control.Name) ? control.GetType().Name : control.Name;
    }

    private static string ScreenName(Control control)
    {
        var window = Window.GetWindow(control) ?? Application.Current.Windows.OfType<Window>()
            .FirstOrDefault(candidate => candidate.IsActive) ?? Application.Current.MainWindow;
        if (window is MainWindow main)
        {
            if (main.DataContext is MainViewModel shell && shell.CurrentPageLabel.Length > 0)
                return shell.CurrentPageLabel;
            return main.ChangePasswordContentControl.IsVisible ? "Change password" : "Login";
        }
        if (control.DataContext is IDialogViewModel dialog)
            return dialog.GetType().Name.Replace("ViewModel", "");
        return string.IsNullOrWhiteSpace(window?.Title) ? window?.GetType().Name ?? "Desktop" : window.Title;
    }
}
