internal sealed partial class RemoteForm
{
    Control BuildHomeView()
    {
        var root=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Margin=Padding.Empty};
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        root.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var content=new TableLayoutPanel{
            Name="MainContent",Dock=DockStyle.Fill,Padding=HomeInsets,Margin=Padding.Empty,
            AutoScroll=false,ColumnCount=1,RowCount=3
        };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        for(int i=0;i<3;i++)content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        content.Controls.Add(CreateHomeHeading(),0,0);
        content.Controls.Add(CreateHomeWorkspace(),0,1);
        content.Controls.Add(CreateHomeStatus(),0,2);
        root.Controls.Add(content,0,0);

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
        root.Controls.Add(updates,0,1);
        return root;
    }

    TableLayoutPanel CreateHomeHeading()
    {
        var heading=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=3,Margin=new Padding(0,0,0,12)};
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        heading.Controls.Add(new FlameMark(),0,0);
        var name=Theme.Caption("FlameSupport",19,true);
        name.Margin=Padding.Empty;
        name.Anchor=AnchorStyles.Left;
        heading.Controls.Add(name,1,0);
        settings.Anchor=AnchorStyles.Right;
        settings.Margin=Padding.Empty;
        settings.Quiet=false;
        heading.Controls.Add(settings,2,0);
        return heading;
    }

    TableLayoutPanel CreateHomeWorkspace()
    {
        var workspace=new TableLayoutPanel{
            Name="HomeWorkspace",Dock=DockStyle.Top,AutoSize=true,
            AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=2,RowCount=1,Margin=Padding.Empty
        };
        workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,55));
        workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,45));
        workspace.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var connection=CreateConnectionPanel();
        var device=CreateDevicePanel();
        connection.Dock=DockStyle.Fill;
        connection.Margin=new Padding(0,0,6,0);
        device.Dock=DockStyle.Fill;
        device.Margin=new Padding(6,0,0,0);
        foreach(var field in connection.Controls.OfType<Surface>()){
            field.Margin=new Padding(0,0,0,6);
            field.Padding=new Padding(12,8,12,8);
        }
        workspace.Controls.Add(connection,0,0);
        workspace.Controls.Add(device,1,0);
        connection.TabIndex=0;
        device.TabIndex=1;
        return workspace;
    }

    Surface CreateHomeStatus()
    {
        var strip=new Surface(1){
            Name="HomeStatus",Padding=new Padding(12,7,12,7),Margin=new Padding(0,10,0,0),
            BackColor=Theme.Card,CornerRadius=9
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
            var limit=new Size(width,status.Font.Height*2);
            if(width>24&&status.MaximumSize!=limit)status.MaximumSize=limit;
        };
        return strip;
    }

    Surface CreateConnectionPanel()
    {
        var connect=new Surface(1){
            Name="ConnectionForm",RowCount=6,Padding=new Padding(18,14,18,14),BackColor=Theme.Card,CornerRadius=14
        };
        for(int i=0;i<5;i++)connect.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        connect.RowStyles.Add(new RowStyle(SizeType.Absolute,45));
        var title=Theme.Caption("Σύνδεση σε άλλο PC",15,true);
        title.Name="ConnectionHeading";
        title.Margin=new Padding(0,0,0,7);
        connect.Controls.Add(title,0,0);
        connect.Controls.Add(Theme.Caption("ID υπολογιστή",9,true),0,1);
        connect.Controls.Add(Theme.Input(targetId,"ID υπολογιστή"),0,2);
        connect.Controls.Add(Theme.Caption("Κωδικός πρόσβασης",9,true),0,3);
        connect.Controls.Add(Theme.Input(remotePassword,"Κωδικός πρόσβασης"),0,4);

        join.BackColor=Theme.Accent;
        join.Font=new Font("Segoe UI Semibold",11);
        join.Dock=DockStyle.None;
        join.Anchor=AnchorStyles.Left|AnchorStyles.Right;
        join.Margin=Padding.Empty;
        join.Height=44;
        join.MinimumSize=new Size(0,44);
        join.MaximumSize=new Size(0,44);
        connect.Controls.Add(join,0,5);
        return connect;
    }

    Surface CreateDevicePanel()
    {
        var local=new Surface(1){
            Name="DevicePanel",RowCount=5,Padding=new Padding(18,14,18,14),Margin=Padding.Empty,
            BackColor=Theme.Device,CornerRadius=14
        };
        for(int i=0;i<5;i++)local.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var title=Theme.Caption("Ο υπολογιστής μου",15,true);
        title.Name="DeviceHeading";
        title.Margin=new Padding(0,0,0,12);
        local.Controls.Add(title,0,0);

        var idRow=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=2,RowCount=2,Margin=Padding.Empty};
        idRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        idRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var idLabel=Theme.Caption("ID συσκευής",9);
        idLabel.Margin=new Padding(0,0,0,1);
        idRow.Controls.Add(idLabel,0,0);
        ownId.Font=new Font("Consolas",19,FontStyle.Bold);
        ownId.BackColor=Theme.Device;
        ownId.ForeColor=Theme.Text;
        ownId.BorderStyle=BorderStyle.None;
        ownId.TabStop=false;
        ownId.Margin=Padding.Empty;
        ownId.AccessibleName="Το ID μου";
        copy.Anchor=AnchorStyles.Right;
        copy.Margin=new Padding(6,0,0,0);
        monitorTips.SetToolTip(copy,"Αντιγραφή του ID");
        idRow.Controls.Add(ownId,0,1);
        idRow.Controls.Add(copy,1,0);
        idRow.SetRowSpan(copy,2);
        local.Controls.Add(idRow,0,1);
        local.Controls.Add(new Panel{Dock=DockStyle.Top,Height=1,BackColor=Theme.Line,Margin=new Padding(0,11,0,9)},0,2);
        var hint=Theme.Caption("Δώσε αυτό το ID για να δεχτείς σύνδεση.",9);
        local.Controls.Add(hint,0,3);
        local.SizeChanged+=(_,_)=>{
            int width=local.DisplayRectangle.Width;
            if(width>24&&hint.MaximumSize.Width!=width)hint.MaximumSize=new Size(width,0);
        };

        var actions=new FlowLayoutPanel{
            Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true,Margin=Padding.Empty
        };
        stop.BackColor=Theme.Danger;
        actions.Controls.AddRange(new Control[]{stop,resume,retry});
        local.Controls.Add(actions,0,4);
        return local;
    }
}
