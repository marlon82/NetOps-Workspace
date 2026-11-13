<Global.Microsoft.VisualBasic.CompilerServices.DesignerGenerated()>
Partial Class QuickLaunch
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
        Dim resources As System.ComponentModel.ComponentResourceManager = New System.ComponentModel.ComponentResourceManager(GetType(QuickLaunch))
        Me.btCancel = New System.Windows.Forms.Button()
        Me.btConnect = New System.Windows.Forms.Button()
        Me.cbxProfile = New System.Windows.Forms.ComboBox()
        Me.nupPort = New System.Windows.Forms.NumericUpDown()
        Me.cbxProtocol = New System.Windows.Forms.ComboBox()
        Me.txtpassword = New System.Windows.Forms.TextBox()
        Me.txtuser = New System.Windows.Forms.TextBox()
        Me.txtHost = New System.Windows.Forms.TextBox()
        Me.Label3 = New System.Windows.Forms.Label()
        Me.Label6 = New System.Windows.Forms.Label()
        Me.Label5 = New System.Windows.Forms.Label()
        Me.Label4 = New System.Windows.Forms.Label()
        Me.Label2 = New System.Windows.Forms.Label()
        Me.Host = New System.Windows.Forms.Label()
        Me.Label1 = New System.Windows.Forms.Label()
        Me.Label7 = New System.Windows.Forms.Label()
        Me.rbInteractive = New System.Windows.Forms.RadioButton()
        Me.rbTransparent = New System.Windows.Forms.RadioButton()
        Me.cbKeepWindowOpen = New System.Windows.Forms.CheckBox()
        Me.Label8 = New System.Windows.Forms.Label()
        Me.txtSockets = New System.Windows.Forms.TextBox()
        Me.cbContainingWindow = New System.Windows.Forms.ComboBox()
        CType(Me.nupPort, System.ComponentModel.ISupportInitialize).BeginInit()
        Me.SuspendLayout()
        '
        'btCancel
        '
        Me.btCancel.Location = New System.Drawing.Point(300, 270)
        Me.btCancel.Margin = New System.Windows.Forms.Padding(4, 4, 4, 4)
        Me.btCancel.Name = "btCancel"
        Me.btCancel.Size = New System.Drawing.Size(100, 28)
        Me.btCancel.TabIndex = 9
        Me.btCancel.Text = "cancel"
        Me.btCancel.UseVisualStyleBackColor = True
        '
        'btConnect
        '
        Me.btConnect.Location = New System.Drawing.Point(192, 270)
        Me.btConnect.Margin = New System.Windows.Forms.Padding(4, 4, 4, 4)
        Me.btConnect.Name = "btConnect"
        Me.btConnect.Size = New System.Drawing.Size(100, 28)
        Me.btConnect.TabIndex = 12
        Me.btConnect.Text = "connect"
        Me.btConnect.UseVisualStyleBackColor = True
        '
        'cbxProfile
        '
        Me.cbxProfile.FormattingEnabled = True
        Me.cbxProfile.Location = New System.Drawing.Point(93, 80)
        Me.cbxProfile.Margin = New System.Windows.Forms.Padding(4, 4, 4, 4)
        Me.cbxProfile.Name = "cbxProfile"
        Me.cbxProfile.Size = New System.Drawing.Size(305, 24)
        Me.cbxProfile.TabIndex = 4
        '
        'nupPort
        '
        Me.nupPort.Location = New System.Drawing.Point(307, 47)
        Me.nupPort.Margin = New System.Windows.Forms.Padding(4, 4, 4, 4)
        Me.nupPort.Maximum = New Decimal(New Integer() {65535, 0, 0, 0})
        Me.nupPort.Minimum = New Decimal(New Integer() {1, 0, 0, 0})
        Me.nupPort.Name = "nupPort"
        Me.nupPort.Size = New System.Drawing.Size(93, 22)
        Me.nupPort.TabIndex = 3
        Me.nupPort.Value = New Decimal(New Integer() {1, 0, 0, 0})
        '
        'cbxProtocol
        '
        Me.cbxProtocol.FormattingEnabled = True
        Me.cbxProtocol.Location = New System.Drawing.Point(93, 48)
        Me.cbxProtocol.Margin = New System.Windows.Forms.Padding(4, 4, 4, 4)
        Me.cbxProtocol.Name = "cbxProtocol"
        Me.cbxProtocol.Size = New System.Drawing.Size(160, 24)
        Me.cbxProtocol.TabIndex = 2
        '
        'txtpassword
        '
        Me.txtpassword.Location = New System.Drawing.Point(93, 145)
        Me.txtpassword.Margin = New System.Windows.Forms.Padding(4, 4, 4, 4)
        Me.txtpassword.Name = "txtpassword"
        Me.txtpassword.PasswordChar = Global.Microsoft.VisualBasic.ChrW(42)
        Me.txtpassword.Size = New System.Drawing.Size(305, 22)
        Me.txtpassword.TabIndex = 6
        '
        'txtuser
        '
        Me.txtuser.Location = New System.Drawing.Point(93, 113)
        Me.txtuser.Margin = New System.Windows.Forms.Padding(4, 4, 4, 4)
        Me.txtuser.Name = "txtuser"
        Me.txtuser.Size = New System.Drawing.Size(305, 22)
        Me.txtuser.TabIndex = 5
        '
        'txtHost
        '
        Me.txtHost.Location = New System.Drawing.Point(93, 15)
        Me.txtHost.Margin = New System.Windows.Forms.Padding(4, 4, 4, 4)
        Me.txtHost.Name = "txtHost"
        Me.txtHost.Size = New System.Drawing.Size(305, 22)
        Me.txtHost.TabIndex = 1
        '
        'Label3
        '
        Me.Label3.AutoSize = True
        Me.Label3.Location = New System.Drawing.Point(263, 52)
        Me.Label3.Margin = New System.Windows.Forms.Padding(4, 0, 4, 0)
        Me.Label3.Name = "Label3"
        Me.Label3.Size = New System.Drawing.Size(31, 16)
        Me.Label3.TabIndex = 8
        Me.Label3.Text = "Port"
        '
        'Label6
        '
        Me.Label6.AutoSize = True
        Me.Label6.Location = New System.Drawing.Point(15, 149)
        Me.Label6.Margin = New System.Windows.Forms.Padding(4, 0, 4, 0)
        Me.Label6.Name = "Label6"
        Me.Label6.Size = New System.Drawing.Size(67, 16)
        Me.Label6.TabIndex = 9
        Me.Label6.Text = "Password"
        '
        'Label5
        '
        Me.Label5.AutoSize = True
        Me.Label5.Location = New System.Drawing.Point(15, 117)
        Me.Label5.Margin = New System.Windows.Forms.Padding(4, 0, 4, 0)
        Me.Label5.Name = "Label5"
        Me.Label5.Size = New System.Drawing.Size(36, 16)
        Me.Label5.TabIndex = 10
        Me.Label5.Text = "User"
        '
        'Label4
        '
        Me.Label4.AutoSize = True
        Me.Label4.Location = New System.Drawing.Point(15, 84)
        Me.Label4.Margin = New System.Windows.Forms.Padding(4, 0, 4, 0)
        Me.Label4.Name = "Label4"
        Me.Label4.Size = New System.Drawing.Size(45, 16)
        Me.Label4.TabIndex = 11
        Me.Label4.Text = "Profile"
        '
        'Label2
        '
        Me.Label2.AutoSize = True
        Me.Label2.Location = New System.Drawing.Point(15, 52)
        Me.Label2.Margin = New System.Windows.Forms.Padding(4, 0, 4, 0)
        Me.Label2.Name = "Label2"
        Me.Label2.Size = New System.Drawing.Size(57, 16)
        Me.Label2.TabIndex = 12
        Me.Label2.Text = "Protocol"
        '
        'Host
        '
        Me.Host.AutoSize = True
        Me.Host.Location = New System.Drawing.Point(15, 18)
        Me.Host.Margin = New System.Windows.Forms.Padding(4, 0, 4, 0)
        Me.Host.Name = "Host"
        Me.Host.Size = New System.Drawing.Size(35, 16)
        Me.Host.TabIndex = 13
        Me.Host.Text = "Host"
        '
        'Label1
        '
        Me.Label1.AutoSize = True
        Me.Label1.Location = New System.Drawing.Point(15, 213)
        Me.Label1.Margin = New System.Windows.Forms.Padding(4, 0, 4, 0)
        Me.Label1.Name = "Label1"
        Me.Label1.Size = New System.Drawing.Size(115, 16)
        Me.Label1.TabIndex = 9
        Me.Label1.Text = "containing window"
        '
        'Label7
        '
        Me.Label7.AutoSize = True
        Me.Label7.Location = New System.Drawing.Point(15, 245)
        Me.Label7.Margin = New System.Windows.Forms.Padding(4, 0, 4, 0)
        Me.Label7.Name = "Label7"
        Me.Label7.Size = New System.Drawing.Size(42, 16)
        Me.Label7.TabIndex = 9
        Me.Label7.Text = "mode"
        '
        'rbInteractive
        '
        Me.rbInteractive.AutoSize = True
        Me.rbInteractive.Checked = True
        Me.rbInteractive.Location = New System.Drawing.Point(152, 242)
        Me.rbInteractive.Margin = New System.Windows.Forms.Padding(4, 4, 4, 4)
        Me.rbInteractive.Name = "rbInteractive"
        Me.rbInteractive.Size = New System.Drawing.Size(89, 20)
        Me.rbInteractive.TabIndex = 9
        Me.rbInteractive.TabStop = True
        Me.rbInteractive.Text = "Interactive"
        Me.rbInteractive.UseVisualStyleBackColor = True
        '
        'rbTransparent
        '
        Me.rbTransparent.AutoSize = True
        Me.rbTransparent.Location = New System.Drawing.Point(300, 241)
        Me.rbTransparent.Margin = New System.Windows.Forms.Padding(4, 4, 4, 4)
        Me.rbTransparent.Name = "rbTransparent"
        Me.rbTransparent.Size = New System.Drawing.Size(101, 20)
        Me.rbTransparent.TabIndex = 10
        Me.rbTransparent.Text = "Transparent"
        Me.rbTransparent.UseVisualStyleBackColor = True
        '
        'cbKeepWindowOpen
        '
        Me.cbKeepWindowOpen.AutoSize = True
        Me.cbKeepWindowOpen.Location = New System.Drawing.Point(19, 277)
        Me.cbKeepWindowOpen.Margin = New System.Windows.Forms.Padding(4, 4, 4, 4)
        Me.cbKeepWindowOpen.Name = "cbKeepWindowOpen"
        Me.cbKeepWindowOpen.Size = New System.Drawing.Size(141, 20)
        Me.cbKeepWindowOpen.TabIndex = 11
        Me.cbKeepWindowOpen.Text = "keep window open"
        Me.cbKeepWindowOpen.UseVisualStyleBackColor = True
        '
        'Label8
        '
        Me.Label8.AutoSize = True
        Me.Label8.Location = New System.Drawing.Point(16, 181)
        Me.Label8.Margin = New System.Windows.Forms.Padding(4, 0, 4, 0)
        Me.Label8.Name = "Label8"
        Me.Label8.Size = New System.Drawing.Size(56, 16)
        Me.Label8.TabIndex = 9
        Me.Label8.Text = "Sockets"
        '
        'txtSockets
        '
        Me.txtSockets.Location = New System.Drawing.Point(93, 177)
        Me.txtSockets.Margin = New System.Windows.Forms.Padding(4, 4, 4, 4)
        Me.txtSockets.Name = "txtSockets"
        Me.txtSockets.Size = New System.Drawing.Size(305, 22)
        Me.txtSockets.TabIndex = 7
        '
        'cbContainingWindow
        '
        Me.cbContainingWindow.FormattingEnabled = True
        Me.cbContainingWindow.Location = New System.Drawing.Point(137, 210)
        Me.cbContainingWindow.Name = "cbContainingWindow"
        Me.cbContainingWindow.Size = New System.Drawing.Size(261, 24)
        Me.cbContainingWindow.Sorted = True
        Me.cbContainingWindow.TabIndex = 14
        '
        'QuickLaunch
        '
        Me.AutoScaleDimensions = New System.Drawing.SizeF(8.0!, 16.0!)
        Me.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font
        Me.ClientSize = New System.Drawing.Size(424, 311)
        Me.Controls.Add(Me.cbContainingWindow)
        Me.Controls.Add(Me.cbKeepWindowOpen)
        Me.Controls.Add(Me.rbTransparent)
        Me.Controls.Add(Me.rbInteractive)
        Me.Controls.Add(Me.cbxProfile)
        Me.Controls.Add(Me.nupPort)
        Me.Controls.Add(Me.cbxProtocol)
        Me.Controls.Add(Me.txtSockets)
        Me.Controls.Add(Me.txtpassword)
        Me.Controls.Add(Me.txtuser)
        Me.Controls.Add(Me.txtHost)
        Me.Controls.Add(Me.Label7)
        Me.Controls.Add(Me.Label1)
        Me.Controls.Add(Me.Label3)
        Me.Controls.Add(Me.Label8)
        Me.Controls.Add(Me.Label6)
        Me.Controls.Add(Me.Label5)
        Me.Controls.Add(Me.Label4)
        Me.Controls.Add(Me.Label2)
        Me.Controls.Add(Me.Host)
        Me.Controls.Add(Me.btConnect)
        Me.Controls.Add(Me.btCancel)
        Me.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog
        Me.Icon = CType(resources.GetObject("$this.Icon"), System.Drawing.Icon)
        Me.Margin = New System.Windows.Forms.Padding(4, 4, 4, 4)
        Me.MaximizeBox = False
        Me.MinimizeBox = False
        Me.Name = "QuickLaunch"
        Me.StartPosition = System.Windows.Forms.FormStartPosition.CenterParent
        Me.Text = "QuickLaunch"
        CType(Me.nupPort, System.ComponentModel.ISupportInitialize).EndInit()
        Me.ResumeLayout(False)
        Me.PerformLayout()

    End Sub

    Friend WithEvents btCancel As Button
    Friend WithEvents btConnect As Button
    Friend WithEvents cbxProfile As ComboBox
    Friend WithEvents nupPort As NumericUpDown
    Friend WithEvents cbxProtocol As ComboBox
    Friend WithEvents txtpassword As TextBox
    Friend WithEvents txtuser As TextBox
    Friend WithEvents txtHost As TextBox
    Friend WithEvents Label3 As Label
    Friend WithEvents Label6 As Label
    Friend WithEvents Label5 As Label
    Friend WithEvents Label4 As Label
    Friend WithEvents Label2 As Label
    Friend WithEvents Host As Label
    Friend WithEvents Label1 As Label
    Friend WithEvents Label7 As Label
    Friend WithEvents rbInteractive As RadioButton
    Friend WithEvents rbTransparent As RadioButton
    Friend WithEvents cbKeepWindowOpen As CheckBox
    Friend WithEvents Label8 As Label
    Friend WithEvents txtSockets As TextBox
    Friend WithEvents cbContainingWindow As ComboBox
End Class
