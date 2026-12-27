using System.IO;
using System.Text.Json;
using Kor.Core;

namespace Kor.Tests;

public sealed class SettingsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("kor-test-").FullName;
    private string Main => Path.Combine(_dir, "settings.json");
    private string Backup => Path.Combine(_dir, "yedek.json");
    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void Save_and_load_round_trip()
    {
        var a = SettingsStore.Load(Main);
        Assert.True(a.IsFirstRun);
        a.Settings.CpuWarn = 77;
        a.Settings.SetFanCurve("Oyun", "/fan", new FanCurveSettings { Mode = FanMode.Fixed, FixedPercent = 42 });
        a.SaveNow();

        var b = SettingsStore.Load(Main);
        Assert.False(b.IsFirstRun);
        Assert.Equal(77, b.Settings.CpuWarn);
        Assert.Equal(42, b.Settings.Profile("Oyun").Curves["/fan"].FixedPercent);
        Assert.Equal(a.Settings.RemoteToken, b.Settings.RemoteToken);
    }

    [Fact]
    public void Corrupt_file_is_kept_aside_instead_of_being_lost()
    {
        File.WriteAllText(Main, "{ \"CpuWarn\": 70, ");
        var s = SettingsStore.Load(Main);
        s.SaveNow();
        Assert.Equal("{ \"CpuWarn\": 70, ", File.ReadAllText(Main + ".bozuk"));
        Assert.Equal(85, SettingsStore.Load(Main).Settings.CpuWarn);
    }

    [Fact]
    public void Legacy_single_widget_settings_are_migrated()
    {
        File.WriteAllText(Main, """{"WidgetLeft":12,"WidgetMode":"List","ShowFans":false,"FanCurves":{"/fan":{"Mode":"Curve"}}}""");
        var s = SettingsStore.Load(Main).Settings;
        var w = Assert.Single(s.Widgets);
        Assert.Equal(12, w.Left);
        Assert.Equal(WidgetMode.List, w.Mode);
        Assert.False(w.ShowFans);
        Assert.Equal(FanMode.Curve, s.Profile("Normal").Curves["/fan"].Mode);
    }

    [Fact]
    public void Invalid_entries_are_cleaned()
    {
        File.WriteAllText(Main, """
            {"Widgets":[null,{},{},{},{},{}],"AlertRules":[null,{"SensorId":""}],
             "FanProfiles":[null,{"Name":"Normal","Curves":{"a":null,"b":{"Mode":"Curve","Points":null,"FixedPercent":900}}}]}
            """);
        var s = SettingsStore.Load(Main).Settings;
        Assert.Equal(AppSettings.MaxWidgets, s.Widgets.Count);
        Assert.Empty(s.AlertRules);
        var curve = Assert.Single(s.Profile("Normal").Curves);
        Assert.Equal("b", curve.Key);
        Assert.Equal(100, curve.Value.FixedPercent);
        Assert.Equal(5, curve.Value.Points.Count);
    }

    [Fact]
    public void Backup_omits_token_and_restore_keeps_the_current_one()
    {
        var a = SettingsStore.Load(Main);
        a.Settings.GpuWarn = 66;
        a.Export(Backup);
        Assert.DoesNotContain(a.Settings.RemoteToken, File.ReadAllText(Backup));

        a.Settings.GpuWarn = 90;
        a.Import(Backup);
        a.SaveNow(); // kapanıştaki kayıt yedeği ezmemeli

        var b = SettingsStore.Load(Main).Settings;
        Assert.Equal(66, b.GpuWarn);
        Assert.Equal(a.Settings.RemoteToken, b.RemoteToken);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("merhaba")]
    [InlineData("{\"Widgets\":\"x\"}")]
    public void Import_rejects_foreign_files_and_keeps_settings(string content)
    {
        var a = SettingsStore.Load(Main);
        a.Settings.GpuWarn = 71;
        a.SaveNow();
        File.WriteAllText(Backup, content);
        var ex = Record.Exception(() => a.Import(Backup));
        Assert.True(ex is JsonException or InvalidDataException, ex?.ToString());
        Assert.Equal(71, SettingsStore.Load(Main).Settings.GpuWarn);
    }
}
