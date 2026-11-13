<Global.Microsoft.VisualBasic.CompilerServices.DesignerGenerated()>
Partial Class SessionsMain
    Inherits System.Windows.Forms.Form

    'Das Formular überschreibt den Löschvorgang, um die Komponentenliste zu bereinigen.
    <System.Diagnostics.DebuggerNonUserCode()>
    Protected Overrides Sub Dispose(ByVal disposing As Boolean)
        Try
            If disposing AndAlso components IsNot Nothing Then
                components.Dispose()
            End If
        Finally
            MyBase.Dispose(disposing)
        End Try
    End Sub

    'Wird vom Windows Form-Designer benötigt.
    Private components As System.ComponentModel.IContainer

    'Hinweis: Die folgende Prozedur ist für den Windows Form-Designer erforderlich.
    'Das Bearbeiten ist mit dem Windows Form-Designer möglich.  
    'Das Bearbeiten mit dem Code-Editor ist nicht möglich.
    <System.Diagnostics.DebuggerStepThrough()>
    Private Sub InitializeComponent()
        Me.components = New System.ComponentModel.Container()
        Dim resources As System.ComponentModel.ComponentResourceManager = New System.ComponentModel.ComponentResourceManager(GetType(SessionsMain))
        Me.ToolStrip1 = New System.Windows.Forms.ToolStrip()
        Me.Launch = New System.Windows.Forms.ToolStripButton()
        Me.tsbtQuickConnect = New System.Windows.Forms.ToolStripButton()
        Me.ToolStripButton1 = New System.Windows.Forms.ToolStripButton()
        Me.ToolStripSeparator1 = New System.Windows.Forms.ToolStripSeparator()
        Me.tssbSessionHandling = New System.Windows.Forms.ToolStripSplitButton()
        Me.tsmiNewSession = New System.Windows.Forms.ToolStripMenuItem()
        Me.tsmiEditSession = New System.Windows.Forms.ToolStripMenuItem()
        Me.tsmiDeleteSession = New System.Windows.Forms.ToolStripMenuItem()
        Me.ToolStripSeparator2 = New System.Windows.Forms.ToolStripSeparator()
        Me.tssbImport = New System.Windows.Forms.ToolStripSplitButton()
        Me.tsmiSecureCRT = New System.Windows.Forms.ToolStripMenuItem()
        Me.tsmiXIQ = New System.Windows.Forms.ToolStripMenuItem()
        Me.ToolStripSeparator4 = New System.Windows.Forms.ToolStripSeparator()
        Me.tssbSettings = New System.Windows.Forms.ToolStripSplitButton()
        Me.tsmiSettings = New System.Windows.Forms.ToolStripMenuItem()
        Me.tsmiProfileManager = New System.Windows.Forms.ToolStripMenuItem()
        Me.XIQSEProfileManagerToolStripMenuItem = New System.Windows.Forms.ToolStripMenuItem()
        Me.AboutToolStripMenuItem = New System.Windows.Forms.ToolStripMenuItem()
        Me.DarkModeToolStripMenuItem = New System.Windows.Forms.ToolStripMenuItem()
        Me.ToolStripSeparator9 = New System.Windows.Forms.ToolStripSeparator()
        Me.tsbtUpdate = New System.Windows.Forms.ToolStripButton()
        Me.cbContainWindow = New System.Windows.Forms.ToolStripComboBox()
        Me.TVSessions = New ACLI_Session_Manager.ModernSessionTreeView()
        Me.cmsSessions = New System.Windows.Forms.ContextMenuStrip(Me.components)
        Me.LaunchToolStripMenuItem = New System.Windows.Forms.ToolStripMenuItem()
        Me.LaunchCWToolStripMenuItem = New System.Windows.Forms.ToolStripComboBox()
        Me.ToolStripSeparator6 = New System.Windows.Forms.ToolStripSeparator()
        Me.NewSessionToolStripMenuItem = New System.Windows.Forms.ToolStripMenuItem()
        Me.NewFolderToolStripMenuItem = New System.Windows.Forms.ToolStripMenuItem()
        Me.ToolStripSeparatoRun = New System.Windows.Forms.ToolStripSeparator()
        Me.RunToolStripMenuItem = New System.Windows.Forms.ToolStripMenuItem()
        Me.HttpsToolStripMenuItem = New System.Windows.Forms.ToolStripMenuItem()
        Me.PingToolStripMenuItem = New System.Windows.Forms.ToolStripMenuItem()
        Me.ToolStripSeparator3 = New System.Windows.Forms.ToolStripSeparator()
        Me.EditToolStripMenuItem = New System.Windows.Forms.ToolStripMenuItem()
        Me.CloneToolStripMenuItem = New System.Windows.Forms.ToolStripMenuItem()
        Me.DeleteToolStripMenuItem = New System.Windows.Forms.ToolStripMenuItem()
        Me.tssReSync = New System.Windows.Forms.ToolStripSeparator()
        Me.ResyncToolStripMenuItem = New System.Windows.Forms.ToolStripMenuItem()
        Me.ExpandAllToolStripMenuItem = New System.Windows.Forms.ToolStripMenuItem()
        Me.CollapseAllToolStripMenuItem = New System.Windows.Forms.ToolStripMenuItem()
        Me.PathToolStripMenuItem = New System.Windows.Forms.ToolStripMenuItem()
        Me.RestorePathToolStripMenuItem = New System.Windows.Forms.ToolStripMenuItem()
        Me.ImageList1 = New System.Windows.Forms.ImageList(Me.components)
        Me.txtFilter = New System.Windows.Forms.TextBox()
        Me.StatusStrip1 = New System.Windows.Forms.StatusStrip()
        Me.tsslSync = New System.Windows.Forms.ToolStripStatusLabel()
        Me.tsslFilter = New System.Windows.Forms.ToolStripStatusLabel()
        Me.ToolTip1 = New System.Windows.Forms.ToolTip(Me.components)
        Me.btFilter = New System.Windows.Forms.Button()
        Me.TimerXIQSEResyncInfo = New System.Windows.Forms.Timer(Me.components)
        Me.ToolStrip1.SuspendLayout()
        Me.cmsSessions.SuspendLayout()
        Me.StatusStrip1.SuspendLayout()
        Me.SuspendLayout()
        '
        'ToolStrip1
        '
        Me.ToolStrip1.ImageScalingSize = New System.Drawing.Size(20, 20)
        Me.ToolStrip1.Items.AddRange(New System.Windows.Forms.ToolStripItem() {Me.Launch, Me.tsbtQuickConnect, Me.ToolStripButton1, Me.ToolStripSeparator1, Me.tssbSessionHandling, Me.ToolStripSeparator2, Me.tssbImport, Me.ToolStripSeparator4, Me.tssbSettings, Me.ToolStripSeparator9, Me.tsbtUpdate, Me.cbContainWindow})
        Me.ToolStrip1.Location = New System.Drawing.Point(0, 0)
        Me.ToolStrip1.Name = "ToolStrip1"
        Me.ToolStrip1.Size = New System.Drawing.Size(469, 28)
        Me.ToolStrip1.TabIndex = 0
        Me.ToolStrip1.Text = "ToolStrip1"
        '
        'Launch
        '
        Me.Launch.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image
        Me.Launch.Image = CType(resources.GetObject("Launch.Image"), System.Drawing.Image)
        Me.Launch.ImageTransparentColor = System.Drawing.Color.Magenta
        Me.Launch.Name = "Launch"
        Me.Launch.Size = New System.Drawing.Size(29, 25)
        Me.Launch.Text = "Launch"
        '
        'tsbtQuickConnect
        '
        Me.tsbtQuickConnect.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image
        Me.tsbtQuickConnect.Image = CType(resources.GetObject("tsbtQuickConnect.Image"), System.Drawing.Image)
        Me.tsbtQuickConnect.ImageTransparentColor = System.Drawing.Color.Magenta
        Me.tsbtQuickConnect.Name = "tsbtQuickConnect"
        Me.tsbtQuickConnect.Size = New System.Drawing.Size(29, 25)
        Me.tsbtQuickConnect.Text = "Quick Launch"
        '
        'ToolStripButton1
        '
        Me.ToolStripButton1.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image
        Me.ToolStripButton1.Image = CType(resources.GetObject("ToolStripButton1.Image"), System.Drawing.Image)
        Me.ToolStripButton1.ImageTransparentColor = System.Drawing.Color.Magenta
        Me.ToolStripButton1.Name = "ToolStripButton1"
        Me.ToolStripButton1.Size = New System.Drawing.Size(29, 25)
        Me.ToolStripButton1.Text = "Serial Port launcher"
        '
        'ToolStripSeparator1
        '
        Me.ToolStripSeparator1.Name = "ToolStripSeparator1"
        Me.ToolStripSeparator1.Size = New System.Drawing.Size(6, 28)
        '
        'tssbSessionHandling
        '
        Me.tssbSessionHandling.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image
        Me.tssbSessionHandling.DropDownItems.AddRange(New System.Windows.Forms.ToolStripItem() {Me.tsmiNewSession, Me.tsmiEditSession, Me.tsmiDeleteSession})
        Me.tssbSessionHandling.Image = CType(resources.GetObject("tssbSessionHandling.Image"), System.Drawing.Image)
        Me.tssbSessionHandling.ImageTransparentColor = System.Drawing.Color.Magenta
        Me.tssbSessionHandling.Name = "tssbSessionHandling"
        Me.tssbSessionHandling.Size = New System.Drawing.Size(39, 25)
        Me.tssbSessionHandling.Text = "Session"
        Me.tssbSessionHandling.ToolTipText = "Session"
        '
        'tsmiNewSession
        '
        Me.tsmiNewSession.Image = CType(resources.GetObject("tsmiNewSession.Image"), System.Drawing.Image)
        Me.tsmiNewSession.Name = "tsmiNewSession"
        Me.tsmiNewSession.Size = New System.Drawing.Size(172, 26)
        Me.tsmiNewSession.Text = "new Session"
        '
        'tsmiEditSession
        '
        Me.tsmiEditSession.Image = CType(resources.GetObject("tsmiEditSession.Image"), System.Drawing.Image)
        Me.tsmiEditSession.Name = "tsmiEditSession"
        Me.tsmiEditSession.Size = New System.Drawing.Size(172, 26)
        Me.tsmiEditSession.Text = "edit Session"
        '
        'tsmiDeleteSession
        '
        Me.tsmiDeleteSession.Image = CType(resources.GetObject("tsmiDeleteSession.Image"), System.Drawing.Image)
        Me.tsmiDeleteSession.Name = "tsmiDeleteSession"
        Me.tsmiDeleteSession.Size = New System.Drawing.Size(172, 26)
        Me.tsmiDeleteSession.Text = "delete"
        '
        'ToolStripSeparator2
        '
        Me.ToolStripSeparator2.Name = "ToolStripSeparator2"
        Me.ToolStripSeparator2.Size = New System.Drawing.Size(6, 28)
        '
        'tssbImport
        '
        Me.tssbImport.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image
        Me.tssbImport.DropDownItems.AddRange(New System.Windows.Forms.ToolStripItem() {Me.tsmiSecureCRT, Me.tsmiXIQ})
        Me.tssbImport.Image = CType(resources.GetObject("tssbImport.Image"), System.Drawing.Image)
        Me.tssbImport.ImageTransparentColor = System.Drawing.Color.Magenta
        Me.tssbImport.Name = "tssbImport"
        Me.tssbImport.Size = New System.Drawing.Size(39, 25)
        Me.tssbImport.Text = "Import Sessions"
        '
        'tsmiSecureCRT
        '
        Me.tsmiSecureCRT.Image = CType(resources.GetObject("tsmiSecureCRT.Image"), System.Drawing.Image)
        Me.tsmiSecureCRT.Name = "tsmiSecureCRT"
        Me.tsmiSecureCRT.Size = New System.Drawing.Size(211, 26)
        Me.tsmiSecureCRT.Text = "from SecureCRT"
        '
        'tsmiXIQ
        '
        Me.tsmiXIQ.Image = CType(resources.GetObject("tsmiXIQ.Image"), System.Drawing.Image)
        Me.tsmiXIQ.Name = "tsmiXIQ"
        Me.tsmiXIQ.Size = New System.Drawing.Size(211, 26)
        Me.tsmiXIQ.Text = "from XMC/XIQ-SE"
        '
        'ToolStripSeparator4
        '
        Me.ToolStripSeparator4.Name = "ToolStripSeparator4"
        Me.ToolStripSeparator4.Size = New System.Drawing.Size(6, 28)
        '
        'tssbSettings
        '
        Me.tssbSettings.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image
        Me.tssbSettings.DropDownItems.AddRange(New System.Windows.Forms.ToolStripItem() {Me.tsmiSettings, Me.tsmiProfileManager, Me.XIQSEProfileManagerToolStripMenuItem, Me.AboutToolStripMenuItem, Me.DarkModeToolStripMenuItem})
        Me.tssbSettings.Image = CType(resources.GetObject("tssbSettings.Image"), System.Drawing.Image)
        Me.tssbSettings.ImageTransparentColor = System.Drawing.Color.Magenta
        Me.tssbSettings.Name = "tssbSettings"
        Me.tssbSettings.Size = New System.Drawing.Size(39, 25)
        Me.tssbSettings.Text = "settings"
        '
        'tsmiSettings
        '
        Me.tsmiSettings.Image = CType(resources.GetObject("tsmiSettings.Image"), System.Drawing.Image)
        Me.tsmiSettings.Name = "tsmiSettings"
        Me.tsmiSettings.Size = New System.Drawing.Size(248, 26)
        Me.tsmiSettings.Text = "settings"
        '
        'tsmiProfileManager
        '
        Me.tsmiProfileManager.Image = CType(resources.GetObject("tsmiProfileManager.Image"), System.Drawing.Image)
        Me.tsmiProfileManager.Name = "tsmiProfileManager"
        Me.tsmiProfileManager.Size = New System.Drawing.Size(248, 26)
        Me.tsmiProfileManager.Text = "Profile Manager"
        '
        'XIQSEProfileManagerToolStripMenuItem
        '
        Me.XIQSEProfileManagerToolStripMenuItem.Image = Global.ACLI_Session_Manager.My.Resources.Resources.profile_manager
        Me.XIQSEProfileManagerToolStripMenuItem.Name = "XIQSEProfileManagerToolStripMenuItem"
        Me.XIQSEProfileManagerToolStripMenuItem.Size = New System.Drawing.Size(248, 26)
        Me.XIQSEProfileManagerToolStripMenuItem.Text = "XIQ-SE Profile Manager"
        '
        'AboutToolStripMenuItem
        '
        Me.AboutToolStripMenuItem.Image = CType(resources.GetObject("AboutToolStripMenuItem.Image"), System.Drawing.Image)
        Me.AboutToolStripMenuItem.Name = "AboutToolStripMenuItem"
        Me.AboutToolStripMenuItem.Size = New System.Drawing.Size(248, 26)
        Me.AboutToolStripMenuItem.Text = "About"
        '
        'DarkModeToolStripMenuItem
        '
        Me.DarkModeToolStripMenuItem.CheckOnClick = True
        Me.DarkModeToolStripMenuItem.Name = "DarkModeToolStripMenuItem"
        Me.DarkModeToolStripMenuItem.Size = New System.Drawing.Size(248, 26)
        Me.DarkModeToolStripMenuItem.Text = "Dark Mode"
        '
        'ToolStripSeparator9
        '
        Me.ToolStripSeparator9.Name = "ToolStripSeparator9"
        Me.ToolStripSeparator9.Size = New System.Drawing.Size(6, 28)
        '
        'tsbtUpdate
        '
        Me.tsbtUpdate.Alignment = System.Windows.Forms.ToolStripItemAlignment.Right
        Me.tsbtUpdate.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image
        Me.tsbtUpdate.Image = CType(resources.GetObject("tsbtUpdate.Image"), System.Drawing.Image)
        Me.tsbtUpdate.ImageTransparentColor = System.Drawing.Color.Magenta
        Me.tsbtUpdate.Name = "tsbtUpdate"
        Me.tsbtUpdate.Size = New System.Drawing.Size(29, 25)
        Me.tsbtUpdate.Text = "check for update"
        '
        'cbContainWindow
        '
        Me.cbContainWindow.Name = "cbContainWindow"
        Me.cbContainWindow.Size = New System.Drawing.Size(100, 28)
        Me.cbContainWindow.Sorted = True
        Me.cbContainWindow.ToolTipText = "containing window"
        '
        'TVSessions
        '
        Me.TVSessions.Anchor = CType((((System.Windows.Forms.AnchorStyles.Top Or System.Windows.Forms.AnchorStyles.Bottom) _
            Or System.Windows.Forms.AnchorStyles.Left) _
            Or System.Windows.Forms.AnchorStyles.Right), System.Windows.Forms.AnchorStyles)
        Me.TVSessions.ContextMenuStrip = Me.cmsSessions
        Me.TVSessions.ImageIndex = 0
        Me.TVSessions.ImageList = Me.ImageList1
        Me.TVSessions.Location = New System.Drawing.Point(0, 66)
        Me.TVSessions.Margin = New System.Windows.Forms.Padding(4, 4, 4, 4)
        Me.TVSessions.Name = "TVSessions"
        Me.TVSessions.SelectedImageIndex = 0
        Me.TVSessions.SelectionBackColor = System.Drawing.SystemColors.Highlight
        Me.TVSessions.SelectionMode = CodersLab.Windows.Controls.TreeViewSelectionMode.MultiSelect
        Me.TVSessions.ShowNodeToolTips = True
        Me.TVSessions.Size = New System.Drawing.Size(468, 400)
        Me.TVSessions.TabIndex = 1
        '
        'cmsSessions
        '
        Me.cmsSessions.ImageScalingSize = New System.Drawing.Size(20, 20)
        Me.cmsSessions.Items.AddRange(New System.Windows.Forms.ToolStripItem() {Me.LaunchToolStripMenuItem, Me.ToolStripSeparator6, Me.NewSessionToolStripMenuItem, Me.NewFolderToolStripMenuItem, Me.ToolStripSeparatoRun, Me.RunToolStripMenuItem, Me.ToolStripSeparator3, Me.EditToolStripMenuItem, Me.CloneToolStripMenuItem, Me.DeleteToolStripMenuItem, Me.tssReSync, Me.ResyncToolStripMenuItem, Me.ExpandAllToolStripMenuItem, Me.CollapseAllToolStripMenuItem, Me.PathToolStripMenuItem, Me.RestorePathToolStripMenuItem})
        Me.cmsSessions.Name = "cmsSessions"
        Me.cmsSessions.Size = New System.Drawing.Size(206, 340)
        '
        'LaunchToolStripMenuItem
        '
        Me.LaunchToolStripMenuItem.DropDownItems.AddRange(New System.Windows.Forms.ToolStripItem() {Me.LaunchCWToolStripMenuItem})
        Me.LaunchToolStripMenuItem.Image = CType(resources.GetObject("LaunchToolStripMenuItem.Image"), System.Drawing.Image)
        Me.LaunchToolStripMenuItem.Name = "LaunchToolStripMenuItem"
        Me.LaunchToolStripMenuItem.Size = New System.Drawing.Size(214, 26)
        Me.LaunchToolStripMenuItem.Text = "launch"
        '
        'LaunchCWToolStripMenuItem
        '
        Me.LaunchCWToolStripMenuItem.Name = "LaunchCWToolStripMenuItem"
        Me.LaunchCWToolStripMenuItem.Size = New System.Drawing.Size(121, 28)
        Me.LaunchCWToolStripMenuItem.Sorted = True
        Me.LaunchCWToolStripMenuItem.ToolTipText = "containing window"
        '
        'ToolStripSeparator6
        '
        Me.ToolStripSeparator6.Name = "ToolStripSeparator6"
        Me.ToolStripSeparator6.Size = New System.Drawing.Size(211, 6)
        '
        'NewSessionToolStripMenuItem
        '
        Me.NewSessionToolStripMenuItem.Image = CType(resources.GetObject("NewSessionToolStripMenuItem.Image"), System.Drawing.Image)
        Me.NewSessionToolStripMenuItem.Name = "NewSessionToolStripMenuItem"
        Me.NewSessionToolStripMenuItem.Size = New System.Drawing.Size(214, 26)
        Me.NewSessionToolStripMenuItem.Text = "new Session"
        '
        'NewFolderToolStripMenuItem
        '
        Me.NewFolderToolStripMenuItem.Image = CType(resources.GetObject("NewFolderToolStripMenuItem.Image"), System.Drawing.Image)
        Me.NewFolderToolStripMenuItem.Name = "NewFolderToolStripMenuItem"
        Me.NewFolderToolStripMenuItem.Size = New System.Drawing.Size(214, 26)
        Me.NewFolderToolStripMenuItem.Text = "new Folder"
        '
        'ToolStripSeparatoRun
        '
        Me.ToolStripSeparatoRun.Name = "ToolStripSeparatoRun"
        Me.ToolStripSeparatoRun.Size = New System.Drawing.Size(211, 6)
        '
        'RunToolStripMenuItem
        '
        Me.RunToolStripMenuItem.DropDownItems.AddRange(New System.Windows.Forms.ToolStripItem() {Me.HttpsToolStripMenuItem, Me.PingToolStripMenuItem})
        Me.RunToolStripMenuItem.Image = CType(resources.GetObject("RunToolStripMenuItem.Image"), System.Drawing.Image)
        Me.RunToolStripMenuItem.Name = "RunToolStripMenuItem"
        Me.RunToolStripMenuItem.Size = New System.Drawing.Size(214, 26)
        Me.RunToolStripMenuItem.Text = "run"
        '
        'HttpsToolStripMenuItem
        '
        Me.HttpsToolStripMenuItem.Image = CType(resources.GetObject("HttpsToolStripMenuItem.Image"), System.Drawing.Image)
        Me.HttpsToolStripMenuItem.Name = "HttpsToolStripMenuItem"
        Me.HttpsToolStripMenuItem.Size = New System.Drawing.Size(125, 26)
        Me.HttpsToolStripMenuItem.Text = "https"
        '
        'PingToolStripMenuItem
        '
        Me.PingToolStripMenuItem.Image = CType(resources.GetObject("PingToolStripMenuItem.Image"), System.Drawing.Image)
        Me.PingToolStripMenuItem.Name = "PingToolStripMenuItem"
        Me.PingToolStripMenuItem.Size = New System.Drawing.Size(125, 26)
        Me.PingToolStripMenuItem.Text = "ping"
        '
        'ToolStripSeparator3
        '
        Me.ToolStripSeparator3.Name = "ToolStripSeparator3"
        Me.ToolStripSeparator3.Size = New System.Drawing.Size(211, 6)
        '
        'EditToolStripMenuItem
        '
        Me.EditToolStripMenuItem.Image = CType(resources.GetObject("EditToolStripMenuItem.Image"), System.Drawing.Image)
        Me.EditToolStripMenuItem.Name = "EditToolStripMenuItem"
        Me.EditToolStripMenuItem.Size = New System.Drawing.Size(214, 26)
        Me.EditToolStripMenuItem.Text = "edit"
        '
        'CloneToolStripMenuItem
        '
        Me.CloneToolStripMenuItem.Image = CType(resources.GetObject("CloneToolStripMenuItem.Image"), System.Drawing.Image)
        Me.CloneToolStripMenuItem.Name = "CloneToolStripMenuItem"
        Me.CloneToolStripMenuItem.Size = New System.Drawing.Size(214, 26)
        Me.CloneToolStripMenuItem.Text = "clone"
        '
        'DeleteToolStripMenuItem
        '
        Me.DeleteToolStripMenuItem.Image = CType(resources.GetObject("DeleteToolStripMenuItem.Image"), System.Drawing.Image)
        Me.DeleteToolStripMenuItem.Name = "DeleteToolStripMenuItem"
        Me.DeleteToolStripMenuItem.Size = New System.Drawing.Size(214, 26)
        Me.DeleteToolStripMenuItem.Text = "delete"
        '
        'tssReSync
        '
        Me.tssReSync.Name = "tssReSync"
        Me.tssReSync.Size = New System.Drawing.Size(211, 6)
        Me.tssReSync.Visible = False
        '
        'ResyncToolStripMenuItem
        '
        Me.ResyncToolStripMenuItem.Image = CType(resources.GetObject("ResyncToolStripMenuItem.Image"), System.Drawing.Image)
        Me.ResyncToolStripMenuItem.Name = "ResyncToolStripMenuItem"
        Me.ResyncToolStripMenuItem.Size = New System.Drawing.Size(214, 26)
        Me.ResyncToolStripMenuItem.Text = "resync with XIQ-SE"
        Me.ResyncToolStripMenuItem.Visible = False
        '
        'ExpandAllToolStripMenuItem
        '
        Me.ExpandAllToolStripMenuItem.Image = Global.ACLI_Session_Manager.My.Resources.Resources.expand
        Me.ExpandAllToolStripMenuItem.Name = "ExpandAllToolStripMenuItem"
        Me.ExpandAllToolStripMenuItem.Size = New System.Drawing.Size(214, 26)
        Me.ExpandAllToolStripMenuItem.Text = "expand all"
        '
        'CollapseAllToolStripMenuItem
        '
        Me.CollapseAllToolStripMenuItem.Image = Global.ACLI_Session_Manager.My.Resources.Resources.collapse
        Me.CollapseAllToolStripMenuItem.Name = "CollapseAllToolStripMenuItem"
        Me.CollapseAllToolStripMenuItem.Size = New System.Drawing.Size(214, 26)
        Me.CollapseAllToolStripMenuItem.Text = "collapse all"
        '
        'PathToolStripMenuItem
        '
        Me.PathToolStripMenuItem.Name = "PathToolStripMenuItem"
        Me.PathToolStripMenuItem.Size = New System.Drawing.Size(214, 26)
        Me.PathToolStripMenuItem.Text = "path"
        Me.PathToolStripMenuItem.Visible = False
        '
        'RestorePathToolStripMenuItem
        '
        Me.RestorePathToolStripMenuItem.Name = "RestorePathToolStripMenuItem"
        Me.RestorePathToolStripMenuItem.Size = New System.Drawing.Size(214, 26)
        Me.RestorePathToolStripMenuItem.Text = "restore path"
        Me.RestorePathToolStripMenuItem.Visible = False
        '
        'ImageList1
        '
        Me.ImageList1.ImageStream = CType(resources.GetObject("ImageList1.ImageStream"), System.Windows.Forms.ImageListStreamer)
        Me.ImageList1.TransparentColor = System.Drawing.Color.Transparent
        Me.ImageList1.Images.SetKeyName(0, "folder_icon.png")
        Me.ImageList1.Images.SetKeyName(1, "computer_icon.png")
        Me.ImageList1.Images.SetKeyName(2, "ssh.png")
        Me.ImageList1.Images.SetKeyName(3, "tablet_icon.png")
        Me.ImageList1.Images.SetKeyName(4, "rdp.png")
        '
        'txtFilter
        '
        Me.txtFilter.Anchor = CType(((System.Windows.Forms.AnchorStyles.Top Or System.Windows.Forms.AnchorStyles.Left) _
            Or System.Windows.Forms.AnchorStyles.Right), System.Windows.Forms.AnchorStyles)
        Me.txtFilter.Location = New System.Drawing.Point(0, 36)
        Me.txtFilter.Margin = New System.Windows.Forms.Padding(4, 4, 4, 4)
        Me.txtFilter.Name = "txtFilter"
        Me.txtFilter.Size = New System.Drawing.Size(417, 22)
        Me.txtFilter.TabIndex = 2
        Me.ToolTip1.SetToolTip(Me.txtFilter, "enter your search text and hit ENTER")
        '
        'StatusStrip1
        '
        Me.StatusStrip1.ImageScalingSize = New System.Drawing.Size(20, 20)
        Me.StatusStrip1.Items.AddRange(New System.Windows.Forms.ToolStripItem() {Me.tsslSync, Me.tsslFilter})
        Me.StatusStrip1.Location = New System.Drawing.Point(0, 476)
        Me.StatusStrip1.Name = "StatusStrip1"
        Me.StatusStrip1.Padding = New System.Windows.Forms.Padding(1, 0, 19, 0)
        Me.StatusStrip1.Size = New System.Drawing.Size(469, 22)
        Me.StatusStrip1.TabIndex = 4
        Me.StatusStrip1.Text = "StatusStrip1"
        '
        'tsslSync
        '
        Me.tsslSync.Name = "tsslSync"
        Me.tsslSync.Size = New System.Drawing.Size(81, 20)
        Me.tsslSync.Text = "xiq-se sync"
        Me.tsslSync.Visible = False
        '
        'tsslFilter
        '
        Me.tsslFilter.Name = "tsslFilter"
        Me.tsslFilter.Size = New System.Drawing.Size(449, 20)
        Me.tsslFilter.Spring = True
        Me.tsslFilter.Text = "Filter"
        Me.tsslFilter.TextAlign = System.Drawing.ContentAlignment.MiddleRight
        Me.tsslFilter.Visible = False
        '
        'btFilter
        '
        Me.btFilter.Anchor = CType((System.Windows.Forms.AnchorStyles.Top Or System.Windows.Forms.AnchorStyles.Right), System.Windows.Forms.AnchorStyles)
        Me.btFilter.BackgroundImage = CType(resources.GetObject("btFilter.BackgroundImage"), System.Drawing.Image)
        Me.btFilter.BackgroundImageLayout = System.Windows.Forms.ImageLayout.Stretch
        Me.btFilter.Location = New System.Drawing.Point(427, 33)
        Me.btFilter.Margin = New System.Windows.Forms.Padding(4, 4, 4, 4)
        Me.btFilter.Name = "btFilter"
        Me.btFilter.Size = New System.Drawing.Size(37, 28)
        Me.btFilter.TabIndex = 3
        Me.ToolTip1.SetToolTip(Me.btFilter, "clear filter")
        Me.btFilter.UseVisualStyleBackColor = True
        '
        'TimerXIQSEResyncInfo
        '
        Me.TimerXIQSEResyncInfo.Interval = 10000
        '
        'SessionsMain
        '
        Me.AutoScaleDimensions = New System.Drawing.SizeF(8.0!, 16.0!)
        Me.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font
        Me.ClientSize = New System.Drawing.Size(469, 498)
        Me.Controls.Add(Me.StatusStrip1)
        Me.Controls.Add(Me.btFilter)
        Me.Controls.Add(Me.txtFilter)
        Me.Controls.Add(Me.TVSessions)
        Me.Controls.Add(Me.ToolStrip1)
        Me.Icon = CType(resources.GetObject("$this.Icon"), System.Drawing.Icon)
        Me.Margin = New System.Windows.Forms.Padding(4, 4, 4, 4)
        Me.Name = "SessionsMain"
        Me.Text = "ACLI Session Manager"
        Me.ToolStrip1.ResumeLayout(False)
        Me.ToolStrip1.PerformLayout()
        Me.cmsSessions.ResumeLayout(False)
        Me.StatusStrip1.ResumeLayout(False)
        Me.StatusStrip1.PerformLayout()
        Me.ResumeLayout(False)
        Me.PerformLayout()

    End Sub

    Friend WithEvents ToolStrip1 As ToolStrip
    Friend WithEvents Launch As ToolStripButton
    Friend WithEvents ToolStripSeparator1 As ToolStripSeparator
    Friend WithEvents ToolStripSeparator2 As ToolStripSeparator
    Friend WithEvents ToolStripSeparator4 As ToolStripSeparator
    Friend WithEvents tsbtUpdate As ToolStripButton
    Friend WithEvents TVSessions As ModernSessionTreeView
    Friend WithEvents txtFilter As TextBox
    Friend WithEvents btFilter As Button
    Friend WithEvents cmsSessions As ContextMenuStrip
    Friend WithEvents LaunchToolStripMenuItem As ToolStripMenuItem
    Friend WithEvents ToolStripSeparator6 As ToolStripSeparator
    Friend WithEvents NewSessionToolStripMenuItem As ToolStripMenuItem
    Friend WithEvents NewFolderToolStripMenuItem As ToolStripMenuItem
    Friend WithEvents ToolStripSeparatoRun As ToolStripSeparator
    Friend WithEvents EditToolStripMenuItem As ToolStripMenuItem
    Friend WithEvents DeleteToolStripMenuItem As ToolStripMenuItem
    Friend WithEvents ImageList1 As ImageList
    Friend WithEvents StatusStrip1 As StatusStrip
    Friend WithEvents tsslFilter As ToolStripStatusLabel
    Friend WithEvents ToolTip1 As ToolTip
    Friend WithEvents CloneToolStripMenuItem As ToolStripMenuItem
    Friend WithEvents ToolStripSeparator9 As ToolStripSeparator
    Friend WithEvents tssbImport As ToolStripSplitButton
    Friend WithEvents tsmiSecureCRT As ToolStripMenuItem
    Friend WithEvents tsmiXIQ As ToolStripMenuItem
    Friend WithEvents tsbtQuickConnect As ToolStripButton
    Friend WithEvents tssbSettings As ToolStripSplitButton
    Friend WithEvents tsmiSettings As ToolStripMenuItem
    Friend WithEvents tsmiProfileManager As ToolStripMenuItem
    Friend WithEvents tssbSessionHandling As ToolStripSplitButton
    Friend WithEvents tsmiNewSession As ToolStripMenuItem
    Friend WithEvents tsmiEditSession As ToolStripMenuItem
    Friend WithEvents tsmiDeleteSession As ToolStripMenuItem
    Friend WithEvents AboutToolStripMenuItem As ToolStripMenuItem
    Friend WithEvents DarkModeToolStripMenuItem As ToolStripMenuItem
    Friend WithEvents ToolStripButton1 As ToolStripButton
    Friend WithEvents RunToolStripMenuItem As ToolStripMenuItem
    Friend WithEvents HttpsToolStripMenuItem As ToolStripMenuItem
    Friend WithEvents PingToolStripMenuItem As ToolStripMenuItem
    Friend WithEvents ToolStripSeparator3 As ToolStripSeparator
    Friend WithEvents tssReSync As ToolStripSeparator
    Friend WithEvents ResyncToolStripMenuItem As ToolStripMenuItem
    Friend WithEvents ExpandAllToolStripMenuItem As ToolStripMenuItem
    Friend WithEvents CollapseAllToolStripMenuItem As ToolStripMenuItem
    Friend WithEvents PathToolStripMenuItem As ToolStripMenuItem
    Friend WithEvents RestorePathToolStripMenuItem As ToolStripMenuItem
    Friend WithEvents XIQSEProfileManagerToolStripMenuItem As ToolStripMenuItem
    Friend WithEvents TimerXIQSEResyncInfo As Timer
    Friend WithEvents tsslSync As ToolStripStatusLabel
    Friend WithEvents LaunchCWToolStripMenuItem As ToolStripComboBox
    Friend WithEvents cbContainWindow As ToolStripComboBox
End Class
