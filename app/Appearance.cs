using System.Drawing;
using Microsoft.Win32;

internal static class Appearance
{
    internal static bool Light{get;private set;} =true;
    internal static event Action? Changed;
    const string RegistryPath=@"HKEY_CURRENT_USER\Software\RemoteConnect";
    static Appearance(){
        Refresh();
        try{SystemEvents.UserPreferenceChanged+=(_,_)=>{bool previous=Light;Refresh();if(previous!=Light)Changed?.Invoke();};}catch{}
    }
    internal static void Refresh(){
        try{
            if(Registry.GetValue(RegistryPath,"LightTheme",null) is int saved){
                Light=saved!=0;
                return;
            }
            using var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            Light=key?.GetValue("AppsUseLightTheme") is not int value||value!=0;
        }catch{Light=true;}
    }
    internal static void Set(bool light){
        if(Light==light)return;
        Light=light;Changed?.Invoke();
    }
    internal static bool SetUserPreference(bool light){
        try{Registry.SetValue(RegistryPath,"LightTheme",light?1:0,RegistryValueKind.DWord);}
        catch(Exception ex){
            StreamTrace.Write($"appearance preference save failed: {ex.GetType().Name}");
            return false;
        }
        Set(light);
        return true;
    }
    internal static Color Canvas=>Light?Color.White:Color.FromArgb(17,29,43);
    internal static Color Card=>Light?Color.White:Color.FromArgb(27,44,61);
    internal static Color Field=>Light?Color.White:Color.FromArgb(22,38,54);
    internal static Color Ink=>Light?Color.FromArgb(28,28,30):Color.White;
    internal static Color Muted=>Light?Color.FromArgb(138,144,153):Color.FromArgb(154,163,178);
    internal static Color Line=>Light?Color.FromArgb(227,230,235):Color.FromArgb(44,65,88);
    internal static Color Track=>Light?Color.FromArgb(227,230,235):Color.FromArgb(49,68,90);
    internal static string InkHex=>Light?"#1C1C1E":"#FFFFFF";
    internal static string MutedHex=>Light?"#8A9099":"#9AA3B2";
    internal static string CardHex=>Light?"#FFFFFF":"#1B2C3D";
    internal static string FieldHex=>Light?"#FFFFFF":"#162636";
    internal static string LineHex=>Light?"#E3E6EB":"#2C4158";
    internal static string CanvasHex=>Light?"#FFFFFF":"#111D2B";
    internal static string ChromeHex=>Light?"#EEF2F7":"#1B2B3B";
    internal static string FooterHex=>Light?"#EEF2F7":"#1B2B3B";
    internal static string SidebarHex=>Light?"#F7F8FA":"#162433";
}
