using Microsoft.UI.Xaml.Automation;

namespace DrivePrep;

/// <summary>Small helpers shared by the cells.</summary>
static class Look
{
    public static Style Named(string key) => (Style)Application.Current.Resources[key];

    public static void Tone(this TextBlock text, Tone tone) => text.Style = Named("Text" + tone);
    public static void Tone(this ContentControl icon, Tone tone) => icon.Style = Named("Icon" + tone);

    public static void Show(this UIElement element, bool on) => element.Visibility = on ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Sets the words, and hides the element when there are none.</summary>
    public static void Say(this TextBlock text, string? words)
    {
        text.Text = words ?? "";
        text.Show(text.Text.Length > 0);
    }

    public static void Hint(this DependencyObject element, string? words) =>
        ToolTipService.SetToolTip(element, string.IsNullOrEmpty(words) ? null : words);

    /// <summary>For Narrator.</summary>
    public static void Spoken(this DependencyObject element, string words) => AutomationProperties.SetName(element, words);
}
