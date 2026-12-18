using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MokLingo.App.Services;
using MokLingo.Core.Settings;

namespace MokLingo.App.Pages;

public partial class ProvidersPage : SettingsPageBase
{
    private readonly Dictionary<string, List<ModelInfo>> _catalog = new(StringComparer.OrdinalIgnoreCase);
    private ProviderConfig? _current;
    private List<ModelInfo> _models = new();
    private bool _pickerOpen;
    private bool _pickerForVision;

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
        _models = p is not null && _catalog.TryGetValue(p.Id, out var cached) ? cached : new List<ModelInfo>();
        Init(() =>
        {
            FormPanel.IsEnabled = p is not null;
            ClosePickerCore();
            UpdateModelButtons();
            if (p is null) return;

            NameBox.Text = p.Name;
            UrlBox.Text = p.BaseUrl;
            ApiKeyBox.Password = Session.Secrets.Get(p.SecretKey);
            KeyStatus.Text = SecretStatusText(p);
            ModelBox.Text = p.Model;
            VisionModelBox.Text = p.VisionModel;
            DefaultTextBox.IsChecked = p.IsDefaultText;
            DefaultVisionBox.IsChecked = p.IsDefaultVision;
            EnabledBox.IsChecked = p.Enabled;
            DeleteButton.Visibility = p.IsPreset ? Visibility.Collapsed : Visibility.Visible;
            TestStatus.Text = "";
            TestStatus.Foreground = Res("TextMuted");
            ModelInfoText.Text = "";
            SearchHint.Visibility = Visibility.Visible;
        });
        UpdateModelInfoText();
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

            _models = result.Models.ToList();
            _catalog[provider.Id] = _models;
            Init(UpdateModelButtons);

            if (_models.Count == 1 && string.IsNullOrWhiteSpace(provider.Model))
            {
                // Single text model (LM Studio): pick it automatically.
                provider.Model = _models[0].Id;
                Init(() => ModelBox.Text = provider.Model);
                Session.MarkDirty();
            }
            else if (_models.Count > 1 && string.IsNullOrWhiteSpace(provider.Model))
            {
                // Many models (OpenRouter: 400+): open the sorted, searchable list right away.
                OpenPicker(forVision: false);
            }
            UpdateModelInfoText();
        }
        finally
        {
            FetchButton.IsEnabled = true;
        }
    }

    private void ModelBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (Loading || _current is null) return;
        var text = (ModelBox.Text ?? "").Trim();
        if (_current.Model == text) return;
        _current.Model = text;
        Init(() => ModelBox.Text = text);
        UpdateModelInfoText();
        Session.MarkDirty();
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

    private void UpdateModelInfoText()
    {
        var p = _current;
        if (p is null || _models.Count == 0 || string.IsNullOrWhiteSpace(p.Model))
        {
            ModelInfoText.Text = "";
            return;
        }
        var info = _models.FirstOrDefault(m => string.Equals(m.Id, p.Model, StringComparison.OrdinalIgnoreCase));
        ModelInfoText.Text = info is null
            ? "id นี้ไม่อยู่ในรายการที่ดึงมา (พิมพ์เองได้)"
            : string.IsNullOrEmpty(info.ContextText) ? info.DisplayName : $"{info.DisplayName} · {info.ContextText}";
    }

    // ---------------------------------------------------------------- searchable model picker

    private void UpdateModelButtons()
    {
        bool has = _models.Count > 0;
        ModelPickButton.IsEnabled = has;
        VisionPickButton.IsEnabled = has;
        var label = has ? $"เลือกจากรายการ ({_models.Count:N0})" : "เลือกจากรายการ";
        ModelPickButton.Content = label;
        VisionPickButton.Content = label;
    }

    private void ClosePickerCore()
    {
        _pickerOpen = false;
        PickerPanel.Visibility = Visibility.Collapsed;
        PickerList.ItemsSource = null;
        if (SearchBox.Text.Length > 0) SearchBox.Text = "";
        SearchHint.Visibility = Visibility.Visible;
    }

    private void OpenPicker(bool forVision)
    {
        if (_current is null || _models.Count == 0) return;
        _pickerForVision = forVision;
        _pickerOpen = true;
        PickerTitle.Text = forVision ? "เลือกโมเดลสำหรับ Vision" : "เลือกโมเดลสำหรับแปลข้อความ";
        var preselect = forVision ? _current.VisionModel : _current.Model;

        Init(() =>
        {
            PickerPanel.Visibility = Visibility.Visible;
            if (SearchBox.Text.Length > 0) SearchBox.Text = "";
            RefreshPickerList(preselect);
        });

        Dispatcher.BeginInvoke(new Action(() =>
        {
            SearchBox.Focus();
            Keyboard.Focus(SearchBox);
            SearchHint.Visibility = Visibility.Collapsed;
            // Focusing the search box makes the ScrollViewer scroll minimally (list ends up below the fold),
            // so scroll once more after layout settles: the whole picker (search box + list) is visible.
            Dispatcher.BeginInvoke(new Action(() => PickerPanel.BringIntoView()), DispatcherPriority.ApplicationIdle);
        }), DispatcherPriority.Input);
    }

    private void RefreshPickerList(string? preselectId)
    {
        if (_models.Count == 0)
        {
            PickerList.ItemsSource = null;
            PickerCountText.Text = "";
            return;
        }

        var filtered = ModelCatalog.Filter(_models, SearchBox.Text);
        PickerList.ItemsSource = filtered;
        PickerCountText.Text = filtered.Count == _models.Count
            ? $"ทั้งหมด {_models.Count:N0} โมเดล · เรียงตามชื่อ (พิมพ์เพื่อกรอง)"
            : $"พบ {filtered.Count:N0} จาก {_models.Count:N0} โมเดล · เรียงตามชื่อ";

        if (!string.IsNullOrWhiteSpace(preselectId))
        {
            var cur = filtered.FirstOrDefault(m => string.Equals(m.Id, preselectId, StringComparison.OrdinalIgnoreCase));
            if (cur is not null)
            {
                PickerList.SelectedItem = cur;
                PickerList.ScrollIntoView(cur);
            }
        }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (Loading || !_pickerOpen) return;
        Init(() => RefreshPickerList(null));
        SearchHint.Visibility = SearchBox.Text.Length == 0 && !SearchBox.IsKeyboardFocused ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SearchBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        SearchHint.Visibility = Visibility.Collapsed;
    }

    private void SearchBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void PickerList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Loading || !_pickerOpen || _current is null) return;
        if (PickerList.SelectedItem is not ModelInfo m) return;

        var provider = _current;
        if (_pickerForVision)
        {
            if (provider.VisionModel != m.Id)
            {
                provider.VisionModel = m.Id;
                Session.MarkDirty();
            }
            Init(() =>
            {
                VisionModelBox.Text = m.Id;
                ClosePickerCore();
            });
        }
        else
        {
            if (provider.Model != m.Id)
            {
                provider.Model = m.Id;
                Session.MarkDirty();
            }
            Init(() =>
            {
                ModelBox.Text = m.Id;
                ClosePickerCore();
            });
        }
        UpdateModelInfoText();
    }

    private void ModelPick_Click(object sender, RoutedEventArgs e) => OpenPicker(forVision: false);

    private void VisionPick_Click(object sender, RoutedEventArgs e) => OpenPicker(forVision: true);

    private void PickerClose_Click(object sender, RoutedEventArgs e) => Init(ClosePickerCore);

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
        _catalog.Remove(p.Id);
        Session.Settings.Providers.Remove(p);
        _current = null;
        Session.MarkDirty();
        Reload();
    }
}
