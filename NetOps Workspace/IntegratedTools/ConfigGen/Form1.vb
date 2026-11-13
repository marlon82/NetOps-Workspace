Imports System.Text.RegularExpressions


Public Class Form1
    Private Sub btAdd_Click(sender As Object, e As EventArgs) Handles tsbtAdd.Click
        AddColumn()
    End Sub

    Sub AddColumn()
        Dim cnt As Integer = GetTBCount()
        'cnt += 1

        Dim tb_width As Integer = txt_0.Size.Width
        Dim tb_height As Integer = txt_0.Size.Height

        Dim Space As Integer = cnt * 10

        Dim textbox_dyn As New TextBox
        textbox_dyn.Name = "txt_" & cnt
        textbox_dyn.Multiline = True
        textbox_dyn.Size = New Size(txt_0.Size.Width, tb_height)
        textbox_dyn.Location = New Point(10 + (cnt * tb_width + Space), 43)
        AddHandler textbox_dyn.TextChanged, AddressOf Me.LabelTextChanged
        textbox_dyn.Anchor = AnchorStyles.Top + AnchorStyles.Bottom + AnchorStyles.Left
        textbox_dyn.ScrollBars = ScrollBars.Vertical
        SplitContainer2.Panel2.Controls.Add(textbox_dyn)

        Dim label_dyn As New Label
        label_dyn.Name = "lbl_" & cnt
        label_dyn.Text = "lines: 0"
        label_dyn.Size = New Size(60, 15)
        label_dyn.Location = New Point(100 + (cnt * tb_width + Space), 25)
        SplitContainer2.Panel2.Controls.Add(label_dyn)


        Dim label_dyn2 As New Label
        label_dyn2.Name = "lblpercent_" & cnt
        label_dyn2.Text = "%" & cnt + 1
        label_dyn2.Size = New Size(25, 15)
        label_dyn2.Location = New Point(40 + (cnt * tb_width + Space), 25)
        SplitContainer2.Panel2.Controls.Add(label_dyn2)
        tsbtDel.Enabled = True
        'Dim button_dyn As New Button
        'button_dyn.Name = "btnDelete_" & cnt
        'button_dyn.Text = "-"
        'button_dyn.Size = New Size(25, 21)
        'button_dyn.Location = New Point(12 + (cnt * tb_width + Space), 10)
        'AddHandler button_dyn.Click, AddressOf Me.btnDelete_Click
        'SplitContainer2.Panel2.Controls.Add(button_dyn)

    End Sub

    Function GetTBCount()
        Dim cnt As Integer = 0
        For Each c In SplitContainer2.Panel2.Controls
            If TypeOf c Is TextBox Then cnt = cnt + 1
        Next
        Return cnt
    End Function

    Private Sub btnDelete_Click(ByVal sender As Object, ByVal e As EventArgs)
        'Reference the Button which was clicked.
        Dim button As Button = CType(sender, Button)

        'Determine the Index of the Button.
        Dim index As Integer = Integer.Parse(button.Name.Split("_")(1))

        'Find the TextBox using Index and remove it.
        SplitContainer2.Panel2.Controls.Remove(SplitContainer2.Panel2.Controls.Find(("txt_" & index), True)(0))
        SplitContainer2.Panel2.Controls.Remove(SplitContainer2.Panel2.Controls.Find(("lbl_" & index), True)(0))

        'Remove the Button.
        SplitContainer2.Panel2.Controls.Remove(button)

    End Sub



    Private Sub btGenerate_Click(sender As Object, e As EventArgs) Handles btGenerate.Click
        Dim proceed As Boolean = True

        If proceed = True Then
            Dim SplitFileFolder As String = Environment.CurrentDirectory
            If cbWrite2File.Checked = True Then

                If cbSplitFiles.Checked = True Then
                    Dim fbd As New FolderBrowserDialog
                    fbd.SelectedPath = Environment.CurrentDirectory
                    If fbd.ShowDialog = DialogResult.OK Then
                        SplitFileFolder = fbd.SelectedPath
                    End If
                Else

                End If


            End If



            Dim StringBuild As System.Text.StringBuilder = New System.Text.StringBuilder()
            Dim Commands() As String = tbCommand.Lines



            Dim Arr(0, 0) As String
            Dim ColumnCount As Integer = GetTBCount() - 1
            Dim RowCount As Integer = CountCharacter(txt_0.Text, vbCrLf)

            ReDim Arr(ColumnCount, RowCount)

            Dim txtcount As Integer = 0

            For Each c In SplitContainer2.Panel2.Controls
                If TypeOf c Is TextBox Then
                    Dim tarr() As String = c.lines
                    For i = 0 To tarr.Length - 1
                        Arr(txtcount, i) = tarr(i)

                    Next
                    txtcount += 1
                End If
            Next
            Dim CounterRegexString As String = "(%\d*\+\+[a-z|A-Z]*%)"
            Dim additionRegexString As String = "%\d*\+(\d*)"

            Dim Countercount As Integer = 0
            Dim MatchesCounter As MatchCollection = Regex.Matches(tbCommand.Text, CounterRegexString)
            Countercount = Regex.Matches(tbCommand.Text, CounterRegexString).Count
            Dim dictionary As New Dictionary(Of String, Integer)
            Dim TempSplitMatch() As String
            Dim TempMatch As String = ""
            For Each match In MatchesCounter
                TempMatch = match.ToString.Replace("%", "")
                TempSplitMatch = TempMatch.Split("++")
                If Not dictionary.ContainsKey(TempSplitMatch(1)) Then dictionary.Add(TempSplitMatch(1), TempSplitMatch(0))
            Next


            Dim Tempdictionary As New Dictionary(Of String, Integer)(dictionary)

            Dim TempCommand As String = Nothing
            Dim SplitStringBuild As System.Text.StringBuilder = New System.Text.StringBuilder()
            Dim TempSlitFilename As String = Nothing
            Dim MatchKey As String = Nothing
            Dim MatchValue As Integer = 0
            For iArrColumn As Integer = Arr.GetLowerBound(1) To Arr.GetUpperBound(1)
                For x = 0 To Commands.Length - 1
                    TempCommand = Commands(x)
                    Dim MatchCounter As Match = Regex.Match(TempCommand, CounterRegexString)
                    If MatchCounter.Success Then
                        TempMatch = MatchCounter.ToString.Replace("%", "")
                        TempSplitMatch = TempMatch.Split("++")
                        MatchKey = TempSplitMatch(1)
                        MatchValue = dictionary(MatchKey)
                        TempCommand = TempCommand.Replace(MatchCounter.ToString, MatchValue)
                        dictionary(MatchKey) = MatchValue + 1
                        Debug.Print(dictionary(MatchKey))
                    End If


                    Dim AdditionCounter As Match = Regex.Match(TempCommand, additionRegexString)
                    If AdditionCounter.Success Then
                        MatchValue = AdditionCounter.Groups(1).Value
                        For iArrRow As Integer = Arr.GetLowerBound(0) To Arr.GetUpperBound(0)
                            TempCommand = TempCommand.Replace(AdditionCounter.ToString, MatchValue + Arr(iArrRow, iArrColumn))
                        Next
                    End If


                    For iArrRow As Integer = Arr.GetLowerBound(0) To Arr.GetUpperBound(0)
                        TempCommand = TempCommand.Replace("%" & iArrRow + 1, Arr(iArrRow, iArrColumn))
                        If iArrRow = 0 Then TempSlitFilename = Arr(iArrRow, iArrColumn)
                    Next
                    If cbAddvbcrlf.Checked = True Then StringBuild.AppendLine(TempCommand) Else StringBuild.Append(TempCommand)
                    If cbAddvbcrlf.Checked = True Then SplitStringBuild.AppendLine(TempCommand) Else SplitStringBuild.Append(TempCommand)




                Next
                If cbSplitFiles.Checked = True Then
                    Dim FileExtension As String = Nothing
                    If tbFileExtension.Text.Length >= 1 Then FileExtension = tbFileExtension.Text Else FileExtension = "txt"
                    Dim sw As New IO.StreamWriter(TempSlitFilename & "." & FileExtension, False)
                    sw.Write(SplitStringBuild.ToString)
                    sw.Close()
                End If




                SplitStringBuild.Clear()
            Next


            tbOutput.Text = StringBuild.ToString
            If cbWrite2File.Checked = True Then

                If cbSplitFiles.Checked = True Then

                Else
                    Dim sfd As New SaveFileDialog
                    sfd.InitialDirectory = Environment.CurrentDirectory
                    sfd.Filter = "text File (*.txt) | *.txt"
                    If sfd.ShowDialog = DialogResult.OK Then
                        Dim sw As New IO.StreamWriter(sfd.FileName, False)
                        sw.Write(StringBuild.ToString)
                        sw.Close()
                    End If
                End If


            End If

        End If

    End Sub

    Private Sub LabelTextChanged(sender As Object, e As EventArgs) Handles txt_0.TextChanged

        Dim textbox As TextBox = CType(sender, TextBox)
        Dim index As Integer = Integer.Parse(textbox.Name.Split("_")(1))

        For Each c In SplitContainer2.Panel2.Controls
            If TypeOf c Is Label Then
                If c.name = "lbl_" & index Then
                    c.Text = "lines: " & CountCharacter(textbox.Text, vbCrLf) + 1
                    Exit For
                End If
            End If
        Next

    End Sub
    Public Function CountCharacter(ByVal value As String, ByVal ch As Char) As Integer
        Dim cnt As Integer = 0
        For Each c As Char In value
            If c = ch Then cnt += 1
        Next
        Return cnt
    End Function
    Private Sub Form1_Load(sender As Object, e As EventArgs) Handles MyBase.Load
        'TempFill()


    End Sub


    Sub TempFill()
        For i = 0 To 2
            AddColumn()
        Next
        Dim lines As Integer = 6
        Dim txtcount As Integer = 0
        Dim tempval As Double = 0
        Dim NewLine As String = Environment.NewLine
        For Each c In SplitContainer2.Panel2.Controls
            If TypeOf c Is TextBox Then
                For v = 0 To lines - 1
                    tempval = v + 10 * txtcount
                    If v = 0 Then c.text = txtcount & "_" & tempval Else c.text = c.text & NewLine & txtcount & "_" & tempval
                Next

                txtcount += 1
            End If
        Next
    End Sub


    Private Sub btDelete_Click(sender As Object, e As EventArgs) Handles tsbtDel.Click
        DeleteColumn()
    End Sub

    Sub DeleteColumn()

        'Determine the Index of the Button.
        Dim index As Integer = GetTBCount() - 1

        If index >= 1 Then
            'Find the TextBox using Index and remove it.
            SplitContainer2.Panel2.Controls.Remove(SplitContainer2.Panel2.Controls.Find(("txt_" & index), True)(0))
            SplitContainer2.Panel2.Controls.Remove(SplitContainer2.Panel2.Controls.Find(("lbl_" & index), True)(0))
            SplitContainer2.Panel2.Controls.Remove(SplitContainer2.Panel2.Controls.Find(("lblpercent_" & index), True)(0))

        End If
        If GetTBCount() - 1 = 0 Then tsbtDel.Enabled = False

    End Sub

    Private Sub btImport_Click(sender As Object, e As EventArgs) Handles tsbtImport.Click
        Dim ofd As New OpenFileDialog
        ofd.InitialDirectory = Environment.CurrentDirectory
        ofd.Filter = "Semikolon speparated text Files (*.txt, *.csv) | *.txt;*.csv"
        If ofd.ShowDialog = DialogResult.OK Then
            Clear()
            Dim txtReader As IO.TextReader = New IO.StreamReader(ofd.FileName)
            Dim stringList As New List(Of String)
            Dim str As String = ""
            Dim FirstLine As Boolean = True
            Dim SplitLine() As String
            Dim rowcount As Integer = 0
            Dim newline As String = Environment.NewLine
            While True
                str = txtReader.ReadLine
                If str Is Nothing Then
                    Exit While
                Else

                    If FirstLine = True Then
                        Debug.Print(str.Split(";").Length)
                        For i = 1 To str.Split(";").Length - 1
                            AddColumn()
                        Next
                        FirstLine = False
                    End If
                    SplitLine = str.Split(";")
                    Dim txtcount As Integer = 0
                    For Each c In SplitContainer2.Panel2.Controls
                        If TypeOf c Is TextBox Then
                            If rowcount = 0 Then c.text = SplitLine(txtcount) Else c.text = c.text & newline & SplitLine(txtcount)
                            txtcount += 1
                        End If
                    Next

                    rowcount += 1
                End If
            End While
        End If
    End Sub

    Private Sub tsbtExport_Click(sender As Object, e As EventArgs) Handles tsbtExport.Click
        Dim sfd As New SaveFileDialog
        sfd.InitialDirectory = Environment.CurrentDirectory
        sfd.Filter = "text File (*.txt) | *.txt"

        If sfd.ShowDialog = DialogResult.OK Then

            Dim Arr(0, 0) As String
            Dim ColumnCount As Integer = GetTBCount() - 1
            Dim RowCount As Integer = CountCharacter(txt_0.Text, vbCrLf)

            ReDim Arr(ColumnCount, RowCount)

            Dim txtcount As Integer = 0

            For Each c In SplitContainer2.Panel2.Controls
                If TypeOf c Is TextBox Then
                    Dim tarr() As String = c.lines
                    For i = 0 To tarr.Length - 1
                        Arr(txtcount, i) = tarr(i)

                    Next
                    txtcount += 1
                End If
            Next

            Dim TempLine As String = Nothing
            Dim StringBuild As System.Text.StringBuilder = New System.Text.StringBuilder()

            For iArrColumn As Integer = Arr.GetLowerBound(1) To Arr.GetUpperBound(1)
                TempLine = ""
                For iArrRow As Integer = Arr.GetLowerBound(0) To Arr.GetUpperBound(0)
                    If iArrRow = 0 Then
                        TempLine = Arr(iArrRow, iArrColumn)
                    Else
                        TempLine = TempLine & ";" & Arr(iArrRow, iArrColumn)
                    End If
                Next
                StringBuild.AppendLine(TempLine)
            Next

            Dim sw As New IO.StreamWriter(sfd.FileName, False)
            sw.Write(StringBuild.ToString)
            sw.Close()
        End If
    End Sub

    Private Sub tsbtClear_Click(sender As Object, e As EventArgs) Handles tsbtClear.Click
        Clear()
    End Sub

    Sub Clear()
        txt_0.Text = ""
        For i = 1 To GetTBCount()
            DeleteColumn()
        Next
    End Sub

    Private Sub cbWrite2File_CheckedChanged(sender As Object, e As EventArgs) Handles cbWrite2File.CheckedChanged
        If cbWrite2File.Checked = True Then
            cbSplitFiles.Enabled = True
            tbFileExtension.Enabled = True
            Label4.Enabled = True
        Else
            cbSplitFiles.Enabled = False
            tbFileExtension.Enabled = False
            Label4.Enabled = False
        End If
    End Sub

    Private Sub tsbtClearCommands_Click(sender As Object, e As EventArgs) Handles tsbtClearCommands.Click
        tbCommand.Text = ""
    End Sub

    Private Sub tsbtImportCommands_Click(sender As Object, e As EventArgs) Handles tsbtImportCommands.Click
        Dim ofd As New OpenFileDialog
        ofd.InitialDirectory = Environment.CurrentDirectory
        ofd.Filter = "Semikolon speparated text Files (*.txt, *.csv) | *.txt;*.csv"
        If ofd.ShowDialog = DialogResult.OK Then
            tbCommand.Text = ""
            Dim txtReader As IO.TextReader = New IO.StreamReader(ofd.FileName)

            Dim newline As String = Environment.NewLine

            tbCommand.Text = txtReader.ReadToEnd

        End If
    End Sub

    Private Sub tsbtExportCommands_Click(sender As Object, e As EventArgs) Handles tsbtExportCommands.Click
        Dim sfd As New SaveFileDialog

        sfd.InitialDirectory = Environment.CurrentDirectory
        sfd.Filter = "text File (*.txt) | *.txt"
        If sfd.ShowDialog = DialogResult.OK Then
            Dim sw As New IO.StreamWriter(sfd.FileName, False)
            sw.Write(tbCommand.Text)
            sw.Close()
        End If
    End Sub

    Private Sub tbCommand_TextChanged(sender As Object, e As EventArgs) Handles tbCommand.TextChanged

    End Sub
End Class
Module ArrayExtensions
    <System.Runtime.CompilerServices.Extension()>
    Public Sub LoadValues(Of T)(arrayToFill As T(,), rowIndex As Int32, ParamArray items() As Array)
        For Each ar As Array In items
            Dim colIndex As Int32 = CInt(ar.GetValue(0))
            Dim val As T = CType(ar.GetValue(1), T)
            arrayToFill(rowIndex, colIndex) = val
        Next
    End Sub
End Module