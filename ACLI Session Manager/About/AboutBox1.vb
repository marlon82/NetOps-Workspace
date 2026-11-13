Imports System.IO
Imports System.Net
Imports System.Reflection

Public NotInheritable Class AboutBox1
    Private tempHtmlFile As String ' Stores the temp file path

    Private Sub AboutBox1_Load(ByVal sender As System.Object, ByVal e As System.EventArgs) Handles MyBase.Load
        ThemeManager.ApplyTheme(Me)
        ' Legen Sie den Titel des Formulars fest.
        Dim ApplicationTitle As String
        If My.Application.Info.Title <> "" Then
            ApplicationTitle = My.Application.Info.Title
        Else
            ApplicationTitle = System.IO.Path.GetFileNameWithoutExtension(My.Application.Info.AssemblyName)
        End If
        Me.Text = String.Format("Info {0}", ApplicationTitle)
        ' Initialisieren Sie den gesamten Text, der im Infofeld angezeigt wird.
        ' TODO: Die Assemblyinformationen der Anwendung im Bereich "Anwendung" des Dialogfelds für die 
        '    Projekteigenschaften (im Menü "Projekt") anpassen.
        Me.LabelProductName.Text = My.Application.Info.ProductName
        Me.LabelVersion.Text = String.Format("Version {0}", My.Application.Info.Version.ToString)
        Me.LabelCopyright.Text = My.Application.Info.Copyright
        Me.LabelCompanyName.Text = My.Application.Info.CompanyName

        Dim version As Version = Assembly.GetExecutingAssembly().GetName().Version
        Dim formattedVersion As String = $"v{version.Major}.{version.Minor}.{version.Build}.{version.Revision.ToString("D3")}"
        Console.WriteLine(formattedVersion)
        Dim url As String = "https://github.com/marlon82/ACLI-Session-Manager/releases/download/" & formattedVersion & "/ACLISessionMgr.html" ' Change to your desired URL
        tempHtmlFile = DownloadHtmlToTemp(url)

        If Not String.IsNullOrEmpty(tempHtmlFile) Then
            WebBrowser1.Navigate(tempHtmlFile)
        Else
            'MessageBox.Show("Failed to download HTML file.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error)
        End If
    End Sub

    Private Function DownloadHtmlToTemp(url As String) As String
        Try
            Dim client As New WebClient()
            Dim tempPath As String = Path.Combine(Path.GetTempPath(), "tempfile.html")

            client.DownloadFile(url, tempPath)
            Return tempPath ' Return the downloaded file path
        Catch ex As Exception
            'MessageBox.Show("Error downloading file: " & ex.Message)
            Return String.Empty
        End Try
    End Function

    Private Sub OKButton_Click(ByVal sender As System.Object, ByVal e As System.EventArgs) Handles OKButton.Click
        Me.Close()
    End Sub

End Class
