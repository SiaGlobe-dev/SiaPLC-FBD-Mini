/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-FBD-Mini (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using Avalonia.Controls;
using SiaGlobe.UI.Kit.Windows;
using SiaPLC.FbdMini.Controls;

namespace SiaPLC.FbdMini.Views;

/// <summary>Прикладные сведения для совместимости со старыми вызовами; рисует окно ядро Kit.</summary>
public sealed class SettingsContext
{
    public string ProgramId { get; init; } = "";
    public string ProgramName { get; init; } = "";
    public string Version { get; init; } = "";
    public string Mode { get; init; } = "debug";
    public string ProgramDir { get; init; } = "";
    public List<(string Label, string Value)> GeneralRows { get; init; } = new();
}

/// <summary>
/// Фасад окна настроек. Собственных карточек, стилей и рамки здесь больше нет:
/// открывается штатное немодальное SiaSettingsWindow из SiaGlobe.UI.Kit.
/// </summary>
public static class SettingsWindow
{
    public static void ShowSettings(Window owner, SettingsContext context, Action<string>? setLanguage = null,
        Action? startUpdater = null)
    {
        if (owner is ChromeWindow window) window.OpenKitSettings();
        else if (owner is SiaShellWindow shell) shell.ShowSettings();
    }
}
