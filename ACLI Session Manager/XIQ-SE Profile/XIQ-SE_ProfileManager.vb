Public Class XIQ_SE_ProfileManager

    Public selectedrowID As Integer = 0
    Private Sub XIQ_SE_ProfileManager_Load(sender As Object, e As EventArgs) Handles MyBase.Load
        ThemeManager.ApplyTheme(Me)
        loadProfiles()
    End Sub
    Sub loadProfiles()
        Dim logins As List(Of SecureXIQSEStorage.LoginData) = SecureXIQSEStorage.LoadLoginData(XIQSESecureStorageFile)

        dgvProfiles.DataSource = logins
    End Sub
    Private Sub tsbtEdit_Click(sender As Object, e As EventArgs) Handles tsbtEdit.Click
        Dim ip As String = dgvProfiles.SelectedRows(0).Cells(0).Value.ToString
        If Not ip = Nothing Then
            XIQ_SE_ProfileEntry.EditEntry = True
            XIQ_SE_ProfileEntry.EditIP = ip
            XIQ_SE_ProfileEntry.Show()
        End If
        dgvProfiles.Columns(3).Visible = False
    End Sub

    Private Sub tsbtNew_Click(sender As Object, e As EventArgs) Handles tsbtNew.Click
        XIQ_SE_ProfileEntry.Show()
    End Sub

    Private Sub dgvProfiles_CellClick(sender As Object, e As DataGridViewCellEventArgs) Handles dgvProfiles.CellClick
        'Dim index As Integer
        'index = e.RowIndex
        'Dim selectedRow As DataGridViewRow
        'selectedRow = dgvProfiles.Rows(e.RowIndex)
        'selectedrowID = selectedRow.Cells(0).Value.ToString
    End Sub

    Private Sub tsbDelete_Click(sender As Object, e As EventArgs) Handles tsbDelete.Click

        If MsgBox("Do you really want to delete XIQ SE Profile " & dgvProfiles.SelectedRows(0).Cells(0).Value.ToString & "?", MsgBoxStyle.YesNoCancel, "Delete XIQ-SE Profile") = MsgBoxResult.Yes Then
            SecureXIQSEStorage.DeleteLoginData(dgvProfiles.SelectedRows(0).Cells(0).Value.ToString, XIQSESecureStorageFile)
            loadProfiles()
        End If

    End Sub
End Class
