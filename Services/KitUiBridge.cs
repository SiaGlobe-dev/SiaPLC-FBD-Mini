/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-FBD-Mini (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using SiaGlobe.UI.Kit;
using SiaGlobe.UI.Kit.Composition;
using SiaGlobe.UI.Kit.Contracts;

namespace SiaPLC.FbdMini.Services;

/// <summary>Словари штатной оболочки SiaGlobe.UI.Kit. Прикладные подписи приложения остаются в своих Loc.</summary>
public sealed class KitText
{
    public static KitText Instance { get; } = new();
    private readonly Dictionary<string, Dictionary<string, string>> _tables = new(StringComparer.OrdinalIgnoreCase);
    private string _language = "ru";

    public void Initialize(string directory)
    {
        _tables.Clear();
        foreach (string code in new[] { "ru", "en", "zh" })
        {
            string path = Path.Combine(directory, code + ".json");
            // Прикладные подписи панели лежат отдельно в lang/<язык>.json и дополняют словарь Kit.
            string appPath = Path.Combine(Directory.GetParent(directory)?.FullName ?? directory, "lang", code + ".json");
            if (!File.Exists(path) && !File.Exists(appPath)) continue;
            try
            {
                var table = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (string file in new[] { path, appPath })
                {
                    if (!File.Exists(file)) continue;
                    using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(file));
                    if (doc.RootElement.TryGetProperty("strings", out JsonElement block))
                        foreach (JsonProperty item in block.EnumerateObject())
                            table[item.Name] = item.Value.GetString() ?? item.Name;
                }
                _tables[code] = table;
            }
            catch (Exception error) { Log.Write("Kit-словарь " + code + ": " + error.Message); }
        }
    }

    public void SetLanguage(string code)
    {
        string normalized = (code ?? "").Trim().ToLowerInvariant();
        if (_tables.ContainsKey(normalized)) _language = normalized;
    }

    public string Get(string key)
    {
        if (_tables.TryGetValue(_language, out var table) && table.TryGetValue(key, out string? value)) return value;
        if (_tables.TryGetValue("ru", out var ru) && ru.TryGetValue(key, out string? fallback)) return fallback;
        return key;
    }
}

/// <summary>Прикладные метаданные для ядра: только имя сборки, версия и словарь оболочки.</summary>
public sealed class KitProgramHost : ISiaProgramHost
{
    private readonly string _appId;
    public KitProgramHost(string appId, string version, string mode)
    {
        _appId = appId;
        Version = version;
        BuildMode = mode;
    }
    public string ApplicationId => _appId;
    public string Version { get; }
    public string BuildMode { get; }
    public string BuildTime
    {
        get
        {
            try
            {
                string path = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, _appId + ".exe");
                return File.GetLastWriteTime(path).ToString("dd.MM.yyyy HH:mm");
            }
            catch { return "—"; }
        }
    }
    public string BookNumber => "—";
    public string GetText(string key) => KitText.Instance.Get(key);
    public string FormatText(string key, params object[] args)
    {
        string format = GetText(key);
        try { return string.Format(System.Globalization.CultureInfo.InvariantCulture, format, args); }
        catch (FormatException) { return format; }
    }
    public void SetLanguage(string language) => KitText.Instance.SetLanguage(language);
    public string PipeName => @"\\.\pipe\sia." + _appId.ToLowerInvariant() + ".kit";
    public int CommandCount => 0;
    public event Action<int>? CommandCountChanged { add { } remove { } }
    public string? ExecuteCommand(string command) => KitUi.ExecuteCommand(command);
    public void WriteLog(string message) => Log.Write("Kit: " + message);
}

/// <summary>
/// Мост SiaPLC-FBD-Mini / SiaPLC-HMI-Mini к SiaGlobe.UI.Kit. Ядро хранит тему, язык,
/// шрифт, масштаб и поведение окна в ui-kit.json; прикладной WebView-холст получает
/// ту же тему и те же размеры, чтобы старые экраны и штатные окна не расходились.
/// </summary>
public static class KitUi
{
    public static SiaUiRuntime? Runtime { get; private set; }
    public static bool Ready => Runtime is not null;
    /// <summary>Прикладные действия шапки: окно-владелец назначает обработчик своих команд.</summary>
    public static Func<string, string?>? CommandHandler { get; set; }
    public static string? ExecuteCommand(string command) => CommandHandler?.Invoke(command);
    private static bool _syncing;

    public static void Initialize(string appId, string version, string mode)
    {
        string dir = AppContext.BaseDirectory;
        // Режим — из компилятора, а не из ProductVersion: SiaPublish дописывает
        // туда commit hash, и в подписи ядра он выглядел бы как режим сборки.
#if DEBUG
        mode = "debug";
#else
        mode = "release";
#endif
        KitText.Instance.Initialize(Path.Combine(dir, "lang-kit"));
        var descriptor = SiaManifestLoader.LoadFile(Path.Combine(dir, "ui.manifest.json"));
        var runtime = SiaUiBootstrap.Use(descriptor, new KitProgramHost(appId, version, mode),
            Path.Combine(dir, "ui-kit.json"), Path.Combine(dir, "ui.json"));
        Runtime = runtime;
        MigrateLegacyOptions(runtime);
        runtime.Changed += OnKitChanged;
        UiSettingsStore.Changed += OnLegacyChanged;
        runtime.ApplyToApplication();
        ThemeManager.Apply(runtime.State.ThemeId, persist: false);
    }

