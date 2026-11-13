Imports AutoUpdaterDotNET
Imports System.IO.Ports
Imports System.Net
Imports System.Management

Public Class SerialLaunch
    Private Sub SerialLaunch_Load(sender As Object, e As EventArgs) Handles MyBase.Load
        ThemeManager.ApplyTheme(Me)
        GetSerialPorts()
        If My.Settings.DefaultSerialBaudRate = "115200" Then rb115200.Checked = True Else rb9600.Checked = True
    End Sub
    Sub GetSerialPortNames()
        ' Show all available COM ports.
        lbSerial.Items.Clear()
        For Each sp As String In My.Computer.Ports.SerialPortNames
            lbSerial.Items.Add(sp)
        Next
    End Sub

    Private Sub GetSerialPorts()
        ' Alle verfügbaren COM-Ports erhalten
        Dim ports As String() = SerialPort.GetPortNames()
        lbSerial.Items.Clear()
        btLaunch.Enabled = False

        ' WMI-Abfrage für zusätzliche Informationen (Beschreibung)
        Dim searcher As New ManagementObjectSearcher("SELECT * FROM Win32_PnPEntity WHERE Name LIKE '%(COM%'")
        For Each queryObj As ManagementObject In searcher.Get()
            Dim portName As String = queryObj("Name").ToString()

            ' Nur die Portnummer (z.B. "COM3") extrahieren und Klammern entfernen
            Dim startIndex As Integer = portName.LastIndexOf("(COM")
            Dim comPort As String = portName.Substring(startIndex + 1, portName.IndexOf(")", startIndex) - startIndex - 1)
            ' Entferne den "(COMx)"-Teil aus der Beschreibung
            Dim portDescription As String = portName.Substring(0, startIndex).Trim()

            ' Füge den Portnamen und die Beschreibung zur ListBox hinzu
            lbSerial.Items.Add($"{comPort}: {portDescription}")
        Next
    End Sub


    Private Sub btLaunch_Click(sender As Object, e As EventArgs) Handles btLaunch.Click
        Dim pHelp As New ProcessStartInfo
        pHelp.FileName = "console.exe"

        Dim WindowName As String = "ACLI Serial"


        Dim selectedRadioButton As RadioButton = Nothing

        ' Durchlaufe alle Controls in der GroupBox
        For Each control As Control In gbBaudRate.Controls
            ' Überprüfe, ob es sich um einen RadioButton handelt
            If TypeOf control Is RadioButton Then
                Dim radio As RadioButton = CType(control, RadioButton)
                ' Überprüfe, ob der RadioButton ausgewählt ist
                If radio.Checked Then
                    selectedRadioButton = radio
                    Exit For ' Wenn ein aktiver RadioButton gefunden wurde, die Schleife beenden
                End If
            End If
        Next

        Dim BaudRate As String = selectedRadioButton.Text
        If BaudRate.Contains("custom") Then BaudRate = tbCustomBaudRate.Text

        Dim TempPort() As String = lbSerial.SelectedItem.Split(":")
        Dim TabName As String = TempPort(0)
        Dim ComPort As String = TempPort(0)

        Log.Debug("reuse -i """ & WindowName & """ -w """ & WindowName & """ -n " & TabName & " -r """ & " -n " & "serial: " & ComPort & "@" & BaudRate & """")
        Debug.Print("reuse -i """ & WindowName & """ -w """ & WindowName & """ -n " & TabName & " -r """ & " -n " & "serial:" & ComPort & "@" & BaudRate & """")
        pHelp.Arguments = "reuse -i """ & WindowName & """ -w """ & WindowName & """ -n " & TabName & " -r """ & " -n " & "serial:" & ComPort & "@" & BaudRate & """"
        'Debug.Print("reuse -i """ & "WindowName" & """ -w """ & "WindowName" & """ -n " & "TabName" & " -r """ & Mode & UserString & Sockets & Hosts & Porti & """")
        'pHelp.Arguments = "reuse -i """ & "WindowName" & """ -w """ & "WindowName" & """ -n " & "TabName" & " -r """ & Mode & UserString & Sockets & Hosts & Porti & """"
        pHelp.UseShellExecute = True
        pHelp.WindowStyle = ProcessWindowStyle.Normal
        Dim proc As Process = Process.Start(pHelp)

    End Sub

    Private Sub btRefresh_Click(sender As Object, e As EventArgs) Handles btRefresh.Click
        GetSerialPorts()
    End Sub

    Private Sub lbSerial_SelectedIndexChanged(sender As Object, e As EventArgs) Handles lbSerial.SelectedIndexChanged
        If lbSerial.SelectedIndex <> -1 Then
            btLaunch.Enabled = True
        Else
            btLaunch.Enabled = False
        End If
    End Sub

    Private Sub rbCustom_CheckedChanged(sender As Object, e As EventArgs) Handles rbCustom.CheckedChanged
        If rbCustom.Checked = True Then
            tbCustomBaudRate.Enabled = True
        Else
            tbCustomBaudRate.Enabled = False
        End If
    End Sub
End Class
