using W=System.Windows;
using C=System.Windows.Controls;
using F=System.Windows.Forms;
using System.Runtime.InteropServices;

// NotifyIcon remains the Windows shell integration. Only its popup is WPF;
// MousePoint placement lets WPF select and constrain the popup to the monitor.
internal sealed class WpfTrayPresentation(F.Form owner,F.ContextMenuStrip source,Action refresh) : IDisposable
{
    C.ContextMenu? menu;
    bool disposed;
    internal C.ContextMenu? View=>menu;
    internal void Show()
    {
        if(disposed||owner.IsDisposed)return;
        refresh();Close();
        var popup=new C.ContextMenu{Placement=C.Primitives.PlacementMode.MousePoint,MaxHeight=Math.Max(180,W.SystemParameters.WorkArea.Height-24)};
        WpfDesign.Install(popup);
        foreach(F.ToolStripItem entry in source.Items){
            if(!entry.Available)continue;
            if(entry is F.ToolStripSeparator){popup.Items.Add(new C.Separator());continue;}
            string title=entry.Text??string.Empty;
            string icon=title switch{
                _ when entry.Name=="TrayClipboardFiles"||title.Contains("αρχεί",StringComparison.Ordinal)=>"files",
                _ when title.StartsWith("Άνοιγμα",StringComparison.Ordinal)=>"display",
                _ when title.StartsWith("Εγκαταστάσεις",StringComparison.Ordinal)=>"download",
                _ when title.StartsWith("Εμφάνιση",StringComparison.Ordinal)=>"connect",
                _ when title.StartsWith("Παύση",StringComparison.Ordinal)=>"pause",
                _ when title.StartsWith("Ενεργοποίηση",StringComparison.Ordinal)=>"resume",
                _ when title.StartsWith("Αποσύνδεση",StringComparison.Ordinal)=>"disconnect",
                _ when title.StartsWith("Έξοδος",StringComparison.Ordinal)=>"exit",
                _=>entry.Enabled?"shield":"info"
            };
            var item=new C.MenuItem{Header=title,IsEnabled=entry.Enabled,
                IsChecked=entry is F.ToolStripMenuItem {Checked:true},Icon=!entry.Enabled&&entry==source.Items[0]?AppBrand.CreateLogo(20):WpfDesign.Icon(icon,18)};
            if(icon is "exit" or "disconnect")item.Foreground=WpfDesign.Brush("#FFACBD");
            item.Click+=(_,_)=>{Close();if(!disposed&&!entry.IsDisposed&&entry.Enabled&&entry.Available)entry.PerformClick();};
            popup.Items.Add(item);
        }
        // A foreground owner is required for shell popups to dismiss correctly
        // when the user clicks another application (including after a tray click).
        SetForegroundWindow(owner.Handle);
        popup.Closed+=(_,_)=>{if(!owner.IsDisposed&&!owner.Disposing)PostMessage(owner.Handle,0,IntPtr.Zero,IntPtr.Zero);if(ReferenceEquals(menu,popup))menu=null;};
        menu=popup;popup.IsOpen=true;
    }
    void Close(){if(menu is {} current){menu=null;current.IsOpen=false;}}
    public void Dispose(){if(disposed)return;disposed=true;Close();}
    [DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")]static extern bool PostMessage(IntPtr window,uint message,IntPtr wparam,IntPtr lparam);
}
