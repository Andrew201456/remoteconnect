internal sealed partial class RemoteForm
{
    static readonly Color HomeBackground=Color.FromArgb(13,15,24);
    static readonly Color HomePanel=Color.FromArgb(21,23,35);
    static readonly Color HomeViolet=Color.FromArgb(181,114,255);
    readonly List<string> recentConnections=[];

    Control BuildHomeView()
    {
        var root=new TableLayoutPanel{
            Dock=DockStyle.Fill,ColumnCount=2,RowCount=3,Margin=Padding.Empty,BackColor=HomeBackground
        };
        var navWidth=new ColumnStyle(SizeType.Absolute,128);
        root.ColumnStyles.Add(navWidth);
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.SizeChanged+=(_,_)=>{
            float width=root.Width<LogicalToDeviceUnits(780)?LogicalToDeviceUnits(104):LogicalToDeviceUnits(136);
            if(navWidth.Width!=width)navWidth.Width=width;
        };
        var heading=CreateHomeHeading();
        root.Controls.Add(heading,0,0);
        root.SetColumnSpan(heading,2);
        var navigation=CreateHomeNavigation();
        root.Controls.Add(navigation,0,1);
        root.SetRowSpan(navigation,2);

        var content=new TableLayoutPanel{
            Name="MainContent",Dock=DockStyle.Fill,Padding=HomeInsets,Margin=Padding.Empty,
            ColumnCount=1,RowCount=1
        };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        content.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        content.Controls.Add(CreateHomeWorkspace(),0,0);
        root.Controls.Add(content,1,1);

        updates.BackColor=HomePanel;
        updates.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        updates.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        updates.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        updates.RowStyles.Add(new RowStyle(SizeType.Absolute,1));
        updates.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        updates.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var footerRule=new Panel{Dock=DockStyle.Fill,BackColor=Theme.Line,Margin=Padding.Empty};
        updates.Controls.Add(footerRule,0,0);
        updates.SetColumnSpan(footerRule,3);
        update.Anchor=AnchorStyles.Left;
        update.Margin=new Padding(0,4,0,0);
        updates.Controls.Add(update,0,1);
        var version=Theme.Caption("v"+Updater.Current.ToString(3),9);
        version.Anchor=AnchorStyles.Right;
        version.Margin=new Padding(0,4,0,0);
        updates.Controls.Add(version,1,1);
        exitButton.Anchor=AnchorStyles.Right;
        exitButton.Margin=new Padding(12,4,0,0);
        exitButton.Click+=(_,_)=>RequestAppExit();
        updates.Controls.Add(exitButton,2,1);
        updates.Controls.Add(updateProgress,0,2);
        updates.SetColumnSpan(updateProgress,3);
        update.Click+=async (_,_)=>await CheckUpdatesAsync();
        root.Controls.Add(updates,1,2);
        return root;
    }

    TableLayoutPanel CreateHomeHeading()
    {
        var heading=new TableLayoutPanel{
            Dock=DockStyle.Fill,AutoSize=true,ColumnCount=3,Margin=Padding.Empty,
            Padding=new Padding(17,12,17,12),BackColor=HomePanel
        };
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        heading.Controls.Add(new HomeEmblem(HomeSymbol.Flame){Size=new Size(43,43),Anchor=AnchorStyles.Left},0,0);
        var brand=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=1,RowCount=2,Margin=new Padding(5,0,0,0)};
        var wordmark=new FlowLayoutPanel{
            AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=false,Margin=Padding.Empty
        };
        var flame=Theme.Caption("Flame",23,true);
        var support=Theme.Caption("Support",23,true);
        flame.Margin=Padding.Empty;
        support.Margin=new Padding(-4,0,0,0);
        support.ForeColor=HomeViolet;
        wordmark.Controls.AddRange([flame,support]);
        var subtitle=Theme.Caption("Απομακρυσμένη υποστήριξη",9);
        subtitle.Margin=Padding.Empty;
        brand.Controls.Add(wordmark,0,0);
        brand.Controls.Add(subtitle,0,1);
        heading.Controls.Add(brand,1,0);
        settings.Anchor=AnchorStyles.Right;
        settings.Margin=Padding.Empty;
        settings.Quiet=false;
        heading.Controls.Add(settings,2,0);
        return heading;
    }

    Control CreateHomeNavigation()
    {
        var rail=new HomeNavigation{Dock=DockStyle.Fill,Padding=new Padding(7,14,7,0),Margin=Padding.Empty,BackColor=HomePanel};
        ActionButton Link(string name, string text, Action action)
        {
            var button=new ActionButton{Name=name,Text=text,Dock=DockStyle.Top,Height=39,Quiet=true};
            button.Click+=(_,_)=>action();
            return button;
        }
        var about=Link("HomeAbout","Σχετικά",()=>MessageBox.Show(this,
            $"FlameSupport v{Updater.Current.ToString(3)}\r\nΑπομακρυσμένη υποστήριξη για Windows",
            "Σχετικά με το FlameSupport",MessageBoxButtons.OK,MessageBoxIcon.Information));
        var history=Link("HomeHistory","Ιστορικό",ShowConnectionHistory);
        var home=Link("HomeNavigation","Αρχική",()=>targetId.Focus());
        home.Quiet=false;
        home.BackColor=Color.FromArgb(69,41,108);
        rail.Controls.AddRange([about,history,home]);
        return rail;
    }

    void RememberConnection(string id)
    {
        if(!DeviceDirectory.ValidId(id))return;
        recentConnections.Remove(id);
        recentConnections.Insert(0,id);
        if(recentConnections.Count>10)recentConnections.RemoveAt(10);
    }

    void ShowConnectionHistory()
    {
        using var dialog=new Form{
            Text="Πρόσφατες συνδέσεις",ClientSize=new Size(340,222),StartPosition=FormStartPosition.CenterParent,
            FormBorderStyle=FormBorderStyle.FixedDialog,MinimizeBox=false,MaximizeBox=false,
            ShowInTaskbar=false,BackColor=Theme.Night,ForeColor=Theme.Text,Font=Font
        };
        dialog.HandleCreated+=(_,_)=>WindowChrome.Apply(dialog);
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Padding=new Padding(12)};
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(Theme.Caption(recentConnections.Count==0?"Δεν υπάρχουν συνδέσεις σε αυτή την εκκίνηση.":"Συνδέσεις από αυτή την εκκίνηση",10),0,0);
        var list=new ListBox{Dock=DockStyle.Fill,BackColor=Theme.Field,ForeColor=Theme.Text,AccessibleName="Πρόσφατα ID"};
        list.Items.AddRange(recentConnections.Select(DeviceDirectory.Format).ToArray());
        layout.Controls.Add(list,0,1);
        var use=new ActionButton{Text="Χρήση ID",AutoSize=true,Anchor=AnchorStyles.Right,DialogResult=DialogResult.OK,Enabled=list.Items.Count>0};
        layout.Controls.Add(use,0,2);
        if(list.Items.Count>0)list.SelectedIndex=0;
        dialog.AcceptButton=use;
        dialog.Controls.Add(layout);
        if(dialog.ShowDialog(this)!=DialogResult.OK||list.SelectedItem is not string id)return;
        targetId.Text=id;
        remotePassword.Clear();
        remotePassword.Focus();
    }

    TableLayoutPanel CreateHomeWorkspace()
    {
        var workspace=new TableLayoutPanel{
            Name="HomeWorkspace",Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=Padding.Empty
        };
        workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,48));
        workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,52));
        workspace.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        var connection=CreateConnectionPanel();
        var device=CreateDevicePanel();
        connection.Dock=DockStyle.Fill;
        connection.Margin=new Padding(5,0,0,0);
        device.Dock=DockStyle.Fill;
        device.Margin=new Padding(0,0,5,0);
        foreach(var field in connection.Controls.OfType<Surface>()){
            field.Margin=new Padding(0,0,0,6);
            field.Padding=new Padding(12,8,12,8);
        }
        workspace.Controls.Add(device,0,0);
        workspace.Controls.Add(connection,1,0);
        connection.TabIndex=0;
        device.TabIndex=1;
        return workspace;
    }

    Surface CreateHomeStatus()
    {
        var strip=new Surface(1){
            Name="HomeStatus",Padding=new Padding(12,7,12,7),Margin=new Padding(0,10,0,0),
            BackColor=Color.FromArgb(28,32,46),CornerRadius=9
        };
        status.ForeColor=Theme.Muted;
        status.Margin=Padding.Empty;
        status.UseMnemonic=false;
        status.WrapText=true;
        status.TextChanged+=(_,_)=>{
            status.ForeColor=status.Text.StartsWith("Online",StringComparison.Ordinal)
                ?Theme.Ready:status.Text.StartsWith("Απορρίφθηκε",StringComparison.Ordinal)||
                    status.Text.StartsWith("Αδυναμία",StringComparison.Ordinal)||status.Text.StartsWith("Έχεις εισαγάγει λάθος",StringComparison.Ordinal)?Theme.Error:Theme.Muted;
            if(!CanControl)monitorTips.SetToolTip(status,status.Text);
        };

        strip.Controls.Add(status,0,0);
        strip.SizeChanged+=(_,_)=>{
            int width=strip.DisplayRectangle.Width;
            var limit=new Size(width,status.Font.Height*3);
            if(width>24&&status.MaximumSize!=limit)status.MaximumSize=limit;
        };
        return strip;
    }

    Surface CreateConnectionPanel()
    {
        var connect=new Surface(1){
            Name="ConnectionForm",AutoSize=false,RowCount=8,Padding=new Padding(15,16,15,15),
            BackColor=Color.FromArgb(29,31,49),GradientEnd=HomePanel,
            BorderTint=Color.FromArgb(84,62,116),CornerRadius=15
        };
        for(int i=0;i<6;i++)connect.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        connect.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        connect.RowStyles.Add(new RowStyle(SizeType.Absolute,45));
        connect.Controls.Add(CreateCardHeading("ConnectionHeading","Σύνδεση σε άλλο PC",HomeSymbol.Connect),0,0);
        connect.Controls.Add(Theme.Caption("ID υπολογιστή",9,true),0,1);
        connect.Controls.Add(Theme.Input(targetId,"ID υπολογιστή"),0,2);
        connect.Controls.Add(Theme.Caption("Κωδικός πρόσβασης",9,true),0,3);
        connect.Controls.Add(Theme.Input(remotePassword,"Κωδικός πρόσβασης"),0,4);
        connect.Controls.Add(relayOnly,0,5);
        monitorTips.SetToolTip(relayOnly,"Χρήση της κρυπτογραφημένης διαδρομής Cloudflare όταν είναι επιλεγμένο.");

        join.BackColor=Theme.Accent;
        join.VioletAccent=true;
        join.Font=new Font("Segoe UI Semibold",11);
        join.Dock=DockStyle.None;
        join.Anchor=AnchorStyles.Left|AnchorStyles.Right;
        join.Margin=Padding.Empty;
        join.Height=44;
        join.MinimumSize=new Size(0,44);
        join.MaximumSize=new Size(0,44);
        connect.Controls.Add(join,0,7);
        return connect;
    }

    Surface CreateDevicePanel()
    {
        var local=new Surface(1){
            Name="DevicePanel",AutoSize=false,RowCount=7,Padding=new Padding(15,16,15,15),
            BackColor=Color.FromArgb(27,28,45),GradientEnd=Color.FromArgb(33,24,53),
            BorderTint=Color.FromArgb(73,51,109),CornerRadius=15
        };
        for(int i=0;i<4;i++)local.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        local.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        local.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        local.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        local.Controls.Add(CreateCardHeading("DeviceHeading","Ο υπολογιστής μου",HomeSymbol.Laptop),0,0);
        local.Controls.Add(Theme.Caption("ID συσκευής",9,true),0,1);
        var idRow=new Surface(2){BackColor=Theme.Field,Margin=Padding.Empty,Padding=new Padding(9,6,7,6)};
        ownId.Font=new Font("Segoe UI Semibold",18);
        ownId.BackColor=Theme.Field;
        ownId.ForeColor=Theme.Text;
        ownId.BorderStyle=BorderStyle.None;
        ownId.TabStop=false;
        ownId.Margin=Padding.Empty;
        ownId.AccessibleName="Το ID μου";
        copy.Anchor=AnchorStyles.Right;
        copy.Margin=new Padding(6,0,0,0);
        monitorTips.SetToolTip(copy,"Αντιγραφή του ID");
        ownId.Dock=DockStyle.None;
        ownId.Anchor=AnchorStyles.Left|AnchorStyles.Right;
        idRow.Controls.Add(ownId,0,0);
        idRow.Controls.Add(copy,1,0);
        local.Controls.Add(idRow,0,2);
        var hint=Theme.Caption("Δώσε το ID για να δεχτείς σύνδεση.",9);
        hint.Dock=DockStyle.Top;
        hint.Margin=new Padding(0,7,0,0);
        local.Controls.Add(hint,0,3);

        var actions=new FlowLayoutPanel{
            Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true,Margin=Padding.Empty
        };
        stop.BackColor=Theme.Danger;
        actions.Controls.AddRange(new Control[]{stop,resume,retry});
        local.Controls.Add(actions,0,5);
        local.Controls.Add(CreateHomeStatus(),0,6);
        return local;
    }

    static Control CreateCardHeading(string name,string text,HomeSymbol symbol)
    {
        var heading=new TableLayoutPanel{
            Dock=DockStyle.Top,AutoSize=true,ColumnCount=2,Margin=new Padding(0,0,0,16),BackColor=Color.Transparent
        };
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        var emblem=new HomeEmblem(symbol){Size=new Size(37,37),Margin=new Padding(0,0,8,0)};
        heading.Controls.Add(emblem,0,0);
        var title=Theme.Caption(text,13,true);
        title.Name=name;
        title.Dock=DockStyle.Fill;
        title.Margin=Padding.Empty;
        title.TextAlign=ContentAlignment.MiddleLeft;
        heading.Controls.Add(title,1,0);
        return heading;
    }
}
