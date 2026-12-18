using System.Windows;
using System.Windows.Controls;
using MokLingo.App.Services;

namespace MokLingo.App.Pages;

public partial class GeneralPage : SettingsPageBase
{
    public GeneralPage(SettingsSession session) : base(session)
    {
        InitializeComponent();
        Reload();
    }

    public override void Reload()
    {
        base.Reload();
        Init(() =>
        {
            var g = Session.Settings.General;
            SelectByTag(SourceBox, g.SourceLanguage);
            SelectByTag(TargetBox, g.TargetLanguage);
            StartWithWindowsBox.IsChecked = g.StartWithWindows;
            StartMinimizedBox.IsChecked = g.StartMinimizedToTray;
            HideWhenNotForegroundBox.IsChecked = g.HideOverlayWhenNotForeground;
        });
    }

    private static void SelectByTag(ComboBox box, string? tag)
    {
        var items = box.Items.OfType<ComboBoxItem>().ToList();
        box.SelectedItem = items.FirstOrDefault(i => (string?)i.Tag == tag) ?? items.FirstOrDefault();
    }

    private static string SelectedTag(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag as string ?? "";

    private void SourceBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Loading || SourceBox.SelectedItem is null) return;
        var g = Session.Settings.General;
        var tag = SelectedTag(SourceBox);
        if (g.SourceLanguage == tag) return;
        g.SourceLanguage = tag;
        Session.MarkDirty();
    }

    private void TargetBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Loading || TargetBox.SelectedItem is null) return;
        var g = Session.Settings.General;
        var tag = SelectedTag(TargetBox);
        if (g.TargetLanguage == tag) return;
        g.TargetLanguage = tag;
        Session.MarkDirty();
    }

    private void Check_Changed(object sender, RoutedEventArgs e)
    {
        if (Loading) return;
        var g = Session.Settings.General;
        g.StartWithWindows = StartWithWindowsBox.IsChecked == true;
        g.StartMinimizedToTray = StartMinimizedBox.IsChecked == true;
        g.HideOverlayWhenNotForeground = HideWhenNotForegroundBox.IsChecked == true;
        Session.MarkDirty();
    }
}
