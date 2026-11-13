<Global.Microsoft.VisualBasic.CompilerServices.DesignerGenerated()> _
Partial Class SerialLaunch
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
        Dim resources As System.ComponentModel.ComponentResourceManager = New System.ComponentModel.ComponentResourceManager(GetType(SerialLaunch))
        Me.lbSerial = New System.Windows.Forms.ListBox()
        Me.Label1 = New System.Windows.Forms.Label()
        Me.Label2 = New System.Windows.Forms.Label()
        Me.gbBaudRate = New System.Windows.Forms.GroupBox()
        Me.tbCustomBaudRate = New System.Windows.Forms.TextBox()
        Me.rb115200 = New System.Windows.Forms.RadioButton()
        Me.rbCustom = New System.Windows.Forms.RadioButton()
        Me.rb9600 = New System.Windows.Forms.RadioButton()
        Me.btLaunch = New System.Windows.Forms.Button()
        Me.btRefresh = New System.Windows.Forms.Button()
        Me.gbBaudRate.SuspendLayout()
        Me.SuspendLayout()
        '
        'lbSerial
        '
        Me.lbSerial.FormattingEnabled = True
        Me.lbSerial.Location = New System.Drawing.Point(12, 33)
        Me.lbSerial.Name = "lbSerial"
        Me.lbSerial.Size = New System.Drawing.Size(312, 147)
        Me.lbSerial.TabIndex = 0
        '
        'Label1
        '
        Me.Label1.AutoSize = True
        Me.Label1.Location = New System.Drawing.Point(12, 9)
        Me.Label1.Name = "Label1"
        Me.Label1.Size = New System.Drawing.Size(63, 13)
        Me.Label1.TabIndex = 1
        Me.Label1.Text = "Serial Ports:"
        '
        'Label2
        '
        Me.Label2.AutoSize = True
        Me.Label2.Location = New System.Drawing.Point(12, 183)
        Me.Label2.Name = "Label2"
        Me.Label2.Size = New System.Drawing.Size(0, 13)
        Me.Label2.TabIndex = 1
        '
        'gbBaudRate
        '
        Me.gbBaudRate.Controls.Add(Me.tbCustomBaudRate)
        Me.gbBaudRate.Controls.Add(Me.rb115200)
        Me.gbBaudRate.Controls.Add(Me.rbCustom)
        Me.gbBaudRate.Controls.Add(Me.rb9600)
        Me.gbBaudRate.Location = New System.Drawing.Point(12, 186)
        Me.gbBaudRate.Name = "gbBaudRate"
        Me.gbBaudRate.Size = New System.Drawing.Size(312, 57)
        Me.gbBaudRate.TabIndex = 2
        Me.gbBaudRate.TabStop = False
        Me.gbBaudRate.Text = "Baud rate:"
        '
        'tbCustomBaudRate
        '
        Me.tbCustomBaudRate.Enabled = False
        Me.tbCustomBaudRate.Location = New System.Drawing.Point(194, 20)
        Me.tbCustomBaudRate.Name = "tbCustomBaudRate"
        Me.tbCustomBaudRate.Size = New System.Drawing.Size(100, 20)
        Me.tbCustomBaudRate.TabIndex = 2
        Me.tbCustomBaudRate.Text = "9600"
        '
        'rb115200
        '
        Me.rb115200.AutoSize = True
        Me.rb115200.Location = New System.Drawing.Point(61, 19)
        Me.rb115200.Name = "rb115200"
        Me.rb115200.Size = New System.Drawing.Size(61, 17)
        Me.rb115200.TabIndex = 1
        Me.rb115200.TabStop = True
        Me.rb115200.Text = "115200"
        Me.rb115200.UseVisualStyleBackColor = True
        '
        'rbCustom
        '
        Me.rbCustom.AutoSize = True
        Me.rbCustom.Location = New System.Drawing.Point(128, 19)
        Me.rbCustom.Name = "rbCustom"
        Me.rbCustom.Size = New System.Drawing.Size(59, 17)
        Me.rbCustom.TabIndex = 0
        Me.rbCustom.TabStop = True
        Me.rbCustom.Text = "custom"
        Me.rbCustom.UseVisualStyleBackColor = True
        '
        'rb9600
        '
        Me.rb9600.AutoSize = True
        Me.rb9600.Location = New System.Drawing.Point(6, 19)
        Me.rb9600.Name = "rb9600"
        Me.rb9600.Size = New System.Drawing.Size(49, 17)
        Me.rb9600.TabIndex = 0
        Me.rb9600.TabStop = True
        Me.rb9600.Text = "9600"
        Me.rb9600.UseVisualStyleBackColor = True
        '
        'btLaunch
        '
        Me.btLaunch.Enabled = False
        Me.btLaunch.Image = Global.ACLI_Session_Manager.My.Resources.Resources.serial_port_regular_icon
        Me.btLaunch.ImageAlign = System.Drawing.ContentAlignment.MiddleLeft
        Me.btLaunch.Location = New System.Drawing.Point(12, 249)
        Me.btLaunch.Name = "btLaunch"
        Me.btLaunch.Size = New System.Drawing.Size(312, 50)
        Me.btLaunch.TabIndex = 3
        Me.btLaunch.Text = "Launch"
        Me.btLaunch.UseVisualStyleBackColor = True
        '
        'btRefresh
        '
        Me.btRefresh.BackgroundImage = Global.ACLI_Session_Manager.My.Resources.Resources.iconfinder_view_refresh_118801
        Me.btRefresh.BackgroundImageLayout = System.Windows.Forms.ImageLayout.Stretch
        Me.btRefresh.Location = New System.Drawing.Point(296, 1)
        Me.btRefresh.Name = "btRefresh"
        Me.btRefresh.Size = New System.Drawing.Size(28, 29)
        Me.btRefresh.TabIndex = 4
        Me.btRefresh.TextImageRelation = System.Windows.Forms.TextImageRelation.ImageBeforeText
        Me.btRefresh.UseVisualStyleBackColor = True
        '
        'SerialLaunch
        '
        Me.AutoScaleDimensions = New System.Drawing.SizeF(6.0!, 13.0!)
        Me.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font
        Me.ClientSize = New System.Drawing.Size(336, 313)
        Me.Controls.Add(Me.btRefresh)
        Me.Controls.Add(Me.btLaunch)
        Me.Controls.Add(Me.gbBaudRate)
        Me.Controls.Add(Me.Label2)
        Me.Controls.Add(Me.Label1)
        Me.Controls.Add(Me.lbSerial)
        Me.Icon = CType(resources.GetObject("$this.Icon"), System.Drawing.Icon)
        Me.MaximizeBox = False
        Me.MinimizeBox = False
        Me.Name = "SerialLaunch"
        Me.Text = "Serial Launcher"
        Me.gbBaudRate.ResumeLayout(False)
        Me.gbBaudRate.PerformLayout()
        Me.ResumeLayout(False)
        Me.PerformLayout()

    End Sub

    Friend WithEvents lbSerial As ListBox
    Friend WithEvents Label1 As Label
    Friend WithEvents Label2 As Label
    Friend WithEvents gbBaudRate As GroupBox
    Friend WithEvents rb115200 As RadioButton
    Friend WithEvents rb9600 As RadioButton
    Friend WithEvents btLaunch As Button
    Friend WithEvents btRefresh As Button
    Friend WithEvents rbCustom As RadioButton
    Friend WithEvents tbCustomBaudRate As TextBox
End Class
