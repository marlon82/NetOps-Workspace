<Global.Microsoft.VisualBasic.CompilerServices.DesignerGenerated()> _
Partial Class XIQ_SE_ProfileEntry
    Inherits System.Windows.Forms.Form

    'Form overrides dispose to clean up the component list.
    <System.Diagnostics.DebuggerNonUserCode()> _
    Protected Overrides Sub Dispose(ByVal disposing As Boolean)
        Try
            If disposing AndAlso components IsNot Nothing Then
                components.Dispose()
            End If
        Finally
            MyBase.Dispose(disposing)
        End Try
    End Sub

    'Required by the Windows Form Designer
    Private components As System.ComponentModel.IContainer

    'NOTE: The following procedure is required by the Windows Form Designer
    'It can be modified using the Windows Form Designer.  
    'Do not modify it using the code editor.
    <System.Diagnostics.DebuggerStepThrough()> _
    Private Sub InitializeComponent()
        Dim resources As System.ComponentModel.ComponentResourceManager = New System.ComponentModel.ComponentResourceManager(GetType(XIQ_SE_ProfileEntry))
        Me.ToolStrip1 = New System.Windows.Forms.ToolStrip()
        Me.tsbtsave = New System.Windows.Forms.ToolStripButton()
        Me.tsbtcancel = New System.Windows.Forms.ToolStripButton()
        Me.gbsessioncreds = New System.Windows.Forms.GroupBox()
        Me.cbImportProfiles = New System.Windows.Forms.CheckBox()
        Me.tbsessionpassword = New System.Windows.Forms.TextBox()
        Me.Label8 = New System.Windows.Forms.Label()
        Me.tbsessionuser = New System.Windows.Forms.TextBox()
        Me.Label9 = New System.Windows.Forms.Label()
        Me.cbsessioncreds = New System.Windows.Forms.CheckBox()
        Me.Label7 = New System.Windows.Forms.Label()
        Me.Label4 = New System.Windows.Forms.Label()
        Me.Label3 = New System.Windows.Forms.Label()
        Me.Label2 = New System.Windows.Forms.Label()
        Me.tbxiqimportfolder = New System.Windows.Forms.TextBox()
        Me.tbxiqpassword = New System.Windows.Forms.TextBox()
        Me.tbxiquser = New System.Windows.Forms.TextBox()
        Me.tbUrl = New System.Windows.Forms.TextBox()
        Me.Label6 = New System.Windows.Forms.Label()
        Me.Label5 = New System.Windows.Forms.Label()
        Me.Label1 = New System.Windows.Forms.Label()
        Me.ToolStrip1.SuspendLayout()
        Me.gbsessioncreds.SuspendLayout()
        Me.SuspendLayout()
        '
        'ToolStrip1
        '
        Me.ToolStrip1.Items.AddRange(New System.Windows.Forms.ToolStripItem() {Me.tsbtsave, Me.tsbtcancel})
        Me.ToolStrip1.Location = New System.Drawing.Point(0, 0)
        Me.ToolStrip1.Name = "ToolStrip1"
        Me.ToolStrip1.Size = New System.Drawing.Size(296, 25)
        Me.ToolStrip1.TabIndex = 1
        Me.ToolStrip1.Text = "ToolStrip1"
        '
        'tsbtsave
        '
        Me.tsbtsave.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image
        Me.tsbtsave.Image = Global.ACLI_Session_Manager.My.Resources.Resources.save_icon1
        Me.tsbtsave.ImageTransparentColor = System.Drawing.Color.Magenta
        Me.tsbtsave.Name = "tsbtsave"
        Me.tsbtsave.Size = New System.Drawing.Size(23, 22)
        Me.tsbtsave.Text = "save"
        '
        'tsbtcancel
        '
        Me.tsbtcancel.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image
        Me.tsbtcancel.Image = Global.ACLI_Session_Manager.My.Resources.Resources.ban_sign_icon1
        Me.tsbtcancel.ImageTransparentColor = System.Drawing.Color.Magenta
        Me.tsbtcancel.Name = "tsbtcancel"
        Me.tsbtcancel.Size = New System.Drawing.Size(23, 22)
        Me.tsbtcancel.Text = "cancel"
        '
        'gbsessioncreds
        '
        Me.gbsessioncreds.Controls.Add(Me.cbImportProfiles)
        Me.gbsessioncreds.Controls.Add(Me.tbsessionpassword)
        Me.gbsessioncreds.Controls.Add(Me.Label8)
        Me.gbsessioncreds.Controls.Add(Me.tbsessionuser)
        Me.gbsessioncreds.Controls.Add(Me.Label9)
        Me.gbsessioncreds.Enabled = False
        Me.gbsessioncreds.Location = New System.Drawing.Point(12, 134)
        Me.gbsessioncreds.Name = "gbsessioncreds"
        Me.gbsessioncreds.Size = New System.Drawing.Size(279, 97)
        Me.gbsessioncreds.TabIndex = 22
        Me.gbsessioncreds.TabStop = False
        Me.gbsessioncreds.Text = "session credentials"
        '
        'cbImportProfiles
        '
        Me.cbImportProfiles.AutoSize = True
        Me.cbImportProfiles.Location = New System.Drawing.Point(28, 74)
        Me.cbImportProfiles.Name = "cbImportProfiles"
        Me.cbImportProfiles.Size = New System.Drawing.Size(120, 17)
        Me.cbImportProfiles.TabIndex = 7
        Me.cbImportProfiles.Text = "import xiq-se profiles"
        Me.cbImportProfiles.UseVisualStyleBackColor = True
        '
        'tbsessionpassword
        '
        Me.tbsessionpassword.Location = New System.Drawing.Point(121, 45)
        Me.tbsessionpassword.Name = "tbsessionpassword"
        Me.tbsessionpassword.PasswordChar = Global.Microsoft.VisualBasic.ChrW(42)
        Me.tbsessionpassword.Size = New System.Drawing.Size(130, 20)
        Me.tbsessionpassword.TabIndex = 6
        '
        'Label8
        '
        Me.Label8.AutoSize = True
        Me.Label8.Location = New System.Drawing.Point(25, 22)
        Me.Label8.Name = "Label8"
        Me.Label8.Size = New System.Drawing.Size(91, 13)
        Me.Label8.TabIndex = 6
        Me.Label8.Text = "session username"
        '
        'tbsessionuser
        '
        Me.tbsessionuser.Location = New System.Drawing.Point(121, 19)
        Me.tbsessionuser.Name = "tbsessionuser"
        Me.tbsessionuser.Size = New System.Drawing.Size(130, 20)
        Me.tbsessionuser.TabIndex = 5
        '
        'Label9
        '
        Me.Label9.AutoSize = True
        Me.Label9.Location = New System.Drawing.Point(25, 48)
        Me.Label9.Name = "Label9"
        Me.Label9.Size = New System.Drawing.Size(90, 13)
        Me.Label9.TabIndex = 7
        Me.Label9.Text = "session password"
        '
        'cbsessioncreds
        '
        Me.cbsessioncreds.AutoSize = True
        Me.cbsessioncreds.Location = New System.Drawing.Point(16, 111)
        Me.cbsessioncreds.Name = "cbsessioncreds"
        Me.cbsessioncreds.Size = New System.Drawing.Size(120, 17)
        Me.cbsessioncreds.TabIndex = 20
        Me.cbsessioncreds.Text = "use own credentials"
        Me.cbsessioncreds.UseVisualStyleBackColor = True
        '
        'Label7
        '
        Me.Label7.AutoSize = True
        Me.Label7.Location = New System.Drawing.Point(95, 243)
        Me.Label7.Name = "Label7"
        Me.Label7.Size = New System.Drawing.Size(54, 13)
        Me.Label7.TabIndex = 15
        Me.Label7.Text = "Sessions\"
        '
        'Label4
        '
        Me.Label4.AutoSize = True
        Me.Label4.Location = New System.Drawing.Point(13, 243)
        Me.Label4.Name = "Label4"
        Me.Label4.Size = New System.Drawing.Size(76, 13)
        Me.Label4.TabIndex = 16
        Me.Label4.Text = "import to folder"
        '
        'Label3
        '
        Me.Label3.AutoSize = True
        Me.Label3.Location = New System.Drawing.Point(13, 83)
        Me.Label3.Name = "Label3"
        Me.Label3.Size = New System.Drawing.Size(90, 13)
        Me.Label3.TabIndex = 17
        Me.Label3.Text = "XIQ-SE password"
        '
        'Label2
        '
        Me.Label2.AutoSize = True
        Me.Label2.Location = New System.Drawing.Point(12, 57)
        Me.Label2.Name = "Label2"
        Me.Label2.Size = New System.Drawing.Size(91, 13)
        Me.Label2.TabIndex = 18
        Me.Label2.Text = "XIQ-SE username"
        '
        'tbxiqimportfolder
        '
        Me.tbxiqimportfolder.Location = New System.Drawing.Point(150, 240)
        Me.tbxiqimportfolder.Name = "tbxiqimportfolder"
        Me.tbxiqimportfolder.Size = New System.Drawing.Size(103, 20)
        Me.tbxiqimportfolder.TabIndex = 21
        '
        'tbxiqpassword
        '
        Me.tbxiqpassword.Location = New System.Drawing.Point(150, 80)
        Me.tbxiqpassword.Name = "tbxiqpassword"
        Me.tbxiqpassword.PasswordChar = Global.Microsoft.VisualBasic.ChrW(42)
        Me.tbxiqpassword.Size = New System.Drawing.Size(103, 20)
        Me.tbxiqpassword.TabIndex = 19
        '
        'tbxiquser
        '
        Me.tbxiquser.Location = New System.Drawing.Point(150, 54)
        Me.tbxiquser.Name = "tbxiquser"
        Me.tbxiquser.Size = New System.Drawing.Size(103, 20)
        Me.tbxiquser.TabIndex = 14
        '
        'tbUrl
        '
        Me.tbUrl.Location = New System.Drawing.Point(136, 28)
        Me.tbUrl.Name = "tbUrl"
        Me.tbUrl.Size = New System.Drawing.Size(117, 20)
        Me.tbUrl.TabIndex = 10
        '
        'Label6
        '
        Me.Label6.AutoSize = True
        Me.Label6.Location = New System.Drawing.Point(252, 31)
        Me.Label6.Name = "Label6"
        Me.Label6.Size = New System.Drawing.Size(39, 13)
        Me.Label6.TabIndex = 11
        Me.Label6.Text = ":8443/"
        '
        'Label5
        '
        Me.Label5.AutoSize = True
        Me.Label5.Location = New System.Drawing.Point(94, 31)
        Me.Label5.Name = "Label5"
        Me.Label5.Size = New System.Drawing.Size(43, 13)
        Me.Label5.TabIndex = 12
        Me.Label5.Text = "https://"
        '
        'Label1
        '
        Me.Label1.AutoSize = True
        Me.Label1.Location = New System.Drawing.Point(12, 31)
        Me.Label1.Name = "Label1"
        Me.Label1.Size = New System.Drawing.Size(67, 13)
        Me.Label1.TabIndex = 13
        Me.Label1.Text = "XIQ-SE URL"
        '
        'XIQ_SE_ProfileEntry
        '
        Me.AutoScaleDimensions = New System.Drawing.SizeF(6.0!, 13.0!)
        Me.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font
        Me.ClientSize = New System.Drawing.Size(296, 272)
        Me.Controls.Add(Me.gbsessioncreds)
        Me.Controls.Add(Me.cbsessioncreds)
        Me.Controls.Add(Me.Label7)
        Me.Controls.Add(Me.Label4)
        Me.Controls.Add(Me.Label3)
        Me.Controls.Add(Me.Label2)
        Me.Controls.Add(Me.tbxiqimportfolder)
        Me.Controls.Add(Me.tbxiqpassword)
        Me.Controls.Add(Me.tbxiquser)
        Me.Controls.Add(Me.tbUrl)
        Me.Controls.Add(Me.Label6)
        Me.Controls.Add(Me.Label5)
        Me.Controls.Add(Me.Label1)
        Me.Controls.Add(Me.ToolStrip1)
        Me.Icon = CType(resources.GetObject("$this.Icon"), System.Drawing.Icon)
        Me.Name = "XIQ_SE_ProfileEntry"
        Me.Text = "XIQ_SE_ProfileEntry"
        Me.ToolStrip1.ResumeLayout(False)
        Me.ToolStrip1.PerformLayout()
        Me.gbsessioncreds.ResumeLayout(False)
        Me.gbsessioncreds.PerformLayout()
        Me.ResumeLayout(False)
        Me.PerformLayout()

    End Sub

    Friend WithEvents ToolStrip1 As ToolStrip
    Friend WithEvents tsbtsave As ToolStripButton
    Friend WithEvents tsbtcancel As ToolStripButton
    Friend WithEvents gbsessioncreds As GroupBox
    Friend WithEvents cbImportProfiles As CheckBox
    Friend WithEvents tbsessionpassword As TextBox
    Friend WithEvents Label8 As Label
    Friend WithEvents tbsessionuser As TextBox
    Friend WithEvents Label9 As Label
    Friend WithEvents cbsessioncreds As CheckBox
    Friend WithEvents Label7 As Label
    Friend WithEvents Label4 As Label
    Friend WithEvents Label3 As Label
    Friend WithEvents Label2 As Label
    Friend WithEvents tbxiqimportfolder As TextBox
    Friend WithEvents tbxiqpassword As TextBox
    Friend WithEvents tbxiquser As TextBox
    Friend WithEvents tbUrl As TextBox
    Friend WithEvents Label6 As Label
    Friend WithEvents Label5 As Label
    Friend WithEvents Label1 As Label
End Class
