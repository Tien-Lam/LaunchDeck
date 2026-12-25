using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using LaunchDeck.Companion.Localization;

namespace LaunchDeck.Companion.Editor;

public partial class MessageDialog : Window
{
    public MessageBoxResult Result { get; private set; } = MessageBoxResult.None;

    private MessageDialog()
    {
        InitializeComponent();
    }

    public static MessageBoxResult Show(
        Window owner,
        string message,
        string title,
        MessageBoxButton buttons)
    {
        var dialog = new MessageDialog { Owner = owner };
        // Not visible, but read by screen readers when the dialog opens.
        dialog.Title = title;
        AutomationProperties.SetHelpText(dialog, message);
        dialog.TitleText.Text = title;
        // A question ends the message. As its own paragraph, it stays in view while the rest scrolls.
        var split = buttons == MessageBoxButton.OK ? -1 : message.LastIndexOf("\n\n", StringComparison.Ordinal);
        dialog.DetailsText.Text = split < 0 ? message : message[..split];
        dialog.QuestionText.Text = split < 0 ? "" : message[(split + 2)..];
        dialog.QuestionText.Visibility = split < 0 ? Visibility.Collapsed : Visibility.Visible;
        dialog.BuildButtons(buttons);
        // Leaves room for the title, the question and the buttons on a small screen.
        dialog.Details.MaxHeight = Math.Clamp(owner.ActualHeight - 200, 60, 320);
        dialog.ShowDialog();
        return dialog.Result;
    }

    /// <summary>The buttons keep the focus, so the keys that scroll are passed on.</summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        Action? scroll = e.Key switch
        {
            Key.Up => Details.LineUp,
            Key.Down => Details.LineDown,
            Key.PageUp => Details.PageUp,
            Key.PageDown => Details.PageDown,
            Key.Home => Details.ScrollToHome,
            Key.End => Details.ScrollToEnd,
            _ => null
        };
        if (scroll == null || Details.ScrollableHeight == 0) return;
        scroll();
        e.Handled = true;
    }

    private void BuildButtons(MessageBoxButton buttons)
    {
        switch (buttons)
        {
            case MessageBoxButton.YesNo:
                AddButton(Strings.Get("Yes"), MessageBoxResult.Yes, accent: true);
                AddButton(Strings.Get("No"), MessageBoxResult.No);
                break;
            case MessageBoxButton.YesNoCancel:
                AddButton(Strings.Get("Save"), MessageBoxResult.Yes, accent: true);
                AddButton(Strings.Get("DontSave"), MessageBoxResult.No);
                AddButton(Strings.Get("Cancel"), MessageBoxResult.Cancel);
                break;
            case MessageBoxButton.OKCancel:
                AddButton(Strings.Get("Ok"), MessageBoxResult.OK, accent: true);
                AddButton(Strings.Get("Cancel"), MessageBoxResult.Cancel);
                break;
            default:
                AddButton(Strings.Get("Ok"), MessageBoxResult.OK, accent: true);
                break;
        }
    }

    private void AddButton(string text, MessageBoxResult result, bool accent = false)
    {
        var button = new Button
        {
            Content = text,
            MinWidth = 80,
            MinHeight = 40,
            Margin = new Thickness(ButtonPanel.Children.Count > 0 ? 8 : 0, 0, 0, 0)
        };

        if (accent)
        {
            button.Style = (Style)FindResource("AccentButtonStyle");
            button.IsDefault = true;
            button.Loaded += (_, _) => button.Focus();
        }

        button.Click += (_, _) =>
        {
            Result = result;
            Close();
        };

        ButtonPanel.Children.Add(button);
        // Escape chooses the last button, which is always the one that changes nothing.
        foreach (Button other in ButtonPanel.Children)
            other.IsCancel = other == button;
    }
}
