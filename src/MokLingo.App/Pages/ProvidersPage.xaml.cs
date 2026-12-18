using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MokLingo.App.Services;
using MokLingo.Core.Settings;

namespace MokLingo.App.Pages;

public partial class ProvidersPage : SettingsPageBase
{
    private ProviderConfig? _current;

    public ProvidersPage(SettingsSession session) : base(session)
    {
        InitializeComponent();
        Reload();
    }

    public override void Reload()
    {
        Init(() =>
        {
            ProviderList.ItemsSource = null;
            ProviderList.ItemsSource = Session.Settings.Providers;
            var pick = Session.Settings.Providers.FirstOrDefault(p => ReferenceEquals(p, _current))
                       ?? Session.Settings.Providers.FirstOrDefault(p => p.IsDefaultText)
                       ?? Session.Settings.Providers.FirstOrDefault();
            ProviderList.SelectedItem = pick;
            ShowProvider(pick);
        });
    }

    private void ShowProvider(ProviderConfig? p)
    {
        _current = p;
        Init(() =>
        {
            FormPanel.IsEnabled = p is not null;
            if (p is null) return;

            NameBox.Text = p.Name;
            UrlBox.Text = p.BaseUrl;
            ApiKeyBox.Password = Session.Secrets.Get(p.SecretKey);
            KeyStatus.Text = SecretStatusText(p);
            ModelBox.ItemsSource = null;
            ModelBox.Text = p.Model;
            VisionModelBox.ItemsSource = null;
            VisionModelBox.Text = p.VisionModel;
            DefaultTextBox.IsChecked = p.IsDefaultText;
            DefaultVisionBox.IsChecked = p.IsDefaultVision;
            EnabledBox.IsChecked = p.Enabled;
            DeleteButton.Visibility = p.IsPreset ? Visibility.Collapsed : Visibility.Visible;
            TestStatus.Text = "";
            TestStatus.Foreground = Res("TextMuted");
        });
    }

    private string SecretStatusText(ProviderConfig p) =>
        Session.Secrets.Has(p.SecretKey)
            ? "บันทึกคีย์ไว้แล้ว (เข้ารหัสด้วย Windows DPAPI)"
            : "ยังไม่ได้บันทึกคีย์ — เว้นว่างได้ถ้าไม่ต้องใช้ (LM Studio / Ollama)";

    // ---------------------------------------------------------------- list

