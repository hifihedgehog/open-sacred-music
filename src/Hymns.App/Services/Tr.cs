using Hymns.Core.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Hymns.App;

/// <summary>Words in XAML, in the app's language: l:Tr.Text="English words" sets Text to their translation.
/// Works in flyouts, dialogs and templates too, since it's set as the element is made.</summary>
public static class Tr
{
    static DependencyProperty Make(string name, Action<DependencyObject, string> apply) =>
        DependencyProperty.RegisterAttached(name, typeof(string), typeof(Tr),
            new PropertyMetadata(null, (d, e) => { if (e.NewValue is string s) apply(d, L.T(s)); }));

    static void Set(DependencyObject d, string property, object value) => d.GetType().GetProperty(property)?.SetValue(d, value);

    public static readonly DependencyProperty TextProperty = Make("Text", (d, s) =>
    {
        switch (d)
        {
            case TextBlock t: t.Text = s; break;
            case MenuFlyoutItem m: m.Text = s; break;
            case MenuFlyoutSubItem m: m.Text = s; break;
            case Microsoft.UI.Xaml.Documents.Run r: r.Text = s; break;
            default: Set(d, "Text", s); break;
        }
    });
    public static readonly DependencyProperty ContentProperty = Make("Content", (d, s) =>
    {
        if (d is ContentControl c) c.Content = s; else Set(d, "Content", s);
    });
    public static readonly DependencyProperty HeaderProperty = Make("Header", (d, s) => Set(d, "Header", s));
    public static readonly DependencyProperty PlaceholderTextProperty = Make("PlaceholderText", (d, s) => Set(d, "PlaceholderText", s));
    public static readonly DependencyProperty TitleProperty = Make("Title", (d, s) => Set(d, "Title", s));
    public static readonly DependencyProperty LabelProperty = Make("Label", (d, s) => Set(d, "Label", s));
    public static readonly DependencyProperty OnContentProperty = Make("OnContent", (d, s) => Set(d, "OnContent", s));
    public static readonly DependencyProperty OffContentProperty = Make("OffContent", (d, s) => Set(d, "OffContent", s));
    public static readonly DependencyProperty ToolTipProperty = Make("ToolTip", (d, s) => ToolTipService.SetToolTip(d, s));
    public static readonly DependencyProperty NameProperty = Make("Name", (d, s) => AutomationProperties.SetName(d, s));

    public static string GetText(DependencyObject d) => (string)d.GetValue(TextProperty);
    public static void SetText(DependencyObject d, string v) => d.SetValue(TextProperty, v);
    public static string GetContent(DependencyObject d) => (string)d.GetValue(ContentProperty);
    public static void SetContent(DependencyObject d, string v) => d.SetValue(ContentProperty, v);
    public static string GetHeader(DependencyObject d) => (string)d.GetValue(HeaderProperty);
    public static void SetHeader(DependencyObject d, string v) => d.SetValue(HeaderProperty, v);
    public static string GetPlaceholderText(DependencyObject d) => (string)d.GetValue(PlaceholderTextProperty);
    public static void SetPlaceholderText(DependencyObject d, string v) => d.SetValue(PlaceholderTextProperty, v);
    public static string GetTitle(DependencyObject d) => (string)d.GetValue(TitleProperty);
    public static void SetTitle(DependencyObject d, string v) => d.SetValue(TitleProperty, v);
    public static string GetLabel(DependencyObject d) => (string)d.GetValue(LabelProperty);
    public static void SetLabel(DependencyObject d, string v) => d.SetValue(LabelProperty, v);
    public static string GetOnContent(DependencyObject d) => (string)d.GetValue(OnContentProperty);
    public static void SetOnContent(DependencyObject d, string v) => d.SetValue(OnContentProperty, v);
    public static string GetOffContent(DependencyObject d) => (string)d.GetValue(OffContentProperty);
    public static void SetOffContent(DependencyObject d, string v) => d.SetValue(OffContentProperty, v);
    public static string GetToolTip(DependencyObject d) => (string)d.GetValue(ToolTipProperty);
    public static void SetToolTip(DependencyObject d, string v) => d.SetValue(ToolTipProperty, v);
    public static string GetName(DependencyObject d) => (string)d.GetValue(NameProperty);
    public static void SetName(DependencyObject d, string v) => d.SetValue(NameProperty, v);
}
