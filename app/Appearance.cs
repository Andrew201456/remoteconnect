using System.Drawing;
using Microsoft.Win32;

// The home window can override the Windows app theme. The choice is stored
// beside the existing FlameDesk profile and wins over the system setting.
internal static class Appearance
{
    const string Profile=@"Software\RemoteConnect";
    internal static bool Light{get;private set;}=true;
    internal static event Action? Changed;
    static Appearance(){
        Refresh();
        try{SystemEvents.UserPreferenceChanged+=(_,_)=>{if(!Saved().HasValue){bool previous=Light;Refresh();if(previous!=Light)Changed?.Invoke();}};}catch{}
    }
    static int? Saved(){
        try{
            using var key=Registry.CurrentUser.OpenSubKey(Profile);
            return key?.GetValue("Appearance") as int?;
        }catch{return null;}
    }
    internal static void Refresh(){
        int? saved=Saved();
        if(saved.HasValue){Light=saved.Value!=0;return;}
        try{
            using var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            Light=key?.GetValue("AppsUseLightTheme") is not int value||value!=0;
        }catch{Light=true;}
    }
    internal static void Set(bool light){
        if(Light==light&&Saved().HasValue)return;
        Light=light;
        try{
            using var key=Registry.CurrentUser.CreateSubKey(Profile);
            key?.SetValue("Appearance",light?1:0,RegistryValueKind.DWord);
        }catch{}
        Changed?.Invoke();
    }
    internal static Color Canvas=>Light?Color.FromArgb(245,245,247):Color.FromArgb(28,28,30);
    internal static Color Card=>Light?Color.White:Color.FromArgb(44,44,46);
    internal static Color Field=>Light?Color.FromArgb(245,245,247):Color.FromArgb(44,44,46);
    internal static Color Ink=>Light?Color.FromArgb(29,29,31):Color.FromArgb(245,245,247);
    internal static Color Muted=>Light?Color.FromArgb(110,110,115):Color.FromArgb(152,152,157);
    internal static Color Line=>Light?Color.FromArgb(229,229,234):Color.FromArgb(58,58,60);
    internal static Color Track=>Light?Color.FromArgb(229,229,234):Color.FromArgb(72,72,74);
    internal static string InkHex=>Light?"#1D1D1F":"#F5F5F7";
    internal static string MutedHex=>Light?"#6E6E73":"#98989D";
    internal static string CardHex=>Light?"#FFFFFF":"#2C2C2E";
    internal static string FieldHex=>Light?"#FFFFFF":"#2C2C2E";
    internal static string LineHex=>Light?"#E5E5EA":"#3A3A3C";
    internal static string CanvasHex=>Light?"#F5F5F7":"#1C1C1E";
    internal static string FooterHex=>CanvasHex;
    internal static string SidebarHex=>Light?"#F4F8FC":"#2A2A2C";
}
