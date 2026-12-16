using Microsoft.Win32;
using System.Security.Cryptography;
using System.Text;

internal static class AccessAudit
{
    const string Key=@"HKEY_CURRENT_USER\Software\RemoteConnect";
    const string Value="AccessAuditV1";
    internal const int Limit=500;
    static readonly object Gate=new();

    internal static string Entry(string? peer,string action)=>
        $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}   ·   {(DeviceDirectory.ValidId(peer)?DeviceDirectory.Format(peer!):"—")}   ·   {action}";

    internal static string[] Read(){
        lock(Gate){
            if(Registry.GetValue(Key,Value,null) is not byte[] data)return [];
            var plain=ProtectedData.Unprotect(data,null,DataProtectionScope.CurrentUser);
            try{return Encoding.UTF8.GetString(plain).Split('\n',StringSplitOptions.RemoveEmptyEntries);}
            finally{CryptographicOperations.ZeroMemory(plain);}
        }
    }

    internal static void Record(string? peer,string action){
        try{
            lock(Gate){
                var entries=Read().Prepend(Entry(peer,action)).Take(Limit);
                var plain=Encoding.UTF8.GetBytes(string.Join("\n",entries));
                try{
                    Registry.SetValue(Key,Value,ProtectedData.Protect(plain,null,DataProtectionScope.CurrentUser),RegistryValueKind.Binary);
                }finally{CryptographicOperations.ZeroMemory(plain);}
            }
        }catch(Exception ex){StreamTrace.Write("access history unavailable: "+ex.GetType().Name);}
    }
}

internal sealed partial class RemoteForm
{
    void ShowAccessHistory(Form owner){
        try{
            var entries=AccessAudit.Read();
            using var history=new Form{Text="FlameDesk · Ιστορικό πρόσβασης",StartPosition=FormStartPosition.CenterParent,
                ClientSize=new Size(780,420),MinimumSize=new Size(480,260),Icon=FlameMark.AppIcon,BackColor=Theme.Field,Padding=new Padding(14)};
            var list=new TextBox{ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,Dock=DockStyle.Fill,
                BackColor=Theme.Field,ForeColor=Color.White,Font=new Font("Segoe UI",10),BorderStyle=BorderStyle.None,
                AccessibleName="Ιστορικό πρόσβασης",Lines=entries.Length==0?new[]{"Δεν υπάρχουν καταγραφές."}:entries};
            history.Controls.Add(list);
            list.Select(0,0);
            history.ShowDialog(owner);
        }catch(Exception){MessageBox.Show(owner,"Το τοπικό ιστορικό δεν είναι διαθέσιμο.","FlameDesk");}
    }
}
