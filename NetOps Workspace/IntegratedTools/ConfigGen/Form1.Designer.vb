<Global.Microsoft.VisualBasic.CompilerServices.DesignerGenerated()>
Partial Class Form1
    Inherits System.Windows.Forms.Form

    'Form overrides dispose to clean up the component list.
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

    'Required by the Windows Form Designer
    Private components As System.ComponentModel.IContainer

    'NOTE: The following procedure is required by the Windows Form Designer
    'It can be modified using the Windows Form Designer.  
    'Do not modify it using the code editor.
    <System.Diagnostics.DebuggerStepThrough()>
    Private Sub InitializeComponent()
        Me.SplitContainer1 = New System.Windows.Forms.SplitContainer()
        Me.SplitContainer2 = New System.Windows.Forms.SplitContainer()
        Me.Label4 = New System.Windows.Forms.Label()
        Me.tbFileExtension = New System.Windows.Forms.TextBox()
        Me.ToolStrip1 = New System.Windows.Forms.ToolStrip()
        Me.tsbtImportCommands = New System.Windows.Forms.ToolStripButton()
        Me.tsbtExportCommands = New System.Windows.Forms.ToolStripButton()
        Me.ToolStripSeparator2 = New System.Windows.Forms.ToolStripSeparator()
        Me.tsbtClearCommands = New System.Windows.Forms.ToolStripButton()
        Me.cbSplitFiles = New System.Windows.Forms.CheckBox()
        Me.cbWrite2File = New System.Windows.Forms.CheckBox()
        Me.btGenerate = New System.Windows.Forms.Button()
        Me.cbAddvbcrlf = New System.Windows.Forms.CheckBox()
        Me.tbCommand = New System.Windows.Forms.TextBox()
        Me.Label1 = New System.Windows.Forms.Label()
        Me.txt_0 = New System.Windows.Forms.TextBox()
        Me.ToolStrip2 = New System.Windows.Forms.ToolStrip()
        Me.tsbtAdd = New System.Windows.Forms.ToolStripButton()
        Me.tsbtDel = New System.Windows.Forms.ToolStripButton()
        Me.tsbtImport = New System.Windows.Forms.ToolStripButton()
        Me.tsbtExport = New System.Windows.Forms.ToolStripButton()
        Me.tsbtClear = New System.Windows.Forms.ToolStripButton()
        Me.Label2 = New System.Windows.Forms.Label()
        Me.lbl_0 = New System.Windows.Forms.Label()
        Me.tbOutput = New System.Windows.Forms.TextBox()
        Me.Label3 = New System.Windows.Forms.Label()
        CType(Me.SplitContainer1, System.ComponentModel.ISupportInitialize).BeginInit()
        Me.SplitContainer1.Panel1.SuspendLayout()
        Me.SplitContainer1.Panel2.SuspendLayout()
        Me.SplitContainer1.SuspendLayout()
        CType(Me.SplitContainer2, System.ComponentModel.ISupportInitialize).BeginInit()
        Me.SplitContainer2.Panel1.SuspendLayout()
        Me.SplitContainer2.Panel2.SuspendLayout()
        Me.SplitContainer2.SuspendLayout()
        Me.ToolStrip1.SuspendLayout()
        Me.ToolStrip2.SuspendLayout()
        Me.SuspendLayout()
        '
        'SplitContainer1
        '
        Me.SplitContainer1.Cursor = System.Windows.Forms.Cursors.VSplit
        Me.SplitContainer1.Dock = System.Windows.Forms.DockStyle.Fill
        Me.SplitContainer1.Location = New System.Drawing.Point(0, 0)
        Me.SplitContainer1.Name = "SplitContainer1"
        '
        'SplitContainer1.Panel1
        '
        Me.SplitContainer1.Panel1.Controls.Add(Me.SplitContainer2)
        '
        'SplitContainer1.Panel2
        '
        Me.SplitContainer1.Panel2.Controls.Add(Me.tbOutput)
        Me.SplitContainer1.Panel2.Controls.Add(Me.Label3)
        Me.SplitContainer1.Size = New System.Drawing.Size(1133, 778)
        Me.SplitContainer1.SplitterDistance = 821
        Me.SplitContainer1.TabIndex = 0
        '
        'SplitContainer2
        '
        Me.SplitContainer2.Cursor = System.Windows.Forms.Cursors.HSplit
        Me.SplitContainer2.Dock = System.Windows.Forms.DockStyle.Fill
        Me.SplitContainer2.Location = New System.Drawing.Point(0, 0)
        Me.SplitContainer2.Name = "SplitContainer2"
        Me.SplitContainer2.Orientation = System.Windows.Forms.Orientation.Horizontal
        '
        'SplitContainer2.Panel1
        '
        Me.SplitContainer2.Panel1.Controls.Add(Me.Label4)
        Me.SplitContainer2.Panel1.Controls.Add(Me.tbFileExtension)
        Me.SplitContainer2.Panel1.Controls.Add(Me.ToolStrip1)
        Me.SplitContainer2.Panel1.Controls.Add(Me.cbSplitFiles)
        Me.SplitContainer2.Panel1.Controls.Add(Me.cbWrite2File)
        Me.SplitContainer2.Panel1.Controls.Add(Me.btGenerate)
        Me.SplitContainer2.Panel1.Controls.Add(Me.cbAddvbcrlf)
        Me.SplitContainer2.Panel1.Controls.Add(Me.tbCommand)
        Me.SplitContainer2.Panel1.Controls.Add(Me.Label1)
        '
        'SplitContainer2.Panel2
        '
        Me.SplitContainer2.Panel2.AutoScroll = True
        Me.SplitContainer2.Panel2.Controls.Add(Me.txt_0)
        Me.SplitContainer2.Panel2.Controls.Add(Me.ToolStrip2)
        Me.SplitContainer2.Panel2.Controls.Add(Me.Label2)
        Me.SplitContainer2.Panel2.Controls.Add(Me.lbl_0)
        Me.SplitContainer2.Size = New System.Drawing.Size(821, 778)
        Me.SplitContainer2.SplitterDistance = 187
        Me.SplitContainer2.TabIndex = 0
        '
        'Label4
        '
        Me.Label4.Anchor = CType((System.Windows.Forms.AnchorStyles.Top Or System.Windows.Forms.AnchorStyles.Right), System.Windows.Forms.AnchorStyles)
        Me.Label4.AutoSize = True
        Me.Label4.Location = New System.Drawing.Point(771, 132)
        Me.Label4.Name = "Label4"
        Me.Label4.Size = New System.Drawing.Size(42, 15)
        Me.Label4.TabIndex = 8
        Me.Label4.Text = "file ext"
        '
        'tbFileExtension
        '
        Me.tbFileExtension.Anchor = CType((System.Windows.Forms.AnchorStyles.Top Or System.Windows.Forms.AnchorStyles.Right), System.Windows.Forms.AnchorStyles)
        Me.tbFileExtension.Enabled = False
        Me.tbFileExtension.Location = New System.Drawing.Point(777, 152)
        Me.tbFileExtension.Name = "tbFileExtension"
        Me.tbFileExtension.Size = New System.Drawing.Size(28, 23)
        Me.tbFileExtension.TabIndex = 7
        '
        'ToolStrip1
        '
        Me.ToolStrip1.Items.AddRange(New System.Windows.Forms.ToolStripItem() {Me.tsbtImportCommands, Me.tsbtExportCommands, Me.ToolStripSeparator2, Me.tsbtClearCommands})
        Me.ToolStrip1.Location = New System.Drawing.Point(0, 0)
        Me.ToolStrip1.Name = "ToolStrip1"
        Me.ToolStrip1.Size = New System.Drawing.Size(821, 25)
        Me.ToolStrip1.TabIndex = 6
        Me.ToolStrip1.Text = "ToolStrip1"
        '
        'tsbtImportCommands
        '
        Me.tsbtImportCommands.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image
        Me.tsbtImportCommands.Image = Global.ConfigGen.My.Resources.Resources.folder_open
        Me.tsbtImportCommands.ImageTransparentColor = System.Drawing.Color.Magenta
        Me.tsbtImportCommands.Name = "tsbtImportCommands"
        Me.tsbtImportCommands.Size = New System.Drawing.Size(23, 22)
        Me.tsbtImportCommands.Text = "import commands"
        '
        'tsbtExportCommands
        '
        Me.tsbtExportCommands.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image
        Me.tsbtExportCommands.Image = Global.ConfigGen.My.Resources.Resources.newfile
        Me.tsbtExportCommands.ImageTransparentColor = System.Drawing.Color.Magenta
        Me.tsbtExportCommands.Name = "tsbtExportCommands"
        Me.tsbtExportCommands.Size = New System.Drawing.Size(23, 22)
        Me.tsbtExportCommands.Text = "export commands"
        '
        'ToolStripSeparator2
        '
        Me.ToolStripSeparator2.Name = "ToolStripSeparator2"
        Me.ToolStripSeparator2.Size = New System.Drawing.Size(6, 25)
        '
        'tsbtClearCommands
        '
        Me.tsbtClearCommands.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image
        Me.tsbtClearCommands.Image = Global.ConfigGen.My.Resources.Resources.clear
        Me.tsbtClearCommands.ImageTransparentColor = System.Drawing.Color.Magenta
        Me.tsbtClearCommands.Name = "tsbtClearCommands"
        Me.tsbtClearCommands.Size = New System.Drawing.Size(23, 22)
        Me.tsbtClearCommands.Text = "clear commands"
        '
        'cbSplitFiles
        '
        Me.cbSplitFiles.Anchor = CType((System.Windows.Forms.AnchorStyles.Top Or System.Windows.Forms.AnchorStyles.Right), System.Windows.Forms.AnchorStyles)
        Me.cbSplitFiles.AutoSize = True
        Me.cbSplitFiles.Enabled = False
        Me.cbSplitFiles.Location = New System.Drawing.Point(699, 154)
        Me.cbSplitFiles.Name = "cbSplitFiles"
        Me.cbSplitFiles.Size = New System.Drawing.Size(72, 19)
        Me.cbSplitFiles.TabIndex = 5
        Me.cbSplitFiles.Text = "split files"
        Me.cbSplitFiles.UseVisualStyleBackColor = True
        '
        'cbWrite2File
        '
        Me.cbWrite2File.Anchor = CType((System.Windows.Forms.AnchorStyles.Top Or System.Windows.Forms.AnchorStyles.Right), System.Windows.Forms.AnchorStyles)
        Me.cbWrite2File.AutoSize = True
        Me.cbWrite2File.Location = New System.Drawing.Point(669, 129)
        Me.cbWrite2File.Name = "cbWrite2File"
        Me.cbWrite2File.Size = New System.Drawing.Size(85, 19)
        Me.cbWrite2File.TabIndex = 4
        Me.cbWrite2File.Text = "write to file"
        Me.cbWrite2File.UseVisualStyleBackColor = True
        '
        'btGenerate
        '
        Me.btGenerate.Anchor = CType((System.Windows.Forms.AnchorStyles.Top Or System.Windows.Forms.AnchorStyles.Right), System.Windows.Forms.AnchorStyles)
        Me.btGenerate.Location = New System.Drawing.Point(676, 40)
        Me.btGenerate.Name = "btGenerate"
        Me.btGenerate.Size = New System.Drawing.Size(129, 58)
        Me.btGenerate.TabIndex = 3
        Me.btGenerate.Text = "generate"
        Me.btGenerate.UseVisualStyleBackColor = True
        '
        'cbAddvbcrlf
        '
        Me.cbAddvbcrlf.Anchor = CType((System.Windows.Forms.AnchorStyles.Top Or System.Windows.Forms.AnchorStyles.Right), System.Windows.Forms.AnchorStyles)
        Me.cbAddvbcrlf.AutoSize = True
        Me.cbAddvbcrlf.Checked = True
        Me.cbAddvbcrlf.CheckState = System.Windows.Forms.CheckState.Checked
        Me.cbAddvbcrlf.Location = New System.Drawing.Point(669, 104)
        Me.cbAddvbcrlf.Name = "cbAddvbcrlf"
        Me.cbAddvbcrlf.Size = New System.Drawing.Size(136, 19)
        Me.cbAddvbcrlf.TabIndex = 2
        Me.cbAddvbcrlf.Text = "append crlf each line"
        Me.cbAddvbcrlf.UseVisualStyleBackColor = True
        '
        'tbCommand
        '
        Me.tbCommand.Anchor = CType((((System.Windows.Forms.AnchorStyles.Top Or System.Windows.Forms.AnchorStyles.Bottom) _
            Or System.Windows.Forms.AnchorStyles.Left) _
            Or System.Windows.Forms.AnchorStyles.Right), System.Windows.Forms.AnchorStyles)
        Me.tbCommand.Location = New System.Drawing.Point(12, 51)
        Me.tbCommand.Multiline = True
        Me.tbCommand.Name = "tbCommand"
        Me.tbCommand.ScrollBars = System.Windows.Forms.ScrollBars.Vertical
        Me.tbCommand.Size = New System.Drawing.Size(647, 121)
        Me.tbCommand.TabIndex = 1
        Me.tbCommand.Text = "vlan create %1 name %2 type port 0" & Global.Microsoft.VisualBasic.ChrW(13) & Global.Microsoft.VisualBasic.ChrW(10) & "vlan i-sid %1 %1+10000" & Global.Microsoft.VisualBasic.ChrW(13) & Global.Microsoft.VisualBasic.ChrW(10) & "int vlan %1" & Global.Microsoft.VisualBasic.ChrW(13) & Global.Microsoft.VisualBasic.ChrW(10) & "ip add %" &
    "3/%4"
        '
        'Label1
        '
        Me.Label1.AutoSize = True
        Me.Label1.Location = New System.Drawing.Point(10, 30)
        Me.Label1.Name = "Label1"
        Me.Label1.Size = New System.Drawing.Size(69, 15)
        Me.Label1.TabIndex = 0
        Me.Label1.Text = "Commands"
        '
        'txt_0
        '
        Me.txt_0.Anchor = CType(((System.Windows.Forms.AnchorStyles.Top Or System.Windows.Forms.AnchorStyles.Bottom) _
            Or System.Windows.Forms.AnchorStyles.Left), System.Windows.Forms.AnchorStyles)
        Me.txt_0.Location = New System.Drawing.Point(10, 43)
        Me.txt_0.Multiline = True
        Me.txt_0.Name = "txt_0"
        Me.txt_0.ScrollBars = System.Windows.Forms.ScrollBars.Vertical
        Me.txt_0.Size = New System.Drawing.Size(150, 533)
        Me.txt_0.TabIndex = 1
        Me.txt_0.Text = "1" & Global.Microsoft.VisualBasic.ChrW(13) & Global.Microsoft.VisualBasic.ChrW(10) & "2" & Global.Microsoft.VisualBasic.ChrW(13) & Global.Microsoft.VisualBasic.ChrW(10) & "3" & Global.Microsoft.VisualBasic.ChrW(13) & Global.Microsoft.VisualBasic.ChrW(10) & "4" & Global.Microsoft.VisualBasic.ChrW(13) & Global.Microsoft.VisualBasic.ChrW(10) & "5" & Global.Microsoft.VisualBasic.ChrW(13) & Global.Microsoft.VisualBasic.ChrW(10) & "5" & Global.Microsoft.VisualBasic.ChrW(13) & Global.Microsoft.VisualBasic.ChrW(10) & "6" & Global.Microsoft.VisualBasic.ChrW(13) & Global.Microsoft.VisualBasic.ChrW(10) & "7"
        '
        'ToolStrip2
        '
        Me.ToolStrip2.Items.AddRange(New System.Windows.Forms.ToolStripItem() {Me.tsbtAdd, Me.tsbtDel, Me.tsbtImport, Me.tsbtExport, Me.tsbtClear})
        Me.ToolStrip2.Location = New System.Drawing.Point(0, 0)
        Me.ToolStrip2.Name = "ToolStrip2"
        Me.ToolStrip2.Size = New System.Drawing.Size(821, 25)
        Me.ToolStrip2.TabIndex = 3
        Me.ToolStrip2.Text = "ToolStrip2"
        '
        'tsbtAdd
        '
        Me.tsbtAdd.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image
        Me.tsbtAdd.Image = Global.ConfigGen.My.Resources.Resources.add
        Me.tsbtAdd.ImageTransparentColor = System.Drawing.Color.Magenta
        Me.tsbtAdd.Name = "tsbtAdd"
        Me.tsbtAdd.Size = New System.Drawing.Size(23, 22)
        Me.tsbtAdd.Text = "add column"
        '
        'tsbtDel
        '
        Me.tsbtDel.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image
        Me.tsbtDel.Image = Global.ConfigGen.My.Resources.Resources.remove
        Me.tsbtDel.ImageTransparentColor = System.Drawing.Color.Magenta
        Me.tsbtDel.Name = "tsbtDel"
        Me.tsbtDel.Size = New System.Drawing.Size(23, 22)
        Me.tsbtDel.Text = "remove column"
        '
        'tsbtImport
        '
        Me.tsbtImport.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image
        Me.tsbtImport.Image = Global.ConfigGen.My.Resources.Resources.folder_open
        Me.tsbtImport.ImageTransparentColor = System.Drawing.Color.Magenta
        Me.tsbtImport.Name = "tsbtImport"
        Me.tsbtImport.Size = New System.Drawing.Size(23, 22)
        Me.tsbtImport.Text = "import from csv"
        '
        'tsbtExport
        '
        Me.tsbtExport.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image
        Me.tsbtExport.Image = Global.ConfigGen.My.Resources.Resources.newfile
        Me.tsbtExport.ImageTransparentColor = System.Drawing.Color.Magenta
        Me.tsbtExport.Name = "tsbtExport"
        Me.tsbtExport.Size = New System.Drawing.Size(23, 22)
        Me.tsbtExport.Text = "export to csv"
        '
        'tsbtClear
        '
        Me.tsbtClear.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image
        Me.tsbtClear.Image = Global.ConfigGen.My.Resources.Resources.clear
        Me.tsbtClear.ImageTransparentColor = System.Drawing.Color.Magenta
        Me.tsbtClear.Name = "tsbtClear"
        Me.tsbtClear.Size = New System.Drawing.Size(23, 22)
        Me.tsbtClear.Text = "clear columns"
        '
        'Label2
        '
        Me.Label2.AutoSize = True
        Me.Label2.Location = New System.Drawing.Point(43, 24)
        Me.Label2.Name = "Label2"
        Me.Label2.Size = New System.Drawing.Size(23, 15)
        Me.Label2.TabIndex = 2
        Me.Label2.Text = "%1"
        '
        'lbl_0
        '
        Me.lbl_0.AutoSize = True
        Me.lbl_0.Location = New System.Drawing.Point(105, 25)
        Me.lbl_0.Name = "lbl_0"
        Me.lbl_0.Size = New System.Drawing.Size(43, 15)
        Me.lbl_0.TabIndex = 0
        Me.lbl_0.Text = "lines: 0"
        '
        'tbOutput
        '
        Me.tbOutput.Anchor = CType((((System.Windows.Forms.AnchorStyles.Top Or System.Windows.Forms.AnchorStyles.Bottom) _
            Or System.Windows.Forms.AnchorStyles.Left) _
            Or System.Windows.Forms.AnchorStyles.Right), System.Windows.Forms.AnchorStyles)
        Me.tbOutput.Location = New System.Drawing.Point(12, 27)
        Me.tbOutput.Multiline = True
        Me.tbOutput.Name = "tbOutput"
        Me.tbOutput.ScrollBars = System.Windows.Forms.ScrollBars.Vertical
        Me.tbOutput.Size = New System.Drawing.Size(284, 739)
        Me.tbOutput.TabIndex = 1
        '
        'Label3
        '
        Me.Label3.AutoSize = True
        Me.Label3.Location = New System.Drawing.Point(12, 9)
        Me.Label3.Name = "Label3"
        Me.Label3.Size = New System.Drawing.Size(43, 15)
        Me.Label3.TabIndex = 0
        Me.Label3.Text = "output"
        '
        'Form1
        '
        Me.AutoScaleDimensions = New System.Drawing.SizeF(7.0!, 15.0!)
        Me.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font
        Me.ClientSize = New System.Drawing.Size(1133, 778)
        Me.Controls.Add(Me.SplitContainer1)
        Me.Name = "Form1"
        Me.Text = "ConfigGen v2.04"
        Me.SplitContainer1.Panel1.ResumeLayout(False)
        Me.SplitContainer1.Panel2.ResumeLayout(False)
        Me.SplitContainer1.Panel2.PerformLayout()
        CType(Me.SplitContainer1, System.ComponentModel.ISupportInitialize).EndInit()
        Me.SplitContainer1.ResumeLayout(False)
        Me.SplitContainer2.Panel1.ResumeLayout(False)
        Me.SplitContainer2.Panel1.PerformLayout()
        Me.SplitContainer2.Panel2.ResumeLayout(False)
        Me.SplitContainer2.Panel2.PerformLayout()
        CType(Me.SplitContainer2, System.ComponentModel.ISupportInitialize).EndInit()
        Me.SplitContainer2.ResumeLayout(False)
        Me.ToolStrip1.ResumeLayout(False)
        Me.ToolStrip1.PerformLayout()
        Me.ToolStrip2.ResumeLayout(False)
        Me.ToolStrip2.PerformLayout()
        Me.ResumeLayout(False)

    End Sub

    Friend WithEvents SplitContainer1 As SplitContainer
    Friend WithEvents SplitContainer2 As SplitContainer
    Friend WithEvents btGenerate As Button
    Friend WithEvents cbAddvbcrlf As CheckBox
    Friend WithEvents tbCommand As TextBox
    Friend WithEvents Label1 As Label
    Friend WithEvents txt_0 As TextBox
    Friend WithEvents lbl_0 As Label
    Friend WithEvents tbOutput As TextBox
    Friend WithEvents Label3 As Label
    Friend WithEvents cbSplitFiles As CheckBox
    Friend WithEvents cbWrite2File As CheckBox
    Friend WithEvents Label2 As Label
    Friend WithEvents ToolStrip2 As ToolStrip
    Friend WithEvents tsbtAdd As ToolStripButton
    Friend WithEvents tsbtDel As ToolStripButton
    Friend WithEvents tsbtImport As ToolStripButton
    Friend WithEvents tsbtExport As ToolStripButton
    Friend WithEvents tsbtClear As ToolStripButton
    Friend WithEvents ToolStripSeparator1 As ToolStripSeparator
    Friend WithEvents ToolStrip1 As ToolStrip
    Friend WithEvents tsbtImportCommands As ToolStripButton
    Friend WithEvents tsbtExportCommands As ToolStripButton
    Friend WithEvents ToolStripSeparator2 As ToolStripSeparator
    Friend WithEvents tsbtClearCommands As ToolStripButton
    Friend WithEvents tbFileExtension As TextBox
    Friend WithEvents Label4 As Label
End Class
