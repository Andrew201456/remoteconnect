using System.Drawing;
using Microsoft.Win32;

// Windows app appearance. Light is the default when the setting is missing,
// which is also what a clean GitHub runner reports.
internal static class Appearance
{
    internal static bool Light{get;private set;}=true;
    internal static event Action? Changed;
    static Appearance(){
        Refresh();
        try{SystemEvents.UserPreferenceChanged+=(_,_)=>{bool previous=Light;Refresh();if(previous!=Light)Changed?.Invoke();};}catch{}
    }
    internal static void Refresh(){
        try{
            using var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            Light=key?.GetValue("AppsUseLightTheme") is not int value||value!=0;
        }catch{Light=true;}
    }
    internal static Color Canvas=>Light?Color.FromArgb(244,246,251):Color.FromArgb(28,28,30);
    internal static Color Card=>Light?Color.White:Color.FromArgb(44,44,46);
    internal static Color Field=>Light?Color.FromArgb(242,244,248):Color.FromArgb(36,36,38);
    internal static Color Ink=>Light?Color.FromArgb(29,29,31):Color.FromArgb(245,245,247);
    internal static Color Muted=>Light?Color.FromArgb(110,110,115):Color.FromArgb(152,152,157);
    internal static Color Line=>Light?Color.FromArgb(229,229,234):Color.FromArgb(58,58,60);
    internal static Color Track=>Light?Color.FromArgb(229,229,234):Color.FromArgb(72,72,74);
    internal static string InkHex=>Light?"#1D1D1F":"#F5F5F7";
    internal static string MutedHex=>Light?"#6E6E73":"#98989D";
    internal static string CardHex=>Light?"#FFFFFF":"#2C2C2E";
    internal static string FieldHex=>Light?"#F2F4F8":"#242426";
    internal static string LineHex=>Light?"#E5E5EA":"#3A3A3C";
    internal static string CanvasHex=>Light?"#F4F6FB":"#1C1C1E";
    internal static string FooterHex=>Light?"#F7F8FC":"#161618";
    internal static string SidebarHex=>Light?"#F4F8FC":"#2A2A2C";
}
