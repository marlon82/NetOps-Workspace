Public Class SettingsFrm
    Private Sub tsbtsave_Click(sender As Object, e As EventArgs) Handles tsbtsave.Click
        Dim allCWItems As String = String.Join(";", cbCW.Items.Cast(Of String)())
        If rbDoubleClickActionLaunch.Checked = True Then My.Settings.DoubleClickAction = "launch" Else My.Settings.DoubleClickAction = "edit"
        If rbInteractive.Checked = True Then My.Settings.DefaultMode = "Interactive" Else My.Settings.DefaultMode = "Transparent"
        If cbSaveXIQSECreds.Checked = True Then My.Settings.SaveXIQSECreds = True Else My.Settings.SaveXIQSECreds = False
        My.Settings.LogLevel = cbLogLevel.SelectedItem
        My.Settings.ChecforUpdateonStartup = cbCheckforUpdateonStartup.Checked
        My.Settings.QuickLaunchWindowOpen = cbQuickLaunchKeepWindowOpen.Checked
        My.Settings.QuickLaunchProtocol = "1"
        My.Settings.DefaultFolderPath = tbFolderPath.Text
        My.Settings.RDPResolution = cbRDPResolution.SelectedItem
        My.Settings.SecureCRTImportOnlysshtelntrdp = cbSecureCRTImportOnlytelnetsshrdp.Checked
        My.Settings.XIQSESyncClearSessions = cbXIQSESyncClearSessions.Checked
        My.Settings.XIQSEignoreFamily = cbXIQSEignoreFamily.Checked
        My.Settings.XIQSEignoreFamilyList = tbXIQSEignoreFamily.Text
        If rb115200.Checked = True Then My.Settings.DefaultSerialBaudRate = "115200" Else My.Settings.DefaultSerialBaudRate = "9600"
        My.Settings.ContainingWindow = allCWItems
        Me.Close()
    End Sub

    Private Sub Settings_Load(sender As Object, e As EventArgs) Handles MyBase.Load
        ThemeManager.ApplyTheme(Me)
        If My.Settings.DoubleClickAction = "launch" Then rbDoubleClickActionLaunch.Checked = True Else rbDoubleClickActionEdit.Checked = True
        If My.Settings.DefaultMode = "Interactive" Then rbInteractive.Checked = True Else rbTransparent.Checked = True
        If My.Settings.DefaultSerialBaudRate = "115200" Then rb115200.Checked = True Else rb9600.Checked = True
        If My.Settings.SaveXIQSECreds = True Then cbSaveXIQSECreds.Checked = True Else cbSaveXIQSECreds.Checked = False
        If My.Settings.XIQSESyncClearSessions = True Then cbXIQSESyncClearSessions.Checked = True Else cbXIQSESyncClearSessions.Checked = False
        If My.Settings.XIQSEignoreFamily = True Then cbXIQSEignoreFamily.Checked = True Else cbXIQSEignoreFamily.Checked = False
        If Not String.IsNullOrWhiteSpace(My.Settings.ContainingWindow) Then
            ' Split the string back into an array
            Dim itemsArray As String() = My.Settings.ContainingWindow.Split(";"c)

            ' Clear existing items and add the loaded ones
            cbCW.Items.Clear()
            cbCW.Items.AddRange(itemsArray)
        End If
        tbXIQSEignoreFamily.Text = My.Settings.XIQSEignoreFamilyList
        cbSecureCRTImportOnlytelnetsshrdp.Checked = My.Settings.SecureCRTImportOnlysshtelntrdp
        tbFolderPath.Text = My.Settings.DefaultFolderPath
        cbQuickLaunchKeepWindowOpen.Checked = My.Settings.QuickLaunchWindowOpen
        cbLogLevel.SelectedItem = My.Settings.LogLevel
        cbCheckforUpdateonStartup.Checked = My.Settings.ChecforUpdateonStartup
        cbRDPResolution.SelectedItem = My.Settings.RDPResolution
    End Sub

    Private Sub tsbtclose_Click(sender As Object, e As EventArgs) Handles tsbtclose.Click
        Me.Close()
    End Sub

    Private Sub btFolderPath_Click(sender As Object, e As EventArgs) Handles btFolderPath.Click
        Dim fbd As New FolderBrowserDialog
        fbd.Description = "Please select the default folder for saving sessions and profiles"
        fbd.RootFolder = Environment.SpecialFolder.UserProfile
        fbd.SelectedPath = My.Settings.DefaultFolderPath
        If fbd.ShowDialog = DialogResult.OK Then
            tbFolderPath.Text = fbd.SelectedPath
        End If
    End Sub

    Private Sub cbXIQSEignoreFamily_CheckedChanged(sender As Object, e As EventArgs) Handles cbXIQSEignoreFamily.CheckedChanged
        If cbXIQSEignoreFamily.Checked = True Then
            tbXIQSEignoreFamily.Enabled = True
        Else
            tbXIQSEignoreFamily.Enabled = False
        End If
    End Sub

    Private Sub btCWadd_Click(sender As Object, e As EventArgs) Handles btCWadd.Click
        Dim prompt As String = "Please enter the new entry:"
        Dim title As String = "Add New Entry"
        Dim userInput As String = InputBox(prompt, title, "")

        If Not String.IsNullOrWhiteSpace(userInput) Then
            ' Check if item already exists (case-insensitive)
            If Not cbCW.Items.Cast(Of String)().Any(Function(s) s.Equals(userInput, StringComparison.OrdinalIgnoreCase)) Then
                cbCW.Items.Add(userInput)
                cbCW.SelectedItem = userInput
            Else
                MessageBox.Show("This entry already exists.", "Duplicate", MessageBoxButtons.OK, MessageBoxIcon.Exclamation)
            End If
        End If
    End Sub

    Private Sub btCWdel_Click(sender As Object, e As EventArgs) Handles btCWdel.Click
        ' Check if an item is selected
        If cbCW.SelectedIndex <> -1 Then
            Dim selectedItem As String = cbCW.SelectedItem.ToString()

            ' Ask for confirmation before deleting
            Dim result As DialogResult = MessageBox.Show($"Are you sure you want to remove '{selectedItem}' from the list?",
                                                         "Confirm Deletion",
                                                         MessageBoxButtons.YesNo,
                                                         MessageBoxIcon.Question)

            If result = DialogResult.Yes Then
                ' Remove the item
                cbCW.Items.RemoveAt(cbCW.SelectedIndex)

                ' Optional: Clear the selection or select the first item
                cbCW.Text = ""

                MessageBox.Show("Item has been successfully removed.", "Item Removed", MessageBoxButtons.OK, MessageBoxIcon.Information)
            End If
        Else
            ' If nothing is selected
            MessageBox.Show("Please select an item from the list to delete.", "No Selection", MessageBoxButtons.OK, MessageBoxIcon.Warning)
        End If
    End Sub


End Class
