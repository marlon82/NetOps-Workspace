
Imports System.IO
Imports System.Security.Policy
Imports System.Text
Imports AutoUpdaterDotNET
Imports NLog
Imports System.Diagnostics
Imports System.Collections.Concurrent

Public Class SessionsMain
    Private ReadOnly searchInfoCache As New ConcurrentDictionary(Of String, SessionInfo)(StringComparer.OrdinalIgnoreCase)
    Private searchCacheGeneration As Integer

    Public ActiveSearch As Boolean = False

    Public LastExpandedTag As String = ""
    Public ExpandLastTag As String = ""
    Public selectedLastNodeFolder As TreeNode

    Public targetF As New NLog.Targets.FileTarget
    Private mainSplit As SplitContainer
    Private dashboardTitle As Label
    Private dashboardSubtitle As Label
    Private detailName As Label
    Private detailHost As Label
    Private detailType As Label
    Private detailSoftware As Label
    Private detailUptime As Label

    Public Sub New()
        InitializeComponent()
        ModernizeMainWindow()
    End Sub

    Private Sub ModernizeMainWindow()
        Text = "ACLI Session Manager"
        StartPosition = FormStartPosition.CenterScreen
        MinimumSize = New Size(980, 620)
        ClientSize = New Size(1180, 760)
        Font = New Font("Segoe UI", 10.0!, FontStyle.Regular)

        ToolStrip1.AutoSize = False
        ToolStrip1.Height = 72
        ToolStrip1.GripStyle = ToolStripGripStyle.Hidden
        ToolStrip1.Padding = New Padding(18, 10, 18, 10)
        ToolStrip1.ImageScalingSize = New Size(24, 24)

        Launch.DisplayStyle = ToolStripItemDisplayStyle.ImageAndText
        Launch.Text = "Connect"
        tsbtQuickConnect.DisplayStyle = ToolStripItemDisplayStyle.ImageAndText
        tsbtQuickConnect.Text = "Quick connect"
        ToolStripButton1.DisplayStyle = ToolStripItemDisplayStyle.ImageAndText
        ToolStripButton1.Text = "Serial"
        tssbSessionHandling.DisplayStyle = ToolStripItemDisplayStyle.ImageAndText
        tssbSessionHandling.Text = "Sessions"
        tssbImport.DisplayStyle = ToolStripItemDisplayStyle.ImageAndText
        tssbImport.Text = "Import"
        tssbSettings.DisplayStyle = ToolStripItemDisplayStyle.ImageAndText
        tssbSettings.Text = "Settings"

        For Each item As ToolStripItem In ToolStrip1.Items
            item.AutoSize = True
            item.Margin = New Padding(4, 2, 4, 2)
            item.Padding = New Padding(10, 5, 10, 5)
            item.Font = New Font("Segoe UI Semibold", 9.5!, FontStyle.Regular)
        Next
        Launch.Tag = "primary"
        ToolStripSeparator1.Margin = New Padding(10, 7, 10, 7)
        ToolStripSeparator2.Margin = New Padding(10, 7, 10, 7)
        ToolStripSeparator4.Margin = New Padding(10, 7, 10, 7)
        ToolStripSeparator9.Margin = New Padding(10, 7, 10, 7)
        tsbtUpdate.Alignment = ToolStripItemAlignment.Right
        cbContainWindow.Alignment = ToolStripItemAlignment.Right
        cbContainWindow.AutoSize = False
        cbContainWindow.Width = 180

        mainSplit = New SplitContainer With {
            .Dock = DockStyle.Fill,
            .SplitterDistance = 390,
            .FixedPanel = FixedPanel.Panel1,
            .IsSplitterFixed = False,
            .SplitterWidth = 1,
            .BackColor = Color.FromArgb(215, 220, 228)
        }
        mainSplit.Panel1.Padding = New Padding(18)
        mainSplit.Panel2.Padding = New Padding(28)
        mainSplit.Panel1.Tag = "surface"
        Controls.Add(mainSplit)
        mainSplit.BringToFront()
        AddHandler Shown, Sub()
                              mainSplit.Panel1MinSize = 340
                              mainSplit.SplitterDistance = Math.Min(410, Math.Max(340, mainSplit.ClientSize.Width - 560))
                          End Sub

        Dim explorerTitle As New Label With {
            .Text = "Session Explorer",
            .Dock = DockStyle.Top,
            .Height = 34,
            .Font = New Font("Segoe UI Semibold", 15.0!, FontStyle.Regular)
        }
        Dim explorerCaption As New Label With {
            .Text = "Browse and connect to your infrastructure",
            .Dock = DockStyle.Top,
            .Height = 26,
            .Tag = "secondary",
            .Font = New Font("Segoe UI", 9.0!, FontStyle.Regular)
        }
        Dim searchPanel As New Panel With {.Dock = DockStyle.Top, .Height = 52, .Tag = "surface"}

        txtFilter.Parent = searchPanel
        txtFilter.Location = New Point(0, 9)
        txtFilter.Size = New Size(305, 32)
        txtFilter.Font = New Font("Segoe UI", 11.0!, FontStyle.Regular)
        txtFilter.Anchor = AnchorStyles.Top Or AnchorStyles.Left Or AnchorStyles.Right
        ThemeManager.SetCueBanner(txtFilter, "Search sessions, hosts or files…")

        btFilter.Parent = searchPanel
        btFilter.Location = New Point(searchPanel.Width - 36, 7)
        btFilter.Size = New Size(36, 34)
        btFilter.Anchor = AnchorStyles.Top Or AnchorStyles.Right
        btFilter.BackgroundImage = Nothing
        btFilter.Text = "×"
        btFilter.Font = New Font("Segoe UI Semibold", 14.0!, FontStyle.Regular)
        btFilter.FlatStyle = FlatStyle.Flat
        btFilter.FlatAppearance.BorderSize = 0
        btFilter.Cursor = Cursors.Hand

        TVSessions.Parent = mainSplit.Panel1
        TVSessions.Dock = DockStyle.Fill
        TVSessions.BorderStyle = BorderStyle.None
        TVSessions.ItemHeight = 54
        TVSessions.Indent = 28
        TVSessions.ShowLines = False
        TVSessions.HideSelection = False
        TVSessions.Font = New Font("Segoe UI", 10.5!, FontStyle.Regular)
        ImageList1.ImageSize = New Size(20, 20)

        mainSplit.Panel1.Controls.Add(TVSessions)
        mainSplit.Panel1.Controls.Add(searchPanel)
        mainSplit.Panel1.Controls.Add(explorerCaption)
        mainSplit.Panel1.Controls.Add(explorerTitle)
        explorerTitle.BringToFront()
        explorerCaption.BringToFront()
        searchPanel.BringToFront()

        BuildDashboard(mainSplit.Panel2)

        StatusStrip1.SizingGrip = False
        StatusStrip1.Padding = New Padding(16, 0, 16, 0)
        StatusStrip1.Font = New Font("Segoe UI", 9.0!, FontStyle.Regular)
        ThemeManager.ApplyToolStrip(cmsSessions, ThemeManager.IsDarkMode)

        tsmiNewSession.Text = "New session"
        tsmiEditSession.Text = "Edit session"
        tsmiDeleteSession.Text = "Delete"
        tsmiSecureCRT.Text = "Import from SecureCRT"
        tsmiXIQ.Text = "Import from XIQ-SE"
        tsmiSettings.Text = "Application settings"
        NewSessionToolStripMenuItem.Text = "New session"
        NewFolderToolStripMenuItem.Text = "New folder"
        EditToolStripMenuItem.Text = "Edit"
        DeleteToolStripMenuItem.Text = "Delete"
    End Sub

    Private Sub BuildDashboard(parent As Control)
        dashboardTitle = New Label With {
            .Text = "Infrastructure overview",
            .Dock = DockStyle.Top,
            .Height = 42,
            .Font = New Font("Segoe UI Semibold", 22.0!, FontStyle.Regular)
        }
        dashboardSubtitle = New Label With {
            .Text = "Select a session to inspect device details and connect.",
            .Dock = DockStyle.Top,
            .Height = 36,
            .Tag = "secondary",
            .Font = New Font("Segoe UI", 10.0!, FontStyle.Regular)
        }

        Dim stats As New FlowLayoutPanel With {
            .Dock = DockStyle.Top,
            .Height = 118,
            .FlowDirection = FlowDirection.LeftToRight,
            .WrapContents = False,
            .Padding = New Padding(0, 12, 0, 10)
        }
        Dim root = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) & "\.acli\ACLISessionManager\Sessions"
        Dim sessionCount = If(Directory.Exists(root), Directory.EnumerateFiles(root, "*.ini", SearchOption.AllDirectories).Count(Function(path) Not path.EndsWith("__FolderData__.ini", StringComparison.OrdinalIgnoreCase)), 0)
        Dim folderCount = If(Directory.Exists(root), Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories).Count(), 0)
        stats.Controls.Add(CreateStatCard("SESSIONS", sessionCount.ToString(), ThemeManager.AccentColor))
        stats.Controls.Add(CreateStatCard("FOLDERS", folderCount.ToString(), Color.FromArgb(107, 76, 154)))
        stats.Controls.Add(CreateStatCard("CREDENTIALS", "DPAPI", Color.FromArgb(16, 137, 62)))

        Dim detailsCard As New Panel With {
            .Dock = DockStyle.Top,
            .Height = 280,
            .Padding = New Padding(24),
            .Tag = "surface"
        }
        Dim detailsHeading As New Label With {
            .Text = "Device details",
            .Dock = DockStyle.Top,
            .Height = 34,
            .Font = New Font("Segoe UI Semibold", 14.0!, FontStyle.Regular)
        }
        detailName = CreateDetailLabel("No session selected", 16.0!, False)
        detailHost = CreateDetailLabel("Host —", 10.0!, True)
        detailType = CreateDetailLabel("Switch type —", 10.0!, True)
        detailSoftware = CreateDetailLabel("Software —", 10.0!, True)
        detailUptime = CreateDetailLabel("System uptime —", 10.0!, True)
        detailsCard.Controls.Add(detailUptime)
        detailsCard.Controls.Add(detailSoftware)
        detailsCard.Controls.Add(detailType)
        detailsCard.Controls.Add(detailHost)
        detailsCard.Controls.Add(detailName)
        detailsCard.Controls.Add(detailsHeading)

        parent.Controls.Add(detailsCard)
        parent.Controls.Add(stats)
        parent.Controls.Add(dashboardSubtitle)
        parent.Controls.Add(dashboardTitle)
    End Sub

    Private Function CreateStatCard(caption As String, value As String, accent As Color) As Panel
        Dim card As New Panel With {.Width = 170, .Height = 88, .Margin = New Padding(0, 0, 14, 0), .Padding = New Padding(16), .Tag = "surface"}
        Dim bar As New Panel With {.Dock = DockStyle.Left, .Width = 4, .BackColor = accent}
        Dim valueLabel As New Label With {.Text = value, .Dock = DockStyle.Top, .Height = 36, .Font = New Font("Segoe UI Semibold", 19.0!)}
        Dim captionLabel As New Label With {.Text = caption, .Dock = DockStyle.Bottom, .Height = 20, .Tag = "secondary", .Font = New Font("Segoe UI Semibold", 8.0!)}
        card.Controls.Add(captionLabel)
        card.Controls.Add(valueLabel)
        card.Controls.Add(bar)
        Return card
    End Function

    Private Function CreateDetailLabel(text As String, size As Single, secondary As Boolean) As Label
        Return New Label With {
            .Text = text,
            .Dock = DockStyle.Top,
            .Height = If(size > 12, 42, 31),
            .Font = New Font(If(size > 12, "Segoe UI Semibold", "Segoe UI"), size),
            .Tag = If(secondary, "secondary", "")
        }
    End Function

    Private Sub UpdateDashboard(node As TreeNode)
        If node Is Nothing OrElse node.Tag Is Nothing Then Return
        Dim path = Convert.ToString(node.Tag)
        If path.EndsWith(FolderSessionIni, StringComparison.OrdinalIgnoreCase) OrElse Not File.Exists(path) Then
            dashboardTitle.Text = node.Text
            dashboardSubtitle.Text = "Folder in your session hierarchy"
            detailName.Text = "Select a session"
            detailHost.Text = "Host —"
            detailType.Text = "Switch type —"
            detailSoftware.Text = "Software —"
            detailUptime.Text = "System uptime —"
            Return
        End If

        Dim info = getSessionInfo(path)
        dashboardTitle.Text = info.name
        dashboardSubtitle.Text = "Ready to connect via " & dict_protocol(info.protocol).ToUpperInvariant()
        detailName.Text = info.name
        detailHost.Text = "Host   " & info.host & ":" & info.port
        detailType.Text = "Switch type   " & If(info.switchtype = "", "—", info.switchtype)
        detailSoftware.Text = "Software   " & If(info.softwareversion = "", "—", info.softwareversion)
        detailUptime.Text = "System uptime   " & If(info.sysuptime = "", "—", info.sysuptime)
    End Sub

    Private Sub SessionsMain_Load(sender As Object, e As EventArgs) Handles MyBase.Load
        DarkModeToolStripMenuItem.Checked = ThemeManager.IsDarkMode
        ThemeManager.ApplyTheme(Me)
        Me.Text = My.Application.Info.Title & " v" & System.String.Format("{0}.{1:00}", My.Application.Info.Version.Major, My.Application.Info.Version.Minor, My.Application.Info.Version.MinorRevision) & " (b" & My.Application.Info.Version.Revision & ")"
        'AppDomain.CurrentDomain.SetData("APP_CONFIG_FILE", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) & "\.acli\")
        Debug.Print(My.Settings.DefaultFolderPath)
        If My.Settings.DefaultFolderPath = "" Then
            My.Settings.DefaultFolderPath = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) & "\.acli\"
        End If

        SessionsFolder = My.Settings.DefaultFolderPath & "ACLISessionManager\Sessions"
        XIQSESecureStorageFile = My.Settings.DefaultFolderPath & "ACLISessionManager\XIQ-SE-credentials.txt"
        Debug.Print(My.Settings.DefaultFolderPath)
        targetF.ArchiveNumbering = NLog.Targets.ArchiveNumberingMode.Date
        targetF.ArchiveDateFormat = "yyyyMMdd"
        targetF.ArchiveFileName = "ACLISessionManager/log.{#}.txt"
        targetF.ArchiveEvery = NLog.Targets.FileArchivePeriod.Day
        targetF.FileName = My.Settings.DefaultFolderPath & "ACLISessionManager/log.txt"
        targetF.KeepFileOpen = False
        targetF.Layout = "${longdate} - ${level} - ${message}"

        Dim LLevel As NLog.LogLevel = NLog.LogLevel.Info

        Select Case My.Settings.LogLevel
            Case "Info"
                LLevel = NLog.LogLevel.Info
            Case "Debug"
                LLevel = NLog.LogLevel.Debug
            Case "Error"
                LLevel = NLog.LogLevel.Error
            Case "Warning"
                LLevel = NLog.LogLevel.Warn
            Case "Trace"
                LLevel = NLog.LogLevel.Trace
            Case "Fatal"
                LLevel = NLog.LogLevel.Fatal
        End Select

        NLog.Config.SimpleConfigurator.ConfigureForTargetLogging(targetF, LLevel)


        dict_protocol.Add(0, "telnet")
        dict_protocol.Add(1, "ssh")
        dict_protocol.Add(2, "terminal")
        dict_protocol.Add(3, "rdp")


        ProfileTable = LoadCSV("Profiles", "profile")
        BuildTreeView()
        Debug.Print("SessionsCount:" & TVSessions.Nodes.Count)
        bgwXIQSEImport.WorkerReportsProgress = True

        If My.Settings.ChecforUpdateonStartup = True Then CheckforUpdate()
        CheckRunningInstances()
        BeginInvoke(New Action(AddressOf DispatchExternalDialog))
    End Sub

    Private Sub DispatchExternalDialog()
        Dim xiqArgument = Environment.GetCommandLineArgs().FirstOrDefault(Function(value) value.StartsWith("--xiq-run=", StringComparison.OrdinalIgnoreCase))
        If Not String.IsNullOrWhiteSpace(xiqArgument) Then
            Dim ip = Encoding.UTF8.GetString(Convert.FromBase64String(xiqArgument.Substring("--xiq-run=".Length)))
            Dim login = SecureXIQSEStorage.GetLoginDataByIP(XIQSESecureStorageFile, ip)
            If login IsNot Nothing Then
                ShowInTaskbar = False : WindowState = FormWindowState.Minimized
                XIQInput.XMCServer = "https://" & login.IP & ":8443" : XIQInput.XMCIP = login.IP
                XIQInput.XMCUser = login.User : XIQInput.XMCPassword = login.Password : XIQInput.NewFolderName = login.Path
                XIQInput.SessionCreds = login.SessionCreds : XIQInput.SessionUser = login.SessionUser : XIQInput.SessionPassword = login.SessionPassword : XIQInput.ImportProfiles = login.ImportProfiles
                AddHandler bgwXIQSEImport.RunWorkerCompleted, Sub(sender, result)
                                                                       If result.Error IsNot Nothing Then Environment.ExitCode = 1
                                                                       Close()
                                                                   End Sub
                bgwXIQSEImport.RunWorkerAsync()
            End If
            Return
        End If
        Dim argument = Environment.GetCommandLineArgs().FirstOrDefault(Function(value) value.StartsWith("--dialog=", StringComparison.OrdinalIgnoreCase))
        If String.IsNullOrWhiteSpace(argument) Then Return
        Dim command = argument.Substring("--dialog=".Length).ToLowerInvariant()
        ShowInTaskbar = False
        WindowState = FormWindowState.Minimized

        Select Case command
            Case "new-session"
                SessionEntry.NewSessionPath = SessionsFolder & FolderSessionIni
                SessionEntry.EditMode = SessionEntry.EditModeEnum.NewSession
                ShowExternalForm(SessionEntry)
            Case "settings" : ShowExternalForm(SettingsFrm)
            Case "profile-manager" : ShowExternalForm(ProfileManager)
            Case "xiq-profile-manager" : ShowExternalForm(XIQ_SE_ProfileManager)
            Case "xiq-import" : ShowExternalForm(XIQ_SE_import)
            Case "securecrt-import"
                Import_SecureCRT()
                Close()
        End Select
    End Sub


    Private Sub ShowExternalForm(dialog As Form)
        AddHandler dialog.FormClosed, Sub() Close()
        dialog.Show()
        dialog.Activate()
    End Sub

    Private Sub NewSessionToolStripMenuItem_Click(sender As Object, e As EventArgs) Handles NewSessionToolStripMenuItem.Click
        CreateNewSession()
    End Sub

    Sub CreateNewSession()
        If TVSessions.SelectedNodes.Count > 0 Then
            If Not TVSessions.SelectedNodes(0) Is Nothing Then
                lastSelectedPath = If(TVSessions.SelectedNodes(0) IsNot Nothing, TVSessions.SelectedNodes(0).FullPath, "")
                'New
                SessionEntry.NewSessionPath = TVSessions.SelectedNodes(0).Tag
                SessionEntry.EditMode = SessionEntry.EditModeEnum.NewSession
                SessionEntry.Show()

            End If
        End If
    End Sub

    Private Sub NewFolderToolStripMenuItem_Click(sender As Object, e As EventArgs) Handles NewFolderToolStripMenuItem.Click
        Dim newfolder As String = InputBox("New Folder:", "New Folder", "")
        If newfolder IsNot "" Then
            lastSelectedPath = If(TVSessions.SelectedNodes(0) IsNot Nothing, TVSessions.SelectedNodes(0).FullPath, "")
            For Each c In Path.GetInvalidFileNameChars()
                newfolder = newfolder.Replace(c, "_").Trim
            Next

            My.Computer.FileSystem.CreateDirectory(IO.Path.GetDirectoryName(TVSessions.SelectedNodes(0).Tag) & "\" & newfolder)

            BuildTreeView()
            ExpandLastTagSub()
        End If
    End Sub

    Sub CloneSession()
        If TVSessions.SelectedNodes.Count > 1 Then
            MsgBox("Multiclone not supported")

        ElseIf TVSessions.SelectedNodes.Count = 1 Then
            If Not TVSessions.SelectedNodes(0).Tag = "Sessions" Then

                If isDirectory(TVSessions.SelectedNodes(0).Tag) Then
                    MsgBox("Folder clone not supported")
                Else 'Session
                    lastSelectedPath = If(TVSessions.SelectedNodes(0) IsNot Nothing, TVSessions.SelectedNodes(0).FullPath, "")
                    SessionEntry.EditSessionEntryFile = TVSessions.SelectedNodes(0).Tag

                    Dim NewSessionFile As String = TVSessions.SelectedNodes(0).Tag
                    Dim TempFileName As String = Path.GetFileNameWithoutExtension(TVSessions.SelectedNodes(0).Tag)
                    Dim NewSessionName As String = InputBox("New Session name:", TempFileName & "-Clone", TempFileName & "-Clone")
                    If NewSessionName IsNot "" Then 'IO.Path.GetDirectoryName(NewSessionPath) & "\" &

                        NewSessionFile = NewSessionFile.Replace(Path.GetFileName(TVSessions.SelectedNodes(0).Tag), NewSessionName & ".ini")
                        Dim OldSessInf As New SessionInfo
                        OldSessInf = getSessionInfo(TVSessions.SelectedNodes(0).Tag)


                        '####
                        Dim NewSessInf As New SessionInfo

                        NewSessInf.name = NewSessionName
                        NewSessInf.host = OldSessInf.host
                        NewSessInf.protocol = OldSessInf.protocol
                        NewSessInf.username = OldSessInf.username
                        NewSessInf.password = OldSessInf.password
                        NewSessInf.profile = OldSessInf.profile
                        NewSessInf.port = OldSessInf.port
                        NewSessInf.interactive = OldSessInf.interactive
                        NewSessInf.sockets = OldSessInf.sockets
                        saveSessionInfo(NewSessionFile, NewSessInf)


                        BuildTreeView()
                        ExpandLastTagSub()


                        SessionEntry.EditSessionOrgName = IO.Path.GetFileName(NewSessionFile).Replace(".ini", "")
                        SessionEntry.EditMode = SessionEntry.EditModeEnum.EditSession
                        SessionEntry.EditSessionEntryFile = NewSessionFile
                        SessionEntry.Show()

                    End If
                End If

            End If
        Else

        End If

    End Sub

    Public Sub ExpandLastTagSub()

        'Dim temp As String = ExpandLastTag
        'temp = temp.Replace(SessionsFolder & "\", "")
        'temp = temp.Replace(FolderSessionIni, "")
        'Dim Expansion() As String = temp.Split("\")
        'For i = 0 To Expansion.Length - 1
        '    Debug.Print(Expansion(i))
        '    Debug.Print("Level: " & SessionsFolder & "\" & Expansion(i) & FolderSessionIni)
        'Next

        ''TVSessions.SelectedNode = selectedLastNodeFolder

        ExpandPathStepByStep(TVSessions, lastSelectedPath)

    End Sub

    Private Sub cmsSessions_Opening(sender As Object, e As System.ComponentModel.CancelEventArgs) Handles cmsSessions.Opening

        'If TVSessions.SelectedNode.SelectedImageIndex = 0 Then NewSessionToolStripMenuItem.Enabled = False Else NewSessionToolStripMenuItem.Enabled = True
        Try

            If TVSessions.SelectedNodes(0).IsExpanded Then
                CollapseAllToolStripMenuItem.Visible = True
            Else
                CollapseAllToolStripMenuItem.Visible = False
            End If
            ResyncToolStripMenuItem.Visible = False
            tssReSync.Visible = False
            LaunchToolStripMenuItem.Enabled = True
            If TVSessions.SelectedNodes(0).SelectedImageIndex >= 1 Then 'End Nodes
                NewFolderToolStripMenuItem.Enabled = False
                NewSessionToolStripMenuItem.Enabled = False
                ExpandAllToolStripMenuItem.Visible = False
                If TVSessions.SelectedNodes.Count > 1 Then
                    RunToolStripMenuItem.Visible = False
                    ToolStripSeparatoRun.Visible = False
                    CloneToolStripMenuItem.Enabled = False
                Else
                    RunToolStripMenuItem.Visible = True
                    ToolStripSeparatoRun.Visible = True
                    CloneToolStripMenuItem.Enabled = True
                End If
            Else 'tree Nodes
                ExpandAllToolStripMenuItem.Visible = True
                RunToolStripMenuItem.Visible = False
                ToolStripSeparatoRun.Visible = False
                NewFolderToolStripMenuItem.Enabled = True
                NewSessionToolStripMenuItem.Enabled = True
                LaunchToolStripMenuItem.Enabled = False
                CloneToolStripMenuItem.Enabled = False

                Dim logins As List(Of SecureXIQSEStorage.LoginData) = SecureXIQSEStorage.LoadLoginData(XIQSESecureStorageFile)

                If logins.Count > 0 Then
                    For Each login In logins
                        If login.Path = TVSessions.SelectedNodes(0).Text Then
                            ResyncToolStripMenuItem.Visible = True
                            tssReSync.Visible = True
                        End If
                    Next
                Else
                    ResyncToolStripMenuItem.Visible = False
                    tssReSync.Visible = False
                End If



            End If
            If TVSessions.SelectedNodes(0).Nodes Is Nothing Then
                DeleteToolStripMenuItem.Enabled = False
            Else
                DeleteToolStripMenuItem.Enabled = True
            End If
        Catch ex As Exception
            e.Cancel = True
        End Try

    End Sub

    Private Sub TVSessions_NodeMouseClick(sender As Object, e As TreeNodeMouseClickEventArgs) Handles TVSessions.NodeMouseClick
        UpdateDashboard(e.Node)
        ''TVSessions.SelectedNodes(0) = e.Node
        ''UncheckNodes()
        'If TVSessions.SelectedNodes.Count > 1 Then
        '    Dim myRow() As Data.DataRow
        '    myRow = SessionTable.Select("ID = '" & TVSessions.SelectedNodes(0).Name & "'")
        '    If myRow.Length = 1 Then
        '        myRow(0)("TreeFolderOpen") = TVSessions.SelectedNodes(0).IsExpanded
        '    End If
        'End If

    End Sub

    Private Sub LaunchToolStripMenuItem_Click(sender As Object, e As EventArgs) Handles LaunchToolStripMenuItem.Click
        PreLaunchSession()
    End Sub

    Sub PreLaunchSession()
        Dim ContainingWindow As String = String.Empty

        ' Prüfung: Ist Text vorhanden oder ein Element ausgewählt?
        If Not String.IsNullOrWhiteSpace(cbContainWindow.Text) Then
            ' Wenn etwas drin steht (egal ob getippt oder gewählt), nimm den Text
            ContainingWindow = cbContainWindow.Text
        Else
            ' Falls absolut nichts gewählt/geschrieben wurde
            ContainingWindow = ""
        End If

        LaunchSession(TVSessions.SelectedNodes, ContainingWindow)
    End Sub

    Private Sub LaunchToolStripMenuItem_DropDownOpening(sender As Object, e As EventArgs) Handles LaunchToolStripMenuItem.DropDownOpening
        CheckRunningInstances()
    End Sub


    Public Sub CheckRunningInstances()
        ' Der Name der EXE-Datei (ohne .exe)
        Dim processName As String = "Console"

        ' Alle Prozesse mit diesem Namen finden
        'Dim runningProcesses As Process() = Process.GetProcesses
        Dim runningProcesses As Process() = Process.GetProcessesByName(processName)


        LaunchCWToolStripMenuItem.Items.Clear()
        cbContainWindow.Items.Clear()
        QuickLaunch.cbContainingWindow.Items.Clear()

        If Not String.IsNullOrWhiteSpace(My.Settings.ContainingWindow) Then
            ' Split the string back into an array
            Dim itemsArray As String() = My.Settings.ContainingWindow.Split(";"c)

            ' Clear existing items and add the loaded ones
            LaunchCWToolStripMenuItem.Items.AddRange(itemsArray)
            cbContainWindow.Items.AddRange(itemsArray)
            QuickLaunch.cbContainingWindow.Items.AddRange(itemsArray)

        End If
        Dim QLString As String = "Quicklaunch"
        If Not QuickLaunch.cbContainingWindow.Items.Cast(Of String)().Any(Function(s) s.Equals(QLString, StringComparison.OrdinalIgnoreCase)) Then
            QuickLaunch.cbContainingWindow.Items.Add(QLString)
            'QuickLaunch.cbContainingWindow.SelectedItem = QLString
        End If

        Dim index As Integer = QuickLaunch.cbContainingWindow.FindStringExact(QLString)

        If index <> -1 Then
            QuickLaunch.cbContainingWindow.SelectedIndex = index
        End If

        If runningProcesses.Length = 0 Then
            Console.WriteLine("Es laufen keine Instanzen von " & processName)
            Return
        End If

        Console.WriteLine($"Gefundene Instanzen: {runningProcesses.Length}")

        For Each p As Process In runningProcesses
            Try
                ' MainWindowTitle gibt den Text in der Titelleiste des Fensters zurück
                Dim instanceName As String = p.MainWindowTitle

                If String.IsNullOrEmpty(instanceName) Then
                    instanceName = "[Kein Fenstertitel / Hintergrundprozess]"
                End If
                If Not LaunchCWToolStripMenuItem.Items.Cast(Of String)().Any(Function(s) s.Equals(instanceName, StringComparison.OrdinalIgnoreCase)) Then
                    If Not instanceName = QLString Then
                        LaunchCWToolStripMenuItem.Items.Add(instanceName)
                        cbContainWindow.Items.Add(instanceName)
                    End If
                End If
                    If Not QuickLaunch.cbContainingWindow.Items.Cast(Of String)().Any(Function(s) s.Equals(instanceName, StringComparison.OrdinalIgnoreCase)) Then
                    QuickLaunch.cbContainingWindow.Items.Add(instanceName)
                End If

                Console.WriteLine($"ID: {p.Id} - Name/Titel: {instanceName}")
            Catch ex As Exception
                ' Falls ein Prozess gerade beendet wurde oder der Zugriff verweigert wird
                Console.WriteLine($"Fehler beim Lesen von Prozess {p.Id}")
            End Try
        Next
    End Sub

    Private Sub LaunchCWToolStripMenuItem_SelectedIndexChanged(sender As Object, e As EventArgs) Handles LaunchCWToolStripMenuItem.SelectedIndexChanged
        If LaunchCWToolStripMenuItem.SelectedItem Is Nothing Then
        Else
            Console.WriteLine(LaunchCWToolStripMenuItem.SelectedItem)
            LaunchSession(TVSessions.SelectedNodes, LaunchCWToolStripMenuItem.SelectedItem)
            LaunchCWToolStripMenuItem.SelectedItem = Nothing
        End If
    End Sub

    Private Sub LaunchCWToolStripMenuItem_Click(sender As Object, e As KeyEventArgs) Handles LaunchCWToolStripMenuItem.KeyDown
        If e.KeyCode = Keys.Enter Then
            e.SuppressKeyPress = True
            Console.WriteLine(LaunchCWToolStripMenuItem.Text)
            LaunchSession(TVSessions.SelectedNodes, LaunchCWToolStripMenuItem.Text)
            LaunchCWToolStripMenuItem.Text = ""
        End If
    End Sub

    'Sub LaunchSession(ByVal host As String)
    Sub LaunchSession(MultiSessionNodes As CodersLab.Windows.Controls.NodesCollection, ContaingWindow As String)

        Dim SortedArr As New List(Of String)
        For Each node As TreeNode In MultiSessionNodes
            SortedArr.Add(node.Tag)
        Next
        SortedArr.Sort()

        For Each item In SortedArr

            'For Each n As TreeNode In MultiSessionNodes

            Dim SessInf As New SessionInfo
            SessInf = getSessionInfo(item)

            If item.EndsWith(FolderSessionIni) Then 'Folder

            Else
                Dim User, Pass, Mode As String
                If Not SessInf.profile = 0 Then
                    Dim myProfileRow() As Data.DataRow
                    myProfileRow = ProfileTable.Select("ProfileID = '" & SessInf.profile & "'")

                    User = myProfileRow(0)("user")
                    Pass = DecryptString_Aes(myProfileRow(0)("pass"))
                Else
                    User = SessInf.username
                    Pass = SessInf.password
                End If
                Dim UserString As String = ""
                If User <> Nothing Or Not User = "" Then
                    UserString = User
                    If Pass <> Nothing Or Not Pass = "" Then
                        UserString = UserString & ":" & Pass
                    End If
                    If SessInf.protocol = 1 Then 'ssh
                        UserString = " -l " & UserString & " "
                    ElseIf SessInf.protocol = 0 Then 'telnet
                        UserString = " " & UserString & "@"
                    Else 'trmsrv
                        UserString = ""
                    End If
                End If

                If SessInf.interactive = True Then
                    Mode = " "
                    'Mode = " -t "
                    If SessInf.protocol = 2 Then
                        Mode = " -n "
                    End If
                Else
                    Mode = " -n "
                End If


                Dim Sockets As String = SessInf.sockets

                If Not Sockets = "" Then
                    Sockets = "-s """ & Sockets & """ "
                End If

                Dim Hosts, TabName, Porti As String
                Hosts = SessInf.host
                If SessInf.port >= 1 Then
                    Porti = " " & Convert.ToString(SessInf.port)
                Else
                    Porti = ""
                End If
                'Dim ProcRuns As Boolean
                Dim WindowName As String = ContaingWindow
                If WindowName = "" Then
                    WindowName = "ACLI"
                End If

                If SessInf.protocol = 2 Then
                    TabName = Hosts & ":" & Convert.ToString(SessInf.port)
                Else
                    TabName = Hosts
                End If
                'ProcRuns = CheckIfRunning(WindowName)


                If SessInf.protocol = 3 Then 'rdp

                    RDP.Show()
                    If Not SessInf.profile = 0 Then
                        Dim myProfileRow() As Data.DataRow
                        myProfileRow = ProfileTable.Select("ProfileID = '" & SessInf.profile & "'")

                        SessInf.username = myProfileRow(0)("user")
                        SessInf.password = DecryptString_Aes(myProfileRow(0)("pass"))
                    End If
                    RDP.NewSession(SessInf)
                Else
                    Dim pHelp As New ProcessStartInfo
                    pHelp.FileName = "console.exe"
                    Log.Debug("reuse -i """ & WindowName & """ -w """ & WindowName & """ -n " & SessInf.name & " -r """ & Mode & UserString & Sockets & Hosts & Porti & """")
                    Debug.Print("reuse -i """ & WindowName & """ -w """ & WindowName & """ -n " & SessInf.name & " -r """ & Mode & UserString & Sockets & Hosts & Porti & """")
                    pHelp.Arguments = "reuse -i """ & WindowName & """ -w """ & WindowName & """ -n " & SessInf.name & " -r """ & Mode & UserString & Sockets & Hosts & Porti & """"
                    'Debug.Print("-reuse -i " & myRow(0)("name") & " -w " & myRow(0)("name") & " -r -l " & myRow(0)("user") & ":" & myRow(0)("pass") & " " & myRow(0)("host"))
                    'pHelp.Arguments = "-reuse -i " & myRow(0)("name") & " -w " & myRow(0)("name") & " -r -l " & myRow(0)("user") & ":" & myRow(0)("pass") & " " & myRow(0)("host")
                    pHelp.UseShellExecute = True
                    pHelp.WindowStyle = ProcessWindowStyle.Normal
                    Dim proc As Process = Process.Start(pHelp)
                    System.Threading.Thread.Sleep(1000)
                End If



                'Dim pHelp As New ProcessStartInfo
                'pHelp.FileName = "acli.bat"
                'pHelp.Arguments = "-l " & myRow(0)("user") & ":" & myRow(0)("pass") & " " & myRow(0)("host")
                'pHelp.UseShellExecute = True
                'pHelp.WindowStyle = ProcessWindowStyle.Normal
                'Dim proc As Process = Process.Start(pHelp)
                '"%ACLIDIR%\acli.bat" -l admin[:password] 192.168.10.1
                CheckRunningInstances()
            End If
        Next
    End Sub

    Dim p() As Process

    Private Function CheckIfRunning(ByVal ProcName As String) As Boolean
        p = Process.GetProcesses
        For Each prc In p
            Debug.Print("Title:" & prc.MainWindowTitle)
            Debug.Print("Name:" & prc.ProcessName)
        Next

        If p.Count > 0 Then
            ' Process is running
            CheckIfRunning = True
        Else
            ' Process is not running
            CheckIfRunning = False
        End If
        Return CheckIfRunning
    End Function

    Private Sub EditToolStripMenuItem_Click(sender As Object, e As EventArgs) Handles EditToolStripMenuItem.Click, tsmiEditSession.Click
        EditNode()

    End Sub
    Private Function GetCheck(ByVal node As TreeNodeCollection) As List(Of
TreeNode)
        Dim lN As New List(Of TreeNode)
        For Each n As TreeNode In node
            If n.Checked Then lN.Add(n)
            lN.AddRange(GetCheck(n.Nodes))
        Next

        Return lN
    End Function
    Sub EditNode()
        lastSelectedPath = If(TVSessions.SelectedNodes(0) IsNot Nothing, TVSessions.SelectedNodes(0).FullPath, "")
        If TVSessions.SelectedNodes.Count > 1 Then

            SessionEntry.EditMode = SessionEntry.EditModeEnum.MultiEditSession
            SessionEntry.MultiSessionNodes = TVSessions.SelectedNodes
            SessionEntry.Show()

        ElseIf TVSessions.SelectedNodes.Count = 1 Then
            If Not TVSessions.SelectedNodes(0).Tag = SessionsFolder & FolderSessionIni Then

                If isDirectory(TVSessions.SelectedNodes(0).Tag) Then 'Folder

                    SessionEntry.EditSessionOrgName = GetFolderName(TVSessions.SelectedNodes(0).Tag)
                    SessionEntry.EditMode = SessionEntry.EditModeEnum.FolderEdit
                    SessionEntry.EditSessionEntryFile = TVSessions.SelectedNodes(0).Tag
                    SessionEntry.Show()
                Else 'Session
                    SessionEntry.EditSessionOrgName = IO.Path.GetFileName(TVSessions.SelectedNodes(0).Tag).Replace(".ini", "")
                    SessionEntry.EditMode = SessionEntry.EditModeEnum.EditSession
                    SessionEntry.EditSessionEntryFile = TVSessions.SelectedNodes(0).Tag
                    SessionEntry.Show()
                End If
            Else

                SessionEntry.EditSessionOrgName = GetFolderName(TVSessions.SelectedNodes(0).Tag)
                SessionEntry.EditMode = SessionEntry.EditModeEnum.FolderEdit
                'SessionEntry.EditSessionEntryName = TVSessions.SelectedNode.Text
                SessionEntry.EditRootFolder = True
                SessionEntry.EditSessionEntryFile = TVSessions.SelectedNodes(0).Tag
                SessionEntry.Show()
            End If
        Else

        End If
    End Sub

    Private Sub TVSessions_AfterLabelEdit(sender As Object, e As NodeLabelEditEventArgs) Handles TVSessions.AfterLabelEdit
        e.CancelEdit = True ' Switch OFF standard edit-end and set values manuell.

        If IsNothing(TVSessions.SelectedNode) Then Return ' Unknown error - impossible.
        If IsNothing(e.Label) Then Return ' Canceled from user.

        If 1 > e.Label.Length Then ' Set x.Text = F(x.Name)
            TVSessions.SelectedNodes(0).Text = "NodeDefaultText_" + TVSessions.SelectedNodes(0).Name
        Else
            TVSessions.SelectedNodes(0).Text = e.Label ' Same as by "standard edit-end"
        End If
    End Sub

    Private Sub DeleteToolStripMenuItem_Click(sender As Object, e As EventArgs) Handles DeleteToolStripMenuItem.Click, tsmiDeleteSession.Click
        deleteSessionEntry(sender.ToString)
    End Sub


    Sub deleteSessionEntry(ByVal Caller As String)
        Debug.Print("Called By: " & Caller)

        Try
            lastSelectedPath = If(TVSessions.SelectedNodes(0) IsNot Nothing, TVSessions.SelectedNodes(0).FullPath, "")
            If TVSessions.SelectedNodes.Count >= 1 Then
                If MsgBox("Do you realy want to delete the session(s) and/or folder(s)?", MsgBoxStyle.YesNoCancel, "Delete Session(s)/Folder(s)") = MsgBoxResult.Yes Then
                    Console.WriteLine("delete sessions/folders:")
                    For Each node As TreeNode In TVSessions.SelectedNodes
                        Try
                            Console.WriteLine(node.Tag)
                            If Not node.Tag.ToString.EndsWith(FolderSessionIni) Then
                                IO.File.Delete(node.Tag)
                            Else
                                IO.Directory.Delete(Path.GetDirectoryName(node.Tag), True)
                            End If
                        Catch ex As Exception

                        End Try
                    Next
                End If
            End If
            BuildTreeView()
            ExpandLastTagSub()
        Catch ex As Exception
            Debug.Print("no node selected")
        End Try


    End Sub

    'Sub deleteSessionEntry(ByVal Caller As String) 'old pre2.0.0.14
    '    Debug.Print("Called By: " & Caller)
    '    Try
    '        lastSelectedPath = If(TVSessions.SelectedNodes(0) IsNot Nothing, TVSessions.SelectedNodes(0).FullPath, "")
    '    Catch ex As Exception
    '    End Try

    '    Try
    '        If Not TVSessions.SelectedNodes(0).Tag.ToString.EndsWith(FolderSessionIni) Then
    '            If TVSessions.SelectedNodes.Count = 1 Then
    '                If IO.File.Exists(TVSessions.SelectedNodes(0).Tag) Then
    '                    If MsgBox("Do you realy want to delete the session?", MsgBoxStyle.YesNoCancel, "Delete Session") = MsgBoxResult.Yes Then
    '                        IO.File.Delete(TVSessions.SelectedNodes(0).Tag)
    '                    End If
    '                End If
    '            Else
    '                If MsgBox("Do you realy want to delete the selected sessions?", MsgBoxStyle.YesNoCancel, "Delete Sessions") = MsgBoxResult.Yes Then
    '                    For Each node As TreeNode In TVSessions.SelectedNodes
    '                        Try
    '                            IO.File.Delete(node.Tag)
    '                        Catch ex As Exception

    '                        End Try
    '                    Next
    '                End If
    '            End If
    '        Else
    '            'If IO.Directory.Exists(Path.GetDirectoryName(TVSessions.SelectedNodes(0).Tag)) Then
    '            If MsgBox("Do you realy want to delete the folder(s) and all subfolder/sessions?", MsgBoxStyle.YesNoCancel, "Delete Sessions") = MsgBoxResult.Yes Then
    '                For Each node As TreeNode In TVSessions.SelectedNodes
    '                    Try
    '                        IO.Directory.Delete(Path.GetDirectoryName(node.Tag), True)
    '                    Catch ex As Exception

    '                    End Try
    '                Next
    '            End If
    '            'End If
    '        End If
    '        BuildTreeView()
    '        ExpandLastTagSub()
    '    Catch ex As Exception
    '        Debug.Print("no node selected")
    '    End Try


    'End Sub

    Private Sub tsmiProfileManager_Click(sender As Object, e As EventArgs) Handles tsmiProfileManager.Click
        ProfileManager.Show()
    End Sub

    'Private Sub delete_Click(sender As Object, e As EventArgs) Handles DeleteToolStripMenuItem.Click
    '    deleteSessionEntry(sender.ToString)
    'End Sub

    Private Sub editSession_Click(sender As Object, e As EventArgs) Handles EditToolStripMenuItem.Click
        EditNode()
    End Sub

    Private Sub Launch_Click(sender As Object, e As EventArgs) Handles Launch.Click
        PreLaunchSession()
    End Sub

    Public Sub Search()
        Dim filter As String = txtFilter.Text.Trim()
        If filter.Length = 0 Then
            ActiveSearch = False
            BuildTreeView()
            Return
        End If

        ActiveSearch = True
        Dim matchCount As Integer = 0
        TVSessions.BeginUpdate()
        Try
            TVSessions.Nodes.Clear()
            Dim rootNode As New TreeNode("Sessions") With {
                .Name = SessionsFolder & FolderSessionIni,
                .Tag = SessionsFolder & FolderSessionIni,
                .ImageKey = returnIconImageName("folder", True),
                .SelectedImageKey = returnIconImageName("folder", True),
                .ToolTipText = "Sessions"
            }
            BuildSearchTree(New DirectoryInfo(SessionsFolder), rootNode, filter, matchCount)
            TVSessions.Nodes.Add(rootNode)
            rootNode.ExpandAll()
        Finally
            TVSessions.EndUpdate()
        End Try
        tsslFilter.Visible = True
        tsslFilter.Text = "found " & matchCount & " matches"







        'TVSessions.Nodes.Add("0", "Sessions", 0, 0)
        'For Each dr As DataRow In SessionTable.Rows
        '    Debug.Print("TreeNodeParentID:" & dr("TreeNodeParentID"))
        '    Log.Debug("TreeNodeParentID:" & dr("TreeNodeParentID"))
        '    Dim myNode() As TreeNode
        '    myNode = TVSessions.Nodes.Find(dr("TreeNodeParentID"), True)
        '    Log.Debug("TreeNodeType:" & dr("TreeNodeType"))
        '    Debug.Print("TreeNodeType:" & dr("TreeNodeType"))
        '    Debug.Print("ID:" & dr("ID"))
        '    Log.Debug("ID:" & dr("ID"))
        '    Debug.Print("Name:" & dr("name"))
        '    Log.Debug("Name:" & dr("name"))
        '    Try
        '        If dr("TreeNodeType") = 0 Then 'Folder
        '            Dim nNode As New TreeNode
        '            nNode.Tag = dr("ID")
        '            nNode.Text = dr("name")
        '            nNode.ImageIndex = 0
        '            nNode.SelectedImageIndex = 0
        '            nNode.ToolTipText = dr("host")
        '            myNode(0).Nodes.Add(nNode)
        '            'myNode(0).Nodes.Add(dr("ID"), dr("name"), 0, 0)
        '        Else 'Session
        '            If Convert.ToString(dr("name")).ToLower.Contains(txtFilter.Text) Then
        '                Dim nNode As New TreeNode
        '                nNode.Tag = dr("ID")
        '                nNode.Text = dr("name")
        '                nNode.ImageIndex = 1
        '                nNode.SelectedImageIndex = 1
        '                nNode.ToolTipText = dr("host") & "#" & dr("port")
        '                myNode(0).Nodes.Add(nNode)
        '                'myNode(0).Nodes.Add(dr("ID"), dr("name"), 1, 1)
        '            End If
        '        End If

        '    Catch ex As Exception
        '        Log.Error("searchbar: " & ex.Message)
        '    End Try
        'Next



        'TVSessions.TreeViewNodeSorter = New Level0NodeSorter
        'TVSessions.ExpandAll()
        'ColorNodes(txtFilter.Text.ToUpper)
        'tsslFilter.Visible = True
        'tsslFilter.Text = "found " & Convert.ToInt32(matchedNodes.Count / 2) & " matches" ' out of " & Convert.ToInt32(matchedNodes.Count + unmatchedNodes.Count)
        'TVSessions.Sort()
        'The filtered tree is already expanded without triggering lazy disk reloads.
    End Sub

    Private Function BuildSearchTree(directory As DirectoryInfo, parentNode As TreeNode,
                                     filter As String, ByRef matchCount As Integer) As Boolean
        Dim hasMatches As Boolean = False
        Try
            For Each childDirectory In directory.EnumerateDirectories()
                Dim folderMatches = childDirectory.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0
                Dim folderNode As New TreeNode(childDirectory.Name) With {
                    .Name = childDirectory.FullName & FolderSessionIni,
                    .Tag = childDirectory.FullName & FolderSessionIni,
                    .ImageKey = returnIconImageName("folder", True),
                    .SelectedImageKey = returnIconImageName("folder", True),
                    .ToolTipText = childDirectory.Name
                }
                Dim childMatches = BuildSearchTree(childDirectory, folderNode, filter, matchCount)
                If folderMatches OrElse childMatches Then
                    If folderMatches Then
                        folderNode.BackColor = ThemeManager.MatchBackColor
                        folderNode.ForeColor = ThemeManager.MatchForeColor
                        matchCount += 1
                    End If
                    parentNode.Nodes.Add(folderNode)
                    hasMatches = True
                End If
            Next

            For Each fileItem In directory.EnumerateFiles("*.ini", SearchOption.TopDirectoryOnly)
                If fileItem.Name.Equals("__FolderData__.ini", StringComparison.OrdinalIgnoreCase) Then Continue For
                Dim session As SessionInfo = Nothing
                If Not searchInfoCache.TryGetValue(fileItem.FullName, session) Then
                    session = ReadSearchSessionInfo(fileItem.FullName)
                    searchInfoCache(fileItem.FullName) = session
                End If
                Dim sessionName = If(session.name, String.Empty)
                Dim sessionHost = If(session.host, String.Empty)
                If sessionName.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0 AndAlso
                   sessionHost.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0 AndAlso
                   fileItem.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0 Then Continue For

                Dim sessionNode As New TreeNode(sessionName) With {
                    .Name = fileItem.FullName,
                    .Tag = fileItem.FullName,
                    .ToolTipText = sessionHost & "#" & session.port,
                    .BackColor = ThemeManager.MatchBackColor,
                    .ForeColor = ThemeManager.MatchForeColor
                }
                Dim protocolName As String = Nothing
                Select Case session.protocol
                    Case 0 : protocolName = "telnet"
                    Case 1 : protocolName = "ssh"
                    Case 2 : protocolName = "trmsrv"
                    Case 3 : protocolName = "rdp"
                End Select
                If protocolName IsNot Nothing Then
                    sessionNode.ImageKey = returnIconImageName(protocolName, True)
                    sessionNode.SelectedImageKey = sessionNode.ImageKey
                End If
                parentNode.Nodes.Add(sessionNode)
                matchCount += 1
                hasMatches = True
            Next
        Catch ex As UnauthorizedAccessException
            Log.Warn("Search cannot access " & directory.FullName & ": " & ex.Message)
        Catch ex As IOException
            Log.Warn("Search cannot read " & directory.FullName & ": " & ex.Message)
        End Try
        Return hasMatches
    End Function

    Private Function ReadSearchSessionInfo(fileName As String) As SessionInfo
        Dim session As New SessionInfo With {.name = Path.GetFileNameWithoutExtension(fileName)}
        For Each line In File.ReadLines(fileName)
            Dim separator = line.IndexOf("="c)
            If separator <= 0 Then Continue For
            Dim key = line.Substring(0, separator).Trim().ToLowerInvariant()
            Dim value = line.Substring(separator + 1).Trim()
            Select Case key
                Case "name" : session.name = value
                Case "host" : session.host = value
                Case "port"
                    Dim port As Integer
                    If Integer.TryParse(value, port) Then session.port = port
                Case "protocol"
                    Dim protocol As Integer
                    If Integer.TryParse(value, protocol) Then session.protocol = protocol
            End Select
        Next
        Return session
    End Function

    Public Sub WarmSearchCacheAsync()
        searchInfoCache.Clear()
        searchCacheGeneration += 1
        Dim generation = searchCacheGeneration
        Dim root = SessionsFolder
        If String.IsNullOrEmpty(root) OrElse Not Directory.Exists(root) Then Return

        Task.Run(Sub()
                     Try
                         For Each fileName In Directory.EnumerateFiles(root, "*.ini", SearchOption.AllDirectories)
                             If generation <> searchCacheGeneration Then Return
                             If Path.GetFileName(fileName).Equals("__FolderData__.ini", StringComparison.OrdinalIgnoreCase) Then Continue For
                             searchInfoCache(fileName) = ReadSearchSessionInfo(fileName)
                         Next
                     Catch ex As IOException
                         Log.Warn("Search index could not be completed: " & ex.Message)
                     Catch ex As UnauthorizedAccessException
                         Log.Warn("Search index access denied: " & ex.Message)
                     End Try
                 End Sub)
    End Sub



    Dim matchedNodes As List(Of TreeNode) = New List(Of TreeNode)
    Dim unmatchedNodes As List(Of TreeNode) = New List(Of TreeNode)
    Private Sub ColorNodes(ByVal Filter As String)
        matchedNodes.Clear()
        unmatchedNodes.Clear()
        If Not String.IsNullOrEmpty(Filter) Then
            TVSessions.BeginUpdate()
            For Each node As TreeNode In TVSessions.Nodes
                FindRecursive(node, Filter)
            Next
            TVSessions.EndUpdate()

        End If
        For Each match In matchedNodes
            match.BackColor = Color.Yellow
            match.EnsureVisible()
        Next
        For Each match In unmatchedNodes
            match.BackColor = TVSessions.BackColor
        Next

    End Sub
    Private Sub FindRecursive(treeNode As TreeNode, ByVal Filter As String)
        treeNode.BackColor = Color.White
        If treeNode.Text.ToUpper.Contains(Filter) Then
            matchedNodes.Add(treeNode)
        Else
            unmatchedNodes.Add(treeNode)
        End If

        'If treeNode.Nodes.Count = 0 Then
        '    Debug.Print(treeNode.Text)
        '    TVSessions.Nodes.Remove(treeNode)
        'Else
        For Each node As TreeNode In treeNode.Nodes
            ' Try
            If node.Text.ToUpper.Contains(Filter) Then
                matchedNodes.Add(node)
            Else
                unmatchedNodes.Add(node)
            End If
            FindRecursive(node, Filter)
            'Catch ex As Exception
            'Debug.Print("ERROR: node filter: " & ex.Message)
            'End Try

        Next
        'End If
    End Sub

    Private Sub btFilter_Click(sender As Object, e As EventArgs) Handles btFilter.Click
        txtFilter.Text = ""
        ActiveSearch = False
        'TVSessions.CollapseAll()
        BuildTreeView()

        tsslFilter.Visible = False
    End Sub

    Private Sub tsmiSecureCRT_Click(sender As Object, e As EventArgs) Handles tsmiSecureCRT.Click
        Import_SecureCRT()
    End Sub

    Sub Import_SecureCRT()
        Dim fbd As New FolderBrowserDialog
        If fbd.ShowDialog = DialogResult.OK Then
            'Create RootNode for SecureCRT
            ImportCRTSesions(fbd.SelectedPath)

            For Each tn As TreeNode In TVSessions.Nodes
                tn.Expand()
            Next
        End If
    End Sub

    Private Sub tsmiNewSession_Click_1(sender As Object, e As EventArgs) Handles tsmiNewSession.Click
        CreateNewSession()
    End Sub

    Private Sub tsbtUpdate_Click(sender As Object, e As EventArgs) Handles tsbtUpdate.Click
        CheckforUpdate()
    End Sub
    Sub CheckforUpdate()
        AutoUpdater.ShowSkipButton = False
        'AutoUpdater.Start("https://www.xiosoft.net/downloads/ACLISessionMgr/ACLISessionMgr.update")
        AutoUpdater.Start("https://github.com/marlon82/ACLI-Session-Manager/releases/latest/download/ACLISessionMgr.update")
    End Sub

    Private Sub TVSessions_NodeMouseDoubleClick(sender As Object, e As TreeNodeMouseClickEventArgs) Handles TVSessions.NodeMouseDoubleClick
        If e.Button = MouseButtons.Left Then
            UncheckNodes()
            e.Node.Checked = True

            If My.Settings.DoubleClickAction = "launch" Then PreLaunchSession() Else EditNode()

        End If
    End Sub

    Sub UncheckNodes()
        For Each node As TreeNode In TVSessions.Nodes
            node.Checked = False
            CheckChildren(node, False)
        Next
    End Sub

    Private Sub CheckChildren(rootNode As TreeNode, isChecked As Boolean)
        For Each node As TreeNode In rootNode.Nodes
            node.Checked = isChecked
        Next
    End Sub

    Private Sub TVSessions_AfterCollapse(sender As Object, e As TreeViewEventArgs) Handles TVSessions.AfterCollapse
        If ActiveSearch = False Then
            e.Node.Nodes.Clear()
            e.Node.Nodes.Add("*EMPTY*")
        End If
    End Sub

    Private Sub TVSessions_BeforeExpand(sender As Object, e As TreeViewCancelEventArgs) Handles TVSessions.BeforeExpand
        If ActiveSearch Then Return
        addChildNodes(e.Node, e.Node.Tag.ToString)
        LastExpandedTag = e.Node.Tag.ToString
        selectedLastNodeFolder = e.Node
    End Sub



    Sub addChildNodes(tn As TreeNode, FolderName As String)
        tn.Nodes.Clear()
        FolderName = IO.Path.GetDirectoryName(FolderName)
        Dim inspectDirectoryInfo As IO.DirectoryInfo = New IO.DirectoryInfo(FolderName)

        For Each directoryInfoItem As IO.DirectoryInfo In inspectDirectoryInfo.GetDirectories

            Dim NewFolderNode As New TreeNode
            NewFolderNode.Name = directoryInfoItem.Name
            'Debug.Print("TreeNodeType: Folder")
            'Debug.Print("Tag:" & directoryInfoItem.FullName)
            'Debug.Print("Name:" & directoryInfoItem.Name)
            Log.Debug("TreeNodeType: Folder")
            Log.Debug("Tag:" & directoryInfoItem.FullName)
            Log.Debug("Name:" & directoryInfoItem.Name)
            NewFolderNode.Name = directoryInfoItem.FullName & FolderSessionIni
            NewFolderNode.Tag = directoryInfoItem.FullName & FolderSessionIni
            NewFolderNode.Text = directoryInfoItem.Name


            NewFolderNode.ImageKey = returnIconImageName("folder", True)
            NewFolderNode.SelectedImageKey = returnIconImageName("folder", True)
            'NewFolderNode.ImageIndex = returnIconImageName("folder", False)
            'NewFolderNode.SelectedImageIndex = returnIconImageName("folder", False)
            NewFolderNode.Nodes.Add("*EMPTY*")
            NewFolderNode.ToolTipText = directoryInfoItem.Name

            If ActiveSearch = True Then
                If directoryInfoItem.Name.Contains(txtFilter.Text) Then
                    NewFolderNode.BackColor = Color.Yellow
                End If
            End If

            tn.Nodes.Add(NewFolderNode)


        Next

        For Each fileItem As String In IO.Directory.GetFiles(FolderName, "*.ini", IO.SearchOption.TopDirectoryOnly)
            'For Each fileItem As IO.FileInfo In inspectDirectoryInfo.GetFiles
            If Not IO.Path.GetFileName(fileItem) = "__FolderData__.ini" Then

                Dim newNode As New TreeNode
                Dim SessInf As New SessionInfo
                SessInf = getSessionInfo(fileItem)

                'Debug.Print("TreeNodeType: File")
                'Debug.Print("Tag:" & fileItem)
                'Debug.Print("Name:" & IO.Path.GetFileName(fileItem))
                Log.Debug("TreeNodeType: File")
                Log.Debug("Tag:" & fileItem)
                Log.Debug("Name:" & IO.Path.GetFileName(fileItem))
                newNode.Name = fileItem
                newNode.Tag = fileItem
                newNode.Text = SessInf.name



                Select Case SessInf.protocol
                    Case 0
                        newNode.ImageKey = returnIconImageName("telnet", True)
                        newNode.SelectedImageKey = returnIconImageName("telnet", True)
                        newNode.ImageIndex = returnIconImageName("telnet", False)
                        newNode.SelectedImageIndex = returnIconImageName("telnet", False)
                    Case 1
                        newNode.ImageKey = returnIconImageName("ssh", True)
                        newNode.SelectedImageKey = returnIconImageName("ssh", True)
                        newNode.ImageIndex = returnIconImageName("ssh", False)
                        newNode.SelectedImageIndex = returnIconImageName("ssh", False)
                    Case 2
                        newNode.ImageKey = returnIconImageName("trmsrv", True)
                        newNode.SelectedImageKey = returnIconImageName("trmsrv", True)
                        newNode.ImageIndex = returnIconImageName("trmsrv", False)
                        newNode.SelectedImageIndex = returnIconImageName("trmsrv", False)
                    Case 3
                        newNode.ImageKey = returnIconImageName("rdp", True)
                        newNode.SelectedImageKey = returnIconImageName("rdp", True)
                        newNode.ImageIndex = returnIconImageName("rdp", False)
                        newNode.SelectedImageIndex = returnIconImageName("rdp", False)
                End Select
                newNode.ToolTipText = SessInf.host & "#" & SessInf.port

                If ActiveSearch = True Then
                    If newNode.Name.Contains(txtFilter.Text) Or SessInf.host.Contains(txtFilter.Text) Then
                        newNode.BackColor = Color.Yellow
                        tn.Nodes.Add(newNode)
                    End If
                Else
                    tn.Nodes.Add(newNode)
                End If

            End If
        Next


    End Sub

    Function returnIconImageName(ByVal method As String, ByVal asString As Boolean) As String
        Dim ImageName As String = ""
        Dim ImageID As Integer = 0

        Select Case method
            Case "folder" 'telnet
                ImageName = "folder_icon.png"
                ImageID = 0
            Case "telnet"
                ImageName = "computer_icon.png"
                ImageID = 1
            Case "ssh"
                ImageName = "ssh.png"
                ImageID = 2
            Case "trmsrv"
                ImageName = "tablet_icon.png"
                ImageID = 3
            Case "rdp"
                ImageName = "rdp.png"
                ImageID = 4
            Case "new"
                ImageName = "ssh.png"
                ImageID = 2
        End Select
        Select Case asString
            Case True
                Return ImageName
            Case False
                Return ImageID
        End Select
    End Function


    Private Sub CloneToolStripMenuItem_Click(sender As Object, e As EventArgs) Handles CloneToolStripMenuItem.Click
        CloneSession()
    End Sub


    Private Sub tsmiXIQ_Click(sender As Object, e As EventArgs) Handles tsmiXIQ.Click
        XIQ_SE_import.ShowDialog()
    End Sub
    Private previousNode As TreeNode = Nothing

    Private Sub tsmiSettings_Click(sender As Object, e As EventArgs) Handles tsmiSettings.Click
        SettingsFrm.Show()
    End Sub

    Private Sub DarkModeToolStripMenuItem_Click(sender As Object, e As EventArgs) Handles DarkModeToolStripMenuItem.Click
        ThemeManager.IsDarkMode = DarkModeToolStripMenuItem.Checked
        ThemeManager.ApplyToOpenForms()
        ThemeManager.ApplyToolStrip(cmsSessions, ThemeManager.IsDarkMode)
    End Sub

    Private Sub tsbtQuickConnect_Click(sender As Object, e As EventArgs) Handles tsbtQuickConnect.Click
        CheckRunningInstances()
        QuickLaunch.Show()
    End Sub

    Private Sub txtFilter_KeyDown(sender As Object, e As KeyEventArgs) Handles txtFilter.KeyDown
        If e.KeyCode = Keys.Enter Then
            Search()
        End If
    End Sub

    Private Sub AboutToolStripMenuItem_Click(sender As Object, e As EventArgs) Handles AboutToolStripMenuItem.Click
        AboutBox1.Show()
    End Sub

    Private Sub ToolStripButton1_Click(sender As Object, e As EventArgs) Handles ToolStripButton1.Click
        SerialLaunch.Show()
    End Sub

    Private Sub PingToolStripMenuItem_Click(sender As Object, e As EventArgs) Handles PingToolStripMenuItem.Click
        PingDevice(TVSessions.SelectedNodes)
    End Sub

    Sub PingDevice(MultiSessionNodes As CodersLab.Windows.Controls.NodesCollection)

        Dim SortedArr As New List(Of String)
        For Each node As TreeNode In MultiSessionNodes
            SortedArr.Add(node.Tag)
        Next
        SortedArr.Sort()

        For Each item In SortedArr

            'For Each n As TreeNode In MultiSessionNodes

            Dim SessInf As New SessionInfo
            SessInf = getSessionInfo(item)

            If item.EndsWith(FolderSessionIni) Then 'Folder

            Else
                If My.Computer.Network.Ping(SessInf.host, 1000) Then
                    MsgBox("Device " & SessInf.host & " pinged successfully.")
                Else
                    MsgBox("Ping request timed out on " & SessInf.host)
                End If
            End If
        Next
    End Sub

    Private Sub HttpsToolStripMenuItem_Click(sender As Object, e As EventArgs) Handles HttpsToolStripMenuItem.Click
        BrowseDevice(TVSessions.SelectedNodes)
    End Sub

    Sub BrowseDevice(MultiSessionNodes As CodersLab.Windows.Controls.NodesCollection)

        Dim SortedArr As New List(Of String)
        For Each node As TreeNode In MultiSessionNodes
            SortedArr.Add(node.Tag)
        Next
        SortedArr.Sort()

        For Each item In SortedArr

            'For Each n As TreeNode In MultiSessionNodes

            Dim SessInf As New SessionInfo
            SessInf = getSessionInfo(item)

            If item.EndsWith(FolderSessionIni) Then 'Folder

            Else
                Dim browser As New ProcessStartInfo("https://" & SessInf.host)
                Process.Start(browser)
            End If
        Next
    End Sub

    Private Sub ResyncToolStripMenuItem_Click(sender As Object, e As EventArgs) Handles ResyncToolStripMenuItem.Click

        Dim logins As List(Of SecureXIQSEStorage.LoginData) = SecureXIQSEStorage.LoadLoginData(XIQSESecureStorageFile)

        If logins.Count > 0 Then
            For Each login In logins
                If login.Path = TVSessions.SelectedNodes(0).Text Then

                    XIQInput.XMCServer = "https://" & login.IP & ":8443"
                    XIQInput.XMCIP = login.IP
                    XIQInput.XMCUser = login.User
                    XIQInput.XMCPassword = login.Password
                    XIQInput.NewFolderName = login.Path
                    XIQInput.SessionCreds = login.SessionCreds
                    XIQInput.SessionUser = login.SessionUser
                    XIQInput.SessionPassword = login.SessionPassword
                    XIQInput.ImportProfiles = login.ImportProfiles
                    XIQInput.SaveXIQSECreds = My.Settings.SaveXIQSECreds

                    bgwXIQSEImport.RunWorkerAsync()
                End If
            Next
        Else
        End If

    End Sub

    Private Sub ExpandAllToolStripMenuItem_Click(sender As Object, e As EventArgs) Handles ExpandAllToolStripMenuItem.Click
        TVSessions.SelectedNodes(0).ExpandAll()
    End Sub

    Private Sub CollapseAllToolStripMenuItem_Click(sender As Object, e As EventArgs) Handles CollapseAllToolStripMenuItem.Click
        TVSessions.SelectedNodes(0).Collapse()
    End Sub

    Dim lastSelectedPath As String
    Private Sub PathToolStripMenuItem_Click(sender As Object, e As EventArgs) Handles PathToolStripMenuItem.Click
        Dim fullPath As String = TVSessions.SelectedNodes(0).FullPath
        Console.WriteLine($"Pfad des Nodes: {fullPath}")
        Dim parentNode As TreeNode = TVSessions.SelectedNodes(0).Parent

        If parentNode IsNot Nothing Then
            Console.WriteLine($"Übergeordneter Node: {parentNode.Text}")
        Else
            Console.WriteLine("Dieser Node ist bereits die oberste Ebene.")
        End If
        lastSelectedPath = If(TVSessions.SelectedNodes(0) IsNot Nothing, TVSessions.SelectedNodes(0).FullPath, "")
    End Sub

    Sub ExpandPathStepByStep(treeView As TreeView, path As String)
        If String.IsNullOrEmpty(path) Then Return ' Falls kein Pfad vorhanden ist, abbrechen

        Dim pathParts As String() = path.Split("\"c) ' Trenne den Pfad in einzelne Namen
        Dim currentNodes As TreeNodeCollection = treeView.Nodes
        Dim currentNode As TreeNode = Nothing

        ' Gehe Schritt für Schritt durch die Nodes
        For Each part As String In pathParts
            currentNode = FindNodeByName(currentNodes, part)

            If currentNode Is Nothing Then Exit For ' Falls ein Teil fehlt, abbrechen

            currentNode.Expand() ' Node expandieren
            treeView.SelectedNode = currentNode ' Node als ausgewählt setzen

            currentNodes = currentNode.Nodes ' Gehe eine Ebene tiefer
            System.Threading.Thread.Sleep(200) ' Kurze Verzögerung (optional)
        Next

        ' Falls am Ende ein gültiger Node gefunden wurde, diesen selektieren
        If currentNode IsNot Nothing Then
            treeView.SelectedNode = currentNode
            Console.WriteLine($"Node '{currentNode.FullPath}' wurde vollständig expandiert.")
        Else
            Console.WriteLine("Node konnte nicht gefunden werden.")
        End If
    End Sub

    Function FindNodeByName(nodes As TreeNodeCollection, name As String) As TreeNode
        For Each node As TreeNode In nodes
            If node.Text = name Then
                Return node
            End If
        Next
        Return Nothing
    End Function

    Private Sub RestorePathToolStripMenuItem_Click(sender As Object, e As EventArgs) Handles RestorePathToolStripMenuItem.Click
        ExpandPathStepByStep(TVSessions, lastSelectedPath) 'LastExpandedTag
    End Sub

    Private Sub XIQSEProfileManagerToolStripMenuItem_Click(sender As Object, e As EventArgs) Handles XIQSEProfileManagerToolStripMenuItem.Click
        XIQ_SE_ProfileManager.Show()
    End Sub

    Private Sub TimerXIQSEResyncInfo_Tick(sender As Object, e As EventArgs) Handles TimerXIQSEResyncInfo.Tick
        tsslSync.Text = ""
        tsslSync.Visible = False
        TimerXIQSEResyncInfo.Stop()
    End Sub

    Sub UpdateStatusStrip(message As String)
        tsslSync.Text = message
        tsslSync.Visible = True
        TimerXIQSEResyncInfo.Start()
    End Sub

#Region "TreeView"

#End Region
End Class
