<Global.Microsoft.VisualBasic.CompilerServices.DesignerGenerated()> _
Partial Class XIQ_SE_ProfileManager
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
        Dim resources As System.ComponentModel.ComponentResourceManager = New System.ComponentModel.ComponentResourceManager(GetType(XIQ_SE_ProfileManager))
        Me.ToolStrip1 = New System.Windows.Forms.ToolStrip()
        Me.tsbtNew = New System.Windows.Forms.ToolStripButton()
        Me.tsbtEdit = New System.Windows.Forms.ToolStripButton()
        Me.tsbDelete = New System.Windows.Forms.ToolStripButton()
        Me.dgvProfiles = New System.Windows.Forms.DataGridView()
        Me.IP = New System.Windows.Forms.DataGridViewTextBoxColumn()
        Me.User = New System.Windows.Forms.DataGridViewTextBoxColumn()
        Me.Password = New System.Windows.Forms.DataGridViewTextBoxColumn()
        Me.Path = New System.Windows.Forms.DataGridViewTextBoxColumn()
        Me.SessionCreds = New System.Windows.Forms.DataGridViewCheckBoxColumn()
        Me.SessionUser = New System.Windows.Forms.DataGridViewTextBoxColumn()
        Me.SessionPassword = New System.Windows.Forms.DataGridViewTextBoxColumn()
        Me.ImportProfiles = New System.Windows.Forms.DataGridViewCheckBoxColumn()
        Me.ToolStrip1.SuspendLayout()
        CType(Me.dgvProfiles, System.ComponentModel.ISupportInitialize).BeginInit()
        Me.SuspendLayout()
        '
        'ToolStrip1
        '
        Me.ToolStrip1.Items.AddRange(New System.Windows.Forms.ToolStripItem() {Me.tsbtNew, Me.tsbtEdit, Me.tsbDelete})
        Me.ToolStrip1.Location = New System.Drawing.Point(0, 0)
        Me.ToolStrip1.Name = "ToolStrip1"
        Me.ToolStrip1.Size = New System.Drawing.Size(528, 25)
        Me.ToolStrip1.TabIndex = 1
        Me.ToolStrip1.Text = "ToolStrip1"
        '
        'tsbtNew
        '
        Me.tsbtNew.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image
        Me.tsbtNew.Image = Global.ACLI_Session_Manager.My.Resources.Resources.add_sign_icon
        Me.tsbtNew.ImageTransparentColor = System.Drawing.Color.Magenta
        Me.tsbtNew.Name = "tsbtNew"
        Me.tsbtNew.Size = New System.Drawing.Size(23, 22)
        Me.tsbtNew.Text = "new profile"
        '
        'tsbtEdit
        '
        Me.tsbtEdit.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image
        Me.tsbtEdit.Image = Global.ACLI_Session_Manager.My.Resources.Resources.pencil_icon1
        Me.tsbtEdit.ImageTransparentColor = System.Drawing.Color.Magenta
        Me.tsbtEdit.Name = "tsbtEdit"
        Me.tsbtEdit.Size = New System.Drawing.Size(23, 22)
        Me.tsbtEdit.Text = "edit Profile"
        '
        'tsbDelete
        '
        Me.tsbDelete.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image
        Me.tsbDelete.Image = Global.ACLI_Session_Manager.My.Resources.Resources.ban_sign_icon1
        Me.tsbDelete.ImageTransparentColor = System.Drawing.Color.Magenta
        Me.tsbDelete.Name = "tsbDelete"
        Me.tsbDelete.Size = New System.Drawing.Size(23, 22)
        Me.tsbDelete.Text = "delete Profile"
        '
        'dgvProfiles
        '
        Me.dgvProfiles.AllowUserToAddRows = False
        Me.dgvProfiles.AllowUserToDeleteRows = False
        Me.dgvProfiles.AutoSizeColumnsMode = System.Windows.Forms.DataGridViewAutoSizeColumnsMode.AllCells
        Me.dgvProfiles.ColumnHeadersHeightSizeMode = System.Windows.Forms.DataGridViewColumnHeadersHeightSizeMode.AutoSize
        Me.dgvProfiles.Columns.AddRange(New System.Windows.Forms.DataGridViewColumn() {Me.IP, Me.User, Me.Password, Me.Path, Me.SessionCreds, Me.SessionUser, Me.SessionPassword, Me.ImportProfiles})
        Me.dgvProfiles.Dock = System.Windows.Forms.DockStyle.Fill
        Me.dgvProfiles.Location = New System.Drawing.Point(0, 25)
        Me.dgvProfiles.MultiSelect = False
        Me.dgvProfiles.Name = "dgvProfiles"
        Me.dgvProfiles.ReadOnly = True
        Me.dgvProfiles.RowHeadersVisible = False
        Me.dgvProfiles.SelectionMode = System.Windows.Forms.DataGridViewSelectionMode.FullRowSelect
        Me.dgvProfiles.Size = New System.Drawing.Size(528, 223)
        Me.dgvProfiles.TabIndex = 2
        '
        'IP
        '
        Me.IP.DataPropertyName = "IP"
        Me.IP.HeaderText = "IP"
        Me.IP.Name = "IP"
        Me.IP.ReadOnly = True
        Me.IP.Width = 42
        '
        'User
        '
        Me.User.DataPropertyName = "User"
        Me.User.HeaderText = "User"
        Me.User.Name = "User"
        Me.User.ReadOnly = True
        Me.User.Width = 54
        '
        'Password
        '
        Me.Password.DataPropertyName = "Password"
        Me.Password.HeaderText = "Password"
        Me.Password.Name = "Password"
        Me.Password.ReadOnly = True
        Me.Password.Visible = False
        Me.Password.Width = 78
        '
        'Path
        '
        Me.Path.DataPropertyName = "Path"
        Me.Path.HeaderText = "Path"
        Me.Path.Name = "Path"
        Me.Path.ReadOnly = True
        Me.Path.Width = 54
        '
        'SessionCreds
        '
        Me.SessionCreds.DataPropertyName = "SessionCreds"
        Me.SessionCreds.HeaderText = "SessionCreds"
        Me.SessionCreds.Name = "SessionCreds"
        Me.SessionCreds.ReadOnly = True
        Me.SessionCreds.Width = 77
        '
        'SessionUser
        '
        Me.SessionUser.DataPropertyName = "SessionUser"
        Me.SessionUser.HeaderText = "SessionUser"
        Me.SessionUser.Name = "SessionUser"
        Me.SessionUser.ReadOnly = True
        Me.SessionUser.Width = 91
        '
        'SessionPassword
        '
        Me.SessionPassword.DataPropertyName = "SessionPassword"
        Me.SessionPassword.HeaderText = "SessionPassword"
        Me.SessionPassword.Name = "SessionPassword"
        Me.SessionPassword.ReadOnly = True
        Me.SessionPassword.Visible = False
        Me.SessionPassword.Width = 115
        '
        'ImportProfiles
        '
        Me.ImportProfiles.DataPropertyName = "ImportProfiles"
        Me.ImportProfiles.HeaderText = "ImportProfiles"
        Me.ImportProfiles.Name = "ImportProfiles"
        Me.ImportProfiles.ReadOnly = True
        Me.ImportProfiles.Width = 76
        '
        'XIQ_SE_ProfileManager
        '
        Me.AutoScaleDimensions = New System.Drawing.SizeF(6.0!, 13.0!)
        Me.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font
        Me.ClientSize = New System.Drawing.Size(528, 248)
        Me.Controls.Add(Me.dgvProfiles)
        Me.Controls.Add(Me.ToolStrip1)
        Me.Icon = CType(resources.GetObject("$this.Icon"), System.Drawing.Icon)
        Me.Name = "XIQ_SE_ProfileManager"
        Me.Text = "XIQ-SE ProfileManager"
        Me.ToolStrip1.ResumeLayout(False)
        Me.ToolStrip1.PerformLayout()
        CType(Me.dgvProfiles, System.ComponentModel.ISupportInitialize).EndInit()
        Me.ResumeLayout(False)
        Me.PerformLayout()

    End Sub

    Friend WithEvents ToolStrip1 As ToolStrip
    Friend WithEvents tsbtNew As ToolStripButton
    Friend WithEvents tsbtEdit As ToolStripButton
    Friend WithEvents tsbDelete As ToolStripButton
    Friend WithEvents dgvProfiles As DataGridView
    Friend WithEvents IP As DataGridViewTextBoxColumn
    Friend WithEvents User As DataGridViewTextBoxColumn
    Friend WithEvents Password As DataGridViewTextBoxColumn
    Friend WithEvents Path As DataGridViewTextBoxColumn
    Friend WithEvents SessionCreds As DataGridViewCheckBoxColumn
    Friend WithEvents SessionUser As DataGridViewTextBoxColumn
    Friend WithEvents SessionPassword As DataGridViewTextBoxColumn
    Friend WithEvents ImportProfiles As DataGridViewCheckBoxColumn
End Class
