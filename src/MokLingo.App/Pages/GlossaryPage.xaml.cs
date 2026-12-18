using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using MokLingo.App.Services;
using MokLingo.Core.Settings;

namespace MokLingo.App.Pages;

public partial class GlossaryPage : SettingsPageBase
{
    private const string AllFilter = "__all__";
    private readonly ObservableCollection<GlossaryEntry> _view = new();

    public GlossaryPage(SettingsSession session) : base(session)
    {
        InitializeComponent();
        EntriesList.ItemsSource = _view;
        Reload();
    }

    public override void Reload()
    {
        base.Reload();
        RebuildFilter(keepSelection: true);
    }

    private string CurrentFilter => (FilterBox.SelectedItem as ComboBoxItem)?.Tag as string ?? AllFilter;

    private void RebuildFilter(bool keepSelection)
    {
        var previous = keepSelection ? CurrentFilter : AllFilter;
        var keys = Session.Settings.Glossary
            .Select(g => g.GameKey)
            .Where(k => !string.IsNullOrWhiteSpace(k) && k != AppSettings.AllGamesKey)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
            .ToList();

        Init(() =>
        {
            FilterBox.Items.Clear();
            FilterBox.Items.Add(new ComboBoxItem { Content = "ทั้งหมด", Tag = AllFilter });
            FilterBox.Items.Add(new ComboBoxItem { Content = "* (ทุกเกม)", Tag = AppSettings.AllGamesKey });
            foreach (var k in keys) FilterBox.Items.Add(new ComboBoxItem { Content = k, Tag = k });
            FilterBox.SelectedItem = FilterBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string?)i.Tag == previous) ?? FilterBox.Items[0];
        });
        RebuildView();
    }

    private void RebuildView()
    {
        var filter = CurrentFilter;
        var items = Session.Settings.Glossary.Where(g => filter == AllFilter || g.GameKey == filter).ToList();
        var total = Session.Settings.Glossary.Count;
        Init(() =>
        {
            _view.Clear();
            foreach (var g in items) _view.Add(g);
            CountText.Text = filter == AllFilter ? $"ทั้งหมด {total} รายการ" : $"แสดง {items.Count} จากทั้งหมด {total} รายการ";
        });
    }

    private void FilterBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Loading) return;
        RebuildView();
    }

    private void Row_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (Loading) return;
        Session.MarkDirty();
    }

    private void Row_Changed(object sender, RoutedEventArgs e)
    {
        if (Loading) return;
        Session.MarkDirty();
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        var filter = CurrentFilter;
        var game = filter == AllFilter ? AppSettings.AllGamesKey : filter;
        var entry = new GlossaryEntry { GameKey = game, Source = "", Target = "", Enabled = true };
        Session.Settings.Glossary.Add(entry);
        Session.MarkDirty();
        RebuildFilter(keepSelection: true);
    }

    private void DeleteEntry_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: GlossaryEntry entry }) return;
        Session.Settings.Glossary.Remove(entry);
        Session.MarkDirty();
        RebuildFilter(keepSelection: true);
    }

    // ---------------------------------------------------------------- CSV

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Title = "ส่งออก Glossary เป็น CSV",
            Filter = "CSV (*.csv)|*.csv",
            FileName = "moklingo-glossary.csv",
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine("GameKey,Source,Target,Note,Enabled");
            foreach (var g in Session.Settings.Glossary)
            {
                sb.Append(Csv(g.GameKey)).Append(',')
                  .Append(Csv(g.Source)).Append(',')
                  .Append(Csv(g.Target)).Append(',')
                  .Append(Csv(g.Note)).Append(',')
                  .AppendLine(g.Enabled ? "true" : "false");
            }
            File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(true)); // BOM so Excel reads Thai correctly
            AppLog.Info($"glossary exported: {Session.Settings.Glossary.Count} rows -> {dlg.FileName}");
            MessageBox.Show($"ส่งออกแล้ว {Session.Settings.Glossary.Count} รายการ", "Glossary", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show("ส่งออกไม่สำเร็จ: " + ex.Message, "Glossary", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "นำเข้า Glossary จาก CSV",
            Filter = "CSV (*.csv)|*.csv|ทุกไฟล์ (*.*)|*.*",
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var csvText = File.ReadAllText(dlg.FileName, Encoding.UTF8);
            if (csvText.Length > 0 && csvText[0] == '\uFEFF') csvText = csvText[1..];
            var records = ParseCsv(csvText);
            int added = 0, updatedOrSkipped = 0;
            for (int i = 0; i < records.Count; i++)
            {
                var cells = records[i];
                if (cells.Count < 2) continue;
                if (i == 0 && cells[0].Trim().Equals("GameKey", StringComparison.OrdinalIgnoreCase)) continue;

                var game = string.IsNullOrWhiteSpace(cells[0]) ? AppSettings.AllGamesKey : cells[0].Trim();
                var source = cells[1].Trim();
                var target = cells.Count > 2 ? cells[2].Trim() : "";
                var note = cells.Count > 3 ? cells[3].Trim() : "";
                var enabled = cells.Count <= 4 || !cells[4].Trim().Equals("false", StringComparison.OrdinalIgnoreCase);
                if (source.Length == 0 && target.Length == 0) continue;

                var existing = Session.Settings.Glossary.FirstOrDefault(g =>
                    g.GameKey.Equals(game, StringComparison.OrdinalIgnoreCase) &&
                    g.Source.Equals(source, StringComparison.OrdinalIgnoreCase));
                if (existing is not null)
                {
                    existing.Target = target;
                    existing.Note = note;
                    existing.Enabled = enabled;
                    updatedOrSkipped++;
                    continue;
                }
                Session.Settings.Glossary.Add(new GlossaryEntry { GameKey = game, Source = source, Target = target, Note = note, Enabled = enabled });
                added++;
            }

            if (added > 0 || updatedOrSkipped > 0) Session.MarkDirty();
            RebuildFilter(keepSelection: true);
            AppLog.Info($"glossary imported: added={added} existing={updatedOrSkipped} from {dlg.FileName}");
            MessageBox.Show(
                $"นำเข้าแล้ว {added} รายการ" + (updatedOrSkipped > 0 ? $" (อัปเดต/ข้ามรายการที่มีอยู่แล้ว {updatedOrSkipped} รายการ)" : ""),
                "Glossary", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show("นำเข้าไม่สำเร็จ: " + ex.Message, "Glossary", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static string Csv(string? s) => "\"" + (s ?? "").Replace("\"", "\"\"") + "\"";

    /// <summary>RFC-4180-style parser: supports quoted commas, escaped quotes and newlines inside quoted fields.</summary>
    private static List<List<string>> ParseCsv(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        bool inQuotes = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                    else inQuotes = false;
                }
                else field.Append(c);
            }
            else if (c == '"') inQuotes = true;
            else if (c == ',') { row.Add(field.ToString()); field.Clear(); }
            else if (c == '\r' || c == '\n')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(field.ToString());
                field.Clear();
                if (row.Count > 1 || row[0].Length > 0) rows.Add(row);
                row = new List<string>();
            }
            else field.Append(c);
        }
        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            if (row.Count > 1 || row[0].Length > 0) rows.Add(row);
        }
        return rows;
    }
}