    private void ProviderList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Loading) return;
        ShowProvider(ProviderList.SelectedItem as ProviderConfig);
    }

    // ---------------------------------------------------------------- basic fields

    private void NameBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (Loading || _current is null) return;
        var text = NameBox.Text;
        if (_current.Name == text) return;
        _current.Name = text;
        Session.MarkDirty();
    }

    private void UrlBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (Loading || _current is null) return;
        var text = UrlBox.Text;
        if (_current.BaseUrl == text) return;
        _current.BaseUrl = text;
        Session.MarkDirty();
    }

    private void ApiKeyBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (Loading || _current is null) return;
        if (Session.Secrets.Set(_current.SecretKey, ApiKeyBox.Password))
        {
            KeyStatus.Text = SecretStatusText(_current);
            Session.MarkDirty();
        }
    }

    private void ClearKey_Click(object sender, RoutedEventArgs e)
    {
        if (_current is null) return;
        Init(() => ApiKeyBox.Password = "");
        if (Session.Secrets.Remove(_current.SecretKey))
        {
            KeyStatus.Text = SecretStatusText(_current);
            Session.MarkDirty();
        }
    }

    // ---------------------------------------------------------------- connection test / model list

    private async void Fetch_Click(object sender, RoutedEventArgs e)
    {
        if (_current is null) return;
        var provider = _current;
        var apiKey = Session.Secrets.Get(provider.SecretKey);

        FetchButton.IsEnabled = false;
        TestStatus.Foreground = Res("TextMuted");
        TestStatus.Text = "กำลังเชื่อมต่อ…";
        try
        {
            var result = await ProviderTester.FetchModelsAsync(provider, apiKey);
            AppLog.Info($"provider test '{provider.Name}' ({provider.BaseUrl}): ok={result.Ok} models={result.Models.Count} msg={result.Message}");
            if (!ReferenceEquals(_current, provider)) return;

            TestStatus.Foreground = Res(result.Ok ? "Good" : "Warn");
            TestStatus.Text = result.Ok ? $"{result.Message} • {result.LatencyMs} ms" : $"ไม่สำเร็จ: {result.Message}";

            if (!result.Ok) return;

            var typedModel = ModelBox.Text ?? "";
            var typedVision = VisionModelBox.Text ?? "";
            Init(() =>
            {
                ModelBox.ItemsSource = result.Models;
                VisionModelBox.ItemsSource = result.Models;
                ModelBox.Text = string.IsNullOrWhiteSpace(typedModel) && result.Models.Count > 0 ? result.Models[0] : typedModel;
                VisionModelBox.Text = typedVision;
            });
            var picked = (ModelBox.Text ?? "").Trim();
            if (string.IsNullOrWhiteSpace(provider.Model) && picked.Length > 0)
            {
                provider.Model = picked;
                Session.MarkDirty();
            }
        }
        finally
        {
            FetchButton.IsEnabled = true;
        }
    }

    private void ModelBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Loading || _current is null) return;
        if (ModelBox.SelectedItem is string s && _current.Model != s)
        {
            _current.Model = s;
            Session.MarkDirty();
        }
    }

    private void ModelBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (Loading || _current is null) return;
        var text = (ModelBox.Text ?? "").Trim();
        if (_current.Model == text) return;
        _current.Model = text;
        Init(() => ModelBox.Text = text);
        Session.MarkDirty();
    }

    private void VisionModelBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Loading || _current is null) return;
        if (VisionModelBox.SelectedItem is string s && _current.VisionModel != s)
        {
            _current.VisionModel = s;
            Session.MarkDirty();
        }
    }

    private void VisionModelBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (Loading || _current is null) return;
        var text = (VisionModelBox.Text ?? "").Trim();
        if (_current.VisionModel == text) return;
        _current.VisionModel = text;
        Init(() => VisionModelBox.Text = text);
        Session.MarkDirty();
    }

    // ---------------------------------------------------------------- flags

    private void DefaultText_Changed(object sender, RoutedEventArgs e)
    {
        if (Loading || _current is null) return;
        var on = DefaultTextBox.IsChecked == true;
        Init(() =>
        {
            foreach (var p in Session.Settings.Providers)
                p.IsDefaultText = on && ReferenceEquals(p, _current);
            DefaultTextBox.IsChecked = _current.IsDefaultText;
        });
        Session.MarkDirty();
    }

    private void DefaultVision_Changed(object sender, RoutedEventArgs e)
    {
        if (Loading || _current is null) return;
        var on = DefaultVisionBox.IsChecked == true;
        Init(() =>
        {
            foreach (var p in Session.Settings.Providers)
                p.IsDefaultVision = on && ReferenceEquals(p, _current);
            DefaultVisionBox.IsChecked = _current.IsDefaultVision;
        });
        Session.MarkDirty();
    }

    private void Enabled_Changed(object sender, RoutedEventArgs e)
    {
        if (Loading || _current is null) return;
        var on = EnabledBox.IsChecked == true;
        if (_current.Enabled == on) return;
        _current.Enabled = on;
        Session.MarkDirty();
    }

    // ---------------------------------------------------------------- add / delete

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        var np = new ProviderConfig
        {
            Id = "custom-" + Guid.NewGuid().ToString("N")[..6],
            Name = "ผู้ให้บริการใหม่",
            BaseUrl = "https://",
            Model = "",
        };
        Session.Settings.Providers.Add(np);
        Init(() => ProviderList.SelectedItem = np);
        ShowProvider(np);
        Session.MarkDirty();
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_current is null || _current.IsPreset) return;
        var p = _current;
        Session.Secrets.Remove(p.SecretKey);
        Session.Settings.Providers.Remove(p);
        _current = null;
        Session.MarkDirty();
        Reload();
    }
}
