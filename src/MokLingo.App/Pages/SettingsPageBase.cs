using System.Globalization;
using System.Windows.Controls;
using System.Windows.Input;
using MokLingo.App.Services;

namespace MokLingo.App.Pages;

/// <summary>Base for the settings pages: holds the session, guards reloads, and binds numeric text boxes.</summary>
public abstract class SettingsPageBase : System.Windows.Controls.UserControl
{
    private readonly List<Action> _numberRefreshers = new();
    private int _initDepth;

    protected SettingsSession Session { get; }

    /// <summary>True while controls are being populated from settings (event handlers must not write back / mark dirty).</summary>
    protected bool Loading => _initDepth > 0;

    /// <summary>Parameterless ctor for the XAML designer / generated code (XAML root is pages:SettingsPageBase).</summary>
    protected SettingsPageBase()
    {
        Session = null!;
    }

    protected SettingsPageBase(SettingsSession session)
    {
        Session = session;
    }

    protected void Init(Action action)
    {
        _initDepth++;
        try { action(); }
        finally { _initDepth--; }
    }

    /// <summary>Two-way numeric TextBox: clamps to [min, max], rewrites the normalized text, marks dirty on change.</summary>
    protected void BindNumber(TextBox tb, double min, double max, Func<double> get, Action<double> set, string format = "0.##")
    {
        void Refresh() => tb.Text = get().ToString(format, CultureInfo.InvariantCulture);
        _numberRefreshers.Add(Refresh);
        Refresh();

        tb.LostFocus += (_, _) => Commit();
        tb.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Commit();
                tb.SelectAll();
            }
        };

        void Commit()
        {
            if (Loading) return;
            if (double.TryParse(tb.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
            {
                v = Math.Clamp(v, min, max);
                if (Math.Abs(v - get()) > 1e-9)
                {
                    set(v);
                    Session.MarkDirty();
                }
            }
            Refresh();
        }
    }

    /// <summary>Re-populates every numeric field from settings (used after reset/discard).</summary>
    public virtual void Reload()
    {
        Init(() =>
        {
            foreach (var refresh in _numberRefreshers) refresh();
        });
    }

    protected System.Windows.Media.Brush Res(string key) => (System.Windows.Media.Brush)FindResource(key);
}
