using System.Collections.Generic;
using Microsoft.Win32;

namespace AppleMusicWatchdog;

// The window's colours, sampled from the Apple Music app for Windows (dark), with a
// matching light set: neutral greys, white text, and blue as the only accent. The album
// art supplies the rest of the colour.
static class Theme {
    public static readonly Dictionary<string, string> Dark = new Dictionary<string, string> {
        ["Background"] = "#1C1C1C", ["Card"] = "#282828", ["Raised"] = "#323232", ["Line"] = "#3A3A3A",
        ["Text"] = "#FFFFFF", ["Secondary"] = "#A3A3A3", ["Hover"] = "#2A2A2A", ["Selected"] = "#303030", ["Track"] = "#4A4A4A",
        ["Accent"] = "#0091FF", ["Green"] = "#30D158", ["Amber"] = "#FFB340", ["Grey"] = "#8E8E8E",
        ["SwitchOff"] = "#9A9A9A", ["Meter"] = "#FFFFFF", ["Logo"] = "#000000", ["LogoGlyph"] = "#FFFFFF", ["LogoEdge"] = "#33FFFFFF",
        ["HeroShade"] = "#B81C1C1C", ["ArtEmpty"] = "#323232", ["Scroll"] = "#55FFFFFF", ["HoverOverlay"] = "#18FFFFFF",
        ["Glass"] = "#1AFFFFFF", ["GlassRaised"] = "#1AFFFFFF", ["NavPicked"] = "#22FFFFFF",
    };
    public static readonly Dictionary<string, string> Light = new Dictionary<string, string> {
        ["Background"] = "#F9F9F9", ["Card"] = "#FFFFFF", ["Raised"] = "#EDEDED", ["Line"] = "#E3E3E3",
        ["Text"] = "#1A1A1A", ["Secondary"] = "#616161", ["Hover"] = "#EAEAEA", ["Selected"] = "#E4E4E4", ["Track"] = "#D4D4D4",
        ["Accent"] = "#0A7AFF", ["Green"] = "#1F9E45", ["Amber"] = "#C77700", ["Grey"] = "#8E8E8E",
        ["SwitchOff"] = "#7A7A7A", ["Meter"] = "#1A1A1A", ["Logo"] = "#FFFFFF", ["LogoGlyph"] = "#000000", ["LogoEdge"] = "#D6D6D6",
        ["HeroShade"] = "#CCF9F9F9", ["ArtEmpty"] = "#E8E8E8", ["Scroll"] = "#44000000", ["HoverOverlay"] = "#12000000",
        ["Glass"] = "#B3FFFFFF", ["GlassRaised"] = "#12000000", ["NavPicked"] = "#14000000",
    };

    // Whether the window should be dark: the Theme setting, or Windows' own setting.
    public static bool UseDark(Settings settings) => settings.Theme == "Dark" || (settings.Theme != "Light" && IsOff("AppsUseLightTheme"));

    // Whether the taskbar is dark, which the app icon matches.
    public static bool TaskbarIsDark => IsOff("SystemUsesLightTheme");

    static bool IsOff(string name) => Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", name, null) is 0;
}
