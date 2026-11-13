Public Class XIQ_SE_ProfileEntry
    Public EditEntry As Boolean = False
    Public EditIP As String = ""
    Private Sub tsbtcancel_Click(sender As Object, e As EventArgs) Handles tsbtcancel.Click
        Me.Close()
    End Sub

    Private Sub tsbtsave_Click(sender As Object, e As EventArgs) Handles tsbtsave.Click
        Dim newEntry As New SecureXIQSEStorage.LoginData With {
                            .IP = tbUrl.Text,
                            .User = tbxiquser.Text,
                            .Password = tbxiqpassword.Text,
                            .Path = tbxiqimportfolder.Text,
                            .SessionCreds = cbsessioncreds.Checked,
                            .SessionUser = tbsessionuser.Text,
                            .SessionPassword = tbsessionpassword.Text,
                            .ImportProfiles = cbImportProfiles.Checked
                        }
        SecureXIQSEStorage.AddOrUpdateLoginData(XIQSESecureStorageFile, newEntry)
        XIQ_SE_ProfileManager.loadProfiles()
        Me.Close()

    End Sub

    Private Sub cbsessioncreds_CheckedChanged(sender As Object, e As EventArgs) Handles cbsessioncreds.CheckedChanged
        If cbsessioncreds.Checked = True Then
            gbsessioncreds.Enabled = True
        Else
            gbsessioncreds.Enabled = False
        End If
    End Sub

    Private Sub ProfileEntry_Load(sender As Object, e As EventArgs) Handles MyBase.Load
        ThemeManager.ApplyTheme(Me)
        If EditEntry = True Then
            Dim loginData As SecureXIQSEStorage.LoginData = SecureXIQSEStorage.GetLoginDataByIP(XIQSESecureStorageFile, EditIP)

            Me.Text = EditIP
            tbUrl.Text = EditIP
            tbxiquser.Text = loginData.User
            tbxiqpassword.Text = loginData.Password
            tbxiqimportfolder.Text = loginData.Path
            cbsessioncreds.Checked = loginData.SessionCreds
            tbsessionuser.Text = loginData.SessionUser
            tbsessionpassword.Text = loginData.SessionPassword
            cbImportProfiles.Checked = loginData.ImportProfiles

        Else
            Me.Text = "new XIQ-SE Profile"
            tbUrl.Text = ""
            tbxiquser.Text = ""
            tbxiqpassword.Text = ""
            cbsessioncreds.Checked = False
            tbsessionuser.Text = ""
            tbsessionpassword.Text = ""
            cbImportProfiles.Checked = False
            tbxiqimportfolder.Text = ""
        End If
    End Sub
End Class