    // FBD не скрывает чувствительные данные: глаза приватности и опции showSensitive нет.
    // Старую опцию из ui-kit.json убираем, а четыре прикладных параметра переносим из ui.json.
    private static void MigrateLegacyOptions(SiaUiRuntime runtime)
    {
        _syncing = true;
        try
        {
            UiSettings ui = UiSettingsStore.Current;
            if (runtime.State.Options.ContainsKey("showSensitive"))
            {
                runtime.Store.Update(s => s.Options.Remove("showSensitive"));
            }
            SeedOption(runtime, "useLocalAtlas", JsonValue.Create(ui.UseLocalAtlas));
            SeedOption(runtime, "noticeSeconds", JsonValue.Create((double)ui.NoticeSeconds));
            SeedOption(runtime, "fitExtraZoomPercent", JsonValue.Create((double)ui.FitExtraZoomPercent));
            SeedOption(runtime, "wireHitTolerance", JsonValue.Create((double)ui.WireHitTolerance));
        }
        finally { _syncing = false; }
    }

    private static void SeedOption(SiaUiRuntime runtime, string id, JsonNode value)
    {
        if (runtime.State.Options.ContainsKey(id)) return;
        runtime.Store.Update(s => s.Options[id] = value.DeepClone());
    }

    private static bool OptionBool(SiaUiRuntime runtime, string id, bool fallback)
    {
        JsonNode? node = runtime.GetOptionValue(id);
        return node is JsonValue value && value.TryGetValue<bool>(out bool result) ? result : fallback;
    }

    private static int OptionInt(SiaUiRuntime runtime, string id, int fallback)
    {
        JsonNode? node = runtime.GetOptionValue(id);
        if (node is JsonValue value && value.TryGetValue<double>(out double number) && double.IsFinite(number))
        {
            return (int)Math.Round(number);
        }
        return fallback;
    }

    private static void OnKitChanged()
    {
        if (_syncing || Runtime is null) return;
        _syncing = true;
        try
        {
            ThemeManager.Apply(Runtime.State.ThemeId, persist: false);
            UiSettings ui = UiSettingsStore.Current;
            bool useLocalAtlas = OptionBool(Runtime, "useLocalAtlas", ui.UseLocalAtlas);
            int noticeSeconds = Math.Clamp(OptionInt(Runtime, "noticeSeconds", ui.NoticeSeconds),
                UiSettings.NoticeSecondsMin, UiSettings.NoticeSecondsMax);
            int fitExtraZoom = Math.Clamp(OptionInt(Runtime, "fitExtraZoomPercent", ui.FitExtraZoomPercent),
                UiSettings.FitExtraZoomMin, UiSettings.FitExtraZoomMax);
            int wireHit = Math.Clamp(OptionInt(Runtime, "wireHitTolerance", ui.WireHitTolerance),
                UiSettings.WireHitToleranceMin, UiSettings.WireHitToleranceMax);
            if (Math.Abs(ui.FontSize - Runtime.State.FontSize) > 0.01 || Math.Abs(ui.Zoom - Runtime.State.Zoom) > 0.001
                || ui.StartInTray != Runtime.State.StartInTray || ui.OpenMaximized != Runtime.State.OpenMaximized
                || ui.UseLocalAtlas != useLocalAtlas || ui.NoticeSeconds != noticeSeconds
                || ui.FitExtraZoomPercent != fitExtraZoom || ui.WireHitTolerance != wireHit)
            {
                UiSettingsStore.Update(x =>
                {
                    x.FontSize = Runtime.State.FontSize;
                    x.Zoom = Runtime.State.Zoom;
                    x.StartInTray = Runtime.State.StartInTray;
                    x.OpenMaximized = Runtime.State.OpenMaximized;
                    x.UseLocalAtlas = useLocalAtlas;
                    x.NoticeSeconds = noticeSeconds;
                    x.FitExtraZoomPercent = fitExtraZoom;
                    x.WireHitTolerance = wireHit;
                });
            }
        }
        finally { _syncing = false; }
    }

    private static void OnLegacyChanged()
    {
        if (_syncing || Runtime is null) return;
        _syncing = true;
        try
        {
            UiSettings ui = UiSettingsStore.Current;
            if (ui.StartInTray != Runtime.State.StartInTray) Runtime.SetStartInTray(ui.StartInTray);
            if (ui.OpenMaximized != Runtime.State.OpenMaximized) Runtime.SetOpenMaximized(ui.OpenMaximized);
            if (Math.Abs(ui.Zoom - Runtime.State.Zoom) > 0.001) Runtime.SetZoom(ui.Zoom);
            if (Math.Abs(ui.FontSize - Runtime.State.FontSize) > 0.01) Runtime.SetBaseFontSize(ui.FontSize);
            SetOptionIfChanged("useLocalAtlas", JsonValue.Create(ui.UseLocalAtlas));
            SetOptionIfChanged("noticeSeconds", JsonValue.Create((double)ui.NoticeSeconds));
            SetOptionIfChanged("fitExtraZoomPercent", JsonValue.Create((double)ui.FitExtraZoomPercent));
            SetOptionIfChanged("wireHitTolerance", JsonValue.Create((double)ui.WireHitTolerance));
        }
        finally { _syncing = false; }
    }

    private static void SetOptionIfChanged(string id, JsonValue value)
    {
        JsonNode? current = Runtime?.GetOptionValue(id);
        if (current is not null && JsonNode.DeepEquals(current, value)) return;
        Runtime?.SetOptionValue(id, value);
    }
}
