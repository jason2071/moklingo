using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using MokLingo.App.Services;
using MokLingo.Core;

namespace MokLingo.App.Pages;

public partial class AboutPage : SettingsPageBase
{
    public AboutPage(SettingsSession session) : base(session)
    {
        InitializeComponent();
        Reload();
    }

    public override void Reload()
    {
        base.Reload();
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.0.0";
        Init(() =>
        {
            PathsText.Text =
                $"โฟลเดอร์ข้อมูล   : {AppPaths.DataDir}\n" +
                $"การตั้งค่า          : {AppPaths.SettingsFile}\n" +
                $"คีย์ API (DPAPI)  : {AppPaths.SecretsFile}\n" +
                $"Log                 : {AppPaths.LogsDir}\n" +
                $"Cache (ภายหลัง)   : {AppPaths.CacheFile}";
            KeysText.Text = Session.Secrets.Count == 0
                ? "ยังไม่มีคีย์ที่บันทึกไว้"
                : $"มีคีย์ที่บันทึกไว้ {Session.Secrets.Count} รายการ (เข้ารหัสด้วย DPAPI)";
            AboutText.Text =
                $"เวอร์ชัน {version} — P1: หน้าตั้งค่าและจัดการ · {RuntimeInformation.FrameworkDescription} · {RuntimeInformation.OSDescription}\n" +
                "เอนจินแปล / overlay / capture จะตามมาใน M2–M5 ตามแผน (ดู docs/DECISIONS.md และ spike/RESULTS.md)";
        });
    }

    private void OpenDataFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataDir);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppPaths.DataDir}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Error("open data folder failed", ex);
            MessageBox.Show("เปิดโฟลเดอร์ไม่สำเร็จ: " + ex.Message, "MokLingo", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ClearKeys_Click(object sender, RoutedEventArgs e)
    {
        if (Session.Secrets.Count == 0) return;
        var r = MessageBox.Show("ลบคีย์ API ทั้งหมดที่บันทึกไว้ในเครื่องนี้?", "MokLingo", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (r != MessageBoxResult.Yes) return;
        Session.Secrets.Clear();
        Session.MarkDirty();
        Reload();
    }

    private void ResetAll_Click(object sender, RoutedEventArgs e)
    {
        var r = MessageBox.Show(
            "คืนค่าการตั้งค่าทั้งหมดเป็นค่าเริ่มต้น?\n(ผู้ให้บริการที่เพิ่มเอง, glossary, คีย์ API และการปรับแต่งทั้งหมดจะหายไป — ยังไม่ถูกบันทึกจนกว่าจะกด \"บันทึก\")",
            "MokLingo", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (r != MessageBoxResult.Yes) return;
        Session.ResetAll();
    }
}
