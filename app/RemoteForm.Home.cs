using Microsoft.Win32;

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
            AutoScroll=true,ColumnCount=1,RowCount=2
        };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        content.Controls.Add(CreateHomeHeading(),0,0);
        content.Controls.Add(CreateHomeWorkspace(),0,1);
        root.Controls.Add(content,0,0);

        updates.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        updates.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        updates.RowStyles.Add(new RowStyle(SizeType.Absolute,1));
        updates.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        updates.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var footerRule=new Panel{Dock=DockStyle.Fill,BackColor=Theme.Line,Margin=Padding.Empty};
        updates.Controls.Add(footerRule,0,0);
        updates.SetColumnSpan(footerRule,2);
        update.Anchor=AnchorStyles.Left;
        update.Margin=new Padding(0,4,0,0);
        updates.Controls.Add(update,0,1);
        var version=Theme.Caption("v"+Updater.Current.ToString(3),9);
        version.Anchor=AnchorStyles.Right;
        version.Margin=new Padding(0,4,0,0);
        updates.Controls.Add(version,1,1);
        updates.Controls.Add(updateProgress,0,2);
        updates.SetColumnSpan(updateProgress,2);
        update.Click+=async (_,_)=>await CheckUpdatesAsync();
        root.Controls.Add(updates,0,1);
        return root;
    }

    TableLayoutPanel CreateHomeHeading()
    {
        var heading=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=3,Margin=new Padding(0,0,0,14)};
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        heading.Controls.Add(new FlameMark(),0,0);
        var name=Theme.Caption("FlameSupport",21,true);
        name.Margin=Padding.Empty;
        name.Anchor=AnchorStyles.Left;
        heading.Controls.Add(name,1,0);
        settings.Anchor=AnchorStyles.Right;
        settings.Margin=Padding.Empty;
        heading.Controls.Add(settings,2,0);
        return heading;
    }

    TableLayoutPanel CreateHomeWorkspace()
    {
        var workspace=new TableLayoutPanel{
            Name="HomeWorkspace",ColumnCount=1,RowCount=2,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
            Dock=DockStyle.Top,Margin=Padding.Empty,BackColor=Theme.Night
        };
        workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        var device=CreateDevicePanel();
        var connection=CreateConnectionPanel();
        var deviceTitle=device.Controls.OfType<Label>().Single(label=>label.Name=="DeviceHeading");
        var connectionTitle=connection.Controls.OfType<Label>().Single(label=>label.Name=="ConnectionHeading");
        var deviceRule=device.GetControlFromPosition(0,2)!;
        var profile=connection.GetControlFromPosition(0,5)!;
        workspace.Controls.Add(device,0,0);
        workspace.Controls.Add(connection,0,1);
        device.TabIndex=0;
        connection.TabIndex=1;

        void ApplySpacing(bool wide)
        {
            deviceTitle.Visible=wide;
            device.Padding=wide?new Padding(15,17,15,14):new Padding(12,5,12,5);
            deviceRule.Margin=wide?new Padding(0,12,0,7):new Padding(0,4,0,2);
            connection.Padding=wide?new Padding(13,9,13,13):new Padding(6,5,6,5);
            connectionTitle.Margin=new Padding(0,0,0,wide?12:5);
            profile.Margin=new Padding(0,0,0,wide?9:5);
            foreach(var field in connection.Controls.OfType<Surface>()){
                field.Margin=new Padding(0,0,0,wide?11:5);
                field.Padding=new Padding(12,wide?9:6,12,wide?9:6);
            }
            device.Margin=wide?new Padding(0,0,12,0):new Padding(0,0,0,8);
        }

        ApplySpacing(false);
        workspace.SizeChanged+=(_,_)=>{
            bool wide=workspace.ClientSize.Width>=LogicalToDeviceUnits(620);
            if(wide==(workspace.ColumnCount==2))return;
            workspace.SuspendLayout();
            workspace.ColumnStyles.Clear();
            if(wide){
                workspace.ColumnCount=2;
                workspace.SetCellPosition(connection,new TableLayoutPanelCellPosition(1,0));
                workspace.RowCount=1;
                workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,42));
                workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,58));
            }else{
                workspace.RowCount=2;
                workspace.SetCellPosition(connection,new TableLayoutPanelCellPosition(0,1));
                workspace.ColumnCount=1;
                workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            }
            ApplySpacing(wide);
            workspace.ResumeLayout(true);
        };
        return workspace;
    }

    Surface CreateConnectionPanel()
    {
        var connect=new Surface(1){
            Name="ConnectionForm",RowCount=7,Padding=new Padding(19,15,19,16),Margin=Padding.Empty,Frameless=true,BackColor=Theme.Night
        };
        for(int i=0;i<6;i++)connect.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        connect.RowStyles.Add(new RowStyle(SizeType.Absolute,47));
        var title=Theme.Caption("Σύνδεση σε άλλο PC",18,true);
        title.Name="ConnectionHeading";
        title.Margin=new Padding(0,0,0,13);
        connect.Controls.Add(title,0,0);
        connect.Controls.Add(Theme.Caption("ID υπολογιστή",9,true),0,1);
        targetId.PlaceholderText="123 456 789";
        connect.Controls.Add(Theme.Input(targetId,"ID υπολογιστή"),0,2);
        connect.Controls.Add(Theme.Caption("Κωδικός πρόσβασης",9,true),0,3);
        remotePassword.PlaceholderText="";
        connect.Controls.Add(Theme.Input(remotePassword,"Κωδικός πρόσβασης"),0,4);

        var profile=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=2,RowCount=1,Margin=new Padding(0,0,0,10)};
        profile.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        profile.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        try{if(Registry.GetValue(RegistryPath,"Quality",0) is int q && q is >=0 and <=3)qualityMode=q==2?0:q;}catch{}
        var qualityLabel=Theme.Caption("Ποιότητα εικόνας",9);
        qualityLabel.Anchor=AnchorStyles.Left;
        qualityLabel.Margin=Padding.Empty;
        profileButton.Text=ProfileLabel(qualityMode);
        profileButton.Margin=Padding.Empty;
        profileButton.Anchor=AnchorStyles.Right;
        InitializeQualityMenu();
        profileButton.Click+=(_,_)=>qualityMenu.Show(profileButton,new Point(0,profileButton.Height));
        profile.Controls.Add(qualityLabel,0,0);
        profile.Controls.Add(profileButton,1,0);
        connect.Controls.Add(profile,0,5);

        join.BackColor=Theme.Accent;
        join.Font=new Font("Segoe UI Semibold",11);
        join.Dock=DockStyle.None;
        join.Anchor=AnchorStyles.Left|AnchorStyles.Right;
        join.Margin=Padding.Empty;
        join.Height=44;
        join.MinimumSize=new Size(0,44);
        join.MaximumSize=new Size(0,44);
        connect.Controls.Add(join,0,6);
        return connect;
    }

    Surface CreateDevicePanel()
    {
        var local=new Surface(1){
            Name="DevicePanel",RowCount=4,Padding=new Padding(18,15,18,16),Margin=Padding.Empty,
            BackColor=Theme.Device,CornerRadius=12
        };
        for(int i=0;i<4;i++)local.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var title=Theme.Caption("Αυτός ο υπολογιστής",12,true);
        title.Name="DeviceHeading";
        title.Margin=new Padding(0,0,0,11);
        local.Controls.Add(title,0,0);

        var idRow=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=2,RowCount=2,Margin=Padding.Empty};
        idRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        idRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var idLabel=Theme.Caption("Το ID μου",9);
        idLabel.Margin=new Padding(0,0,0,1);
        idRow.Controls.Add(idLabel,0,0);
        ownId.Font=new Font("Consolas",21);
        ownId.BackColor=Theme.Device;
        ownId.ForeColor=Theme.Accent;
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
        local.Controls.Add(new Panel{Dock=DockStyle.Top,Height=1,BackColor=Theme.Line,Margin=new Padding(0,11,0,6)},0,2);

        var actions=new FlowLayoutPanel{
            Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true,Margin=Padding.Empty
        };
        stop.BackColor=Theme.Danger;
        actions.Controls.AddRange(new Control[]{stop,resume,retry});
        status.ForeColor=Theme.Muted;
        status.Margin=new Padding(0,3,0,0);
        status.TextChanged+=(_,_)=>status.ForeColor=status.Text.StartsWith("Online",StringComparison.Ordinal)
            ?Theme.Ready:status.Text.StartsWith("Απορρίφθηκε",StringComparison.Ordinal)||
                status.Text.StartsWith("Αδυναμία",StringComparison.Ordinal)?Theme.Error:Theme.Muted;

        var sessionPanel=new TableLayoutPanel{
            Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
            ColumnCount=1,RowCount=2,Margin=Padding.Empty
        };
        sessionPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        sessionPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        sessionPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        sessionPanel.Controls.Add(actions,0,0);
        sessionPanel.Controls.Add(status,0,1);
        sessionPanel.SizeChanged+=(_,_)=>{
            int width=sessionPanel.ClientSize.Width;
            if(width>24&&status.MaximumSize.Width!=width)status.MaximumSize=new Size(width,0);
        };
        local.Controls.Add(sessionPanel,0,3);
        return local;
    }
}
