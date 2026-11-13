Public Class XIQ_SE_import
    Private Sub btcancel_Click(sender As Object, e As EventArgs) Handles btcancel.Click
        Me.Close()
    End Sub

    Private Sub btimport_Click(sender As Object, e As EventArgs) Handles btimport.Click
        import()

    End Sub


    Sub clearDialog()
        tbxiquser.Text = ""
        tbxiqpassword.Text = ""
        tbxiqimportfolder.Text = ""
        tbUrl.Text = ""
        tbsessionpassword.Text = ""
        tbsessionuser.Text = ""
        cbImportProfiles.Checked = False
        cbsessioncreds.Checked = False
        tscbSavedSessions.SelectedText = ""
    End Sub

    Sub import()
        If tbUrl.Text IsNot "" And tbxiquser.Text IsNot "" And tbxiqpassword.Text IsNot "" And tbxiqimportfolder.Text IsNot "" Then

            XIQInput.XMCServer = "https://" & tbUrl.Text & ":8443"
            XIQInput.XMCIP = tbUrl.Text
            XIQInput.XMCUser = tbxiquser.Text
            XIQInput.XMCPassword = tbxiqpassword.Text
            XIQInput.NewFolderName = tbxiqimportfolder.Text
            XIQInput.SessionCreds = cbsessioncreds.Checked
            XIQInput.SessionUser = tbsessionuser.Text
            XIQInput.SessionPassword = tbsessionpassword.Text
            XIQInput.ImportProfiles = cbImportProfiles.Checked
            XIQInput.SaveXIQSECreds = My.Settings.SaveXIQSECreds

            bgwXIQSEImport.RunWorkerAsync()
        Else
            MsgBox("The XIQ-SE URL, Username, Password and the folder name inputs are needed!", MsgBoxStyle.Information)
        End If
    End Sub
    Sub ChangeState(ByVal Fin As Boolean, Optional ByVal success As Boolean = False, Optional ByVal message As String = "")
        Select Case Fin
            Case True
                pbXIQ.Visible = False
                btimport.Enabled = True
                btcancel.Enabled = True
                If success = True Then tsslXIQ.Text = "import successfull" Else tsslXIQ.Text = "failure - " & message
            Case False
                pbXIQ.Visible = True
                btimport.Enabled = False
                btcancel.Enabled = False
                tsslXIQ.Text = "import in Progress"
        End Select
    End Sub

    Private Sub tbxiqimportfolder_KeyDown(sender As Object, e As KeyEventArgs) Handles tbxiqimportfolder.KeyDown
        If e.KeyCode = Keys.Enter Then
            import()
        End If
    End Sub

    Private Sub cbsessioncreds_CheckedChanged(sender As Object, e As EventArgs) Handles cbsessioncreds.CheckedChanged
        If cbsessioncreds.Checked = True Then
            gbsessioncreds.Enabled = True
        Else
            gbsessioncreds.Enabled = False
        End If
    End Sub

    Private Sub XIQ_SE_import_Load(sender As Object, e As EventArgs) Handles MyBase.Load
        ThemeManager.ApplyTheme(Me)
        LoadIPsIntoComboBox()
        clearDialog()
    End Sub

    Public Sub LoadIPsIntoComboBox()
        Dim logins As List(Of SecureXIQSEStorage.LoginData) = SecureXIQSEStorage.LoadLoginData(XIQSESecureStorageFile)

        tscbSavedSessions.Items.Clear() ' Vorherige Daten entfernen
        For Each login In logins
            tscbSavedSessions.Items.Add(login.IP)
        Next
    End Sub

    Private Sub tscbSavedSessions_SelectedIndexChanged(sender As Object, e As EventArgs) Handles tscbSavedSessions.SelectedIndexChanged
        Dim selectedIP As String = tscbSavedSessions.SelectedItem.ToString()
        Dim loginData As SecureXIQSEStorage.LoginData = SecureXIQSEStorage.GetLoginDataByIP(XIQSESecureStorageFile, selectedIP)

        If loginData IsNot Nothing Then
            tbUrl.Text = loginData.IP
            tbxiquser.Text = loginData.User
            tbxiqpassword.Text = loginData.Password
            tbxiqimportfolder.Text = loginData.Path
            cbsessioncreds.Checked = loginData.SessionCreds
            tbsessionuser.Text = loginData.SessionUser
            tbsessionpassword.Text = loginData.SessionPassword
            cbImportProfiles.Checked = loginData.ImportProfiles
        End If
    End Sub

    Private Sub btLoadXIQSECreds_Click(sender As Object, e As EventArgs) Handles btLoadXIQSECreds.Click
        Dim loginData As SecureXIQSEStorage.LoginData = SecureXIQSEStorage.GetLoginDataByIP(XIQSESecureStorageFile, tbUrl.Text)

        If loginData IsNot Nothing Then
            tbxiquser.Text = loginData.User
            tbxiqpassword.Text = loginData.Password
            tbxiqimportfolder.Text = loginData.Path
            cbsessioncreds.Checked = loginData.SessionCreds
            tbsessionuser.Text = loginData.SessionUser
            tbsessionpassword.Text = loginData.SessionPassword
            cbImportProfiles.Checked = loginData.ImportProfiles
        Else
            MsgBox("No XIQ-SE credentials found", vbOKOnly, "not found")
        End If

    End Sub

    Private Sub tscbSavedSessions_Click(sender As Object, e As EventArgs) Handles tscbSavedSessions.Click

    End Sub
End Class
