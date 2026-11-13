Imports System.IO

Public Class ModernSessionTreeView
    Inherits CodersLab.Windows.Controls.TreeView

    Private ReadOnly metadataCache As New Dictionary(Of String, SessionMetadata)(StringComparer.OrdinalIgnoreCase)

    Public Sub New()
        DrawMode = TreeViewDrawMode.OwnerDrawText
        ItemHeight = 52
        Indent = 28
        ShowLines = False
        ShowRootLines = False
        HideSelection = False
        HotTracking = True
        BorderStyle = BorderStyle.None
        Font = New Font("Segoe UI", 10.0!, FontStyle.Regular)
    End Sub

    Public Sub ClearMetadataCache()
        metadataCache.Clear()
        Invalidate()
    End Sub

    Protected Overrides Sub OnDrawNode(e As DrawTreeNodeEventArgs)
        Dim isSelected = (e.State And TreeNodeStates.Selected) = TreeNodeStates.Selected
        Dim rowBounds As New Rectangle(e.Bounds.X, e.Bounds.Y, Math.Max(1, ClientSize.Width - e.Bounds.X), e.Bounds.Height)
        Dim background = If(isSelected, ThemeManager.AccentColor, BackColor)
        Using brush As New SolidBrush(background)
            e.Graphics.FillRectangle(brush, rowBounds)
        End Using

        Dim nodePath = Convert.ToString(e.Node.Tag)
        Dim isFolder = String.IsNullOrEmpty(nodePath) OrElse nodePath.EndsWith(FolderSessionIni, StringComparison.OrdinalIgnoreCase)
        Dim titleColor = If(isSelected, Color.White, ForeColor)
        Dim secondaryColor = If(isSelected, Color.FromArgb(225, 240, 255), If(ThemeManager.IsDarkMode, Color.FromArgb(174, 178, 190), Color.FromArgb(92, 99, 112)))
        Dim titleFont = If(isFolder, New Font(Font, FontStyle.Bold), New Font(Font, FontStyle.Regular))

        TextRenderer.DrawText(e.Graphics, e.Node.Text, titleFont,
                              New Rectangle(e.Bounds.X + 4, e.Bounds.Y + If(isFolder, 14, 5), rowBounds.Width - 12, 22),
                              titleColor, TextFormatFlags.EndEllipsis Or TextFormatFlags.VerticalCenter)
        titleFont.Dispose()

        If Not isFolder AndAlso File.Exists(nodePath) Then
            Dim metadata = GetMetadata(nodePath)
            Dim details = BuildDetails(metadata)
            TextRenderer.DrawText(e.Graphics, details, New Font("Segoe UI", 8.5!),
                                  New Rectangle(e.Bounds.X + 4, e.Bounds.Y + 27, rowBounds.Width - 12, 18),
                                  secondaryColor, TextFormatFlags.EndEllipsis Or TextFormatFlags.VerticalCenter)
        End If

        If (e.State And TreeNodeStates.Focused) = TreeNodeStates.Focused Then
            ControlPaint.DrawFocusRectangle(e.Graphics, rowBounds, titleColor, background)
        End If
    End Sub

    Private Function GetMetadata(fileName As String) As SessionMetadata
        Dim cached As SessionMetadata = Nothing
        If metadataCache.TryGetValue(fileName, cached) Then Return cached

        Dim result As New SessionMetadata
        Try
            For Each line In File.ReadLines(fileName)
                Dim separator = line.IndexOf("="c)
                If separator <= 0 Then Continue For
                Dim key = line.Substring(0, separator).Trim().ToLowerInvariant()
                Dim value = line.Substring(separator + 1).Trim()
                Select Case key
                    Case "host" : result.Host = value
                    Case "switchtype" : result.SwitchType = value
                    Case "softwareversion" : result.SoftwareVersion = value
                    Case "sysuptime" : result.SysUptime = value
                End Select
            Next
        Catch
            'The normal session loader handles and logs file errors.
        End Try
        metadataCache(fileName) = result
        Return result
    End Function

    Private Function BuildDetails(metadata As SessionMetadata) As String
        Dim values As New List(Of String)
        If metadata.Host <> "" Then values.Add(metadata.Host)
        If metadata.SwitchType <> "" Then values.Add(metadata.SwitchType)
        If metadata.SoftwareVersion <> "" Then values.Add("SW " & metadata.SoftwareVersion)
        If metadata.SysUptime <> "" Then values.Add("Up " & FormatUptime(metadata.SysUptime))
        Return String.Join("  •  ", values)
    End Function

    Private Function FormatUptime(value As String) As String
        Dim ticks As Long
        If Long.TryParse(value, ticks) Then
            Dim duration = TimeSpan.FromMilliseconds(ticks * 10)
            If duration.TotalDays >= 1 Then Return Math.Floor(duration.TotalDays) & "d " & duration.Hours & "h"
            Return duration.Hours & "h " & duration.Minutes & "m"
        End If
        Return value
    End Function

    Private Class SessionMetadata
        Public Property Host As String = ""
        Public Property SwitchType As String = ""
        Public Property SoftwareVersion As String = ""
        Public Property SysUptime As String = ""
    End Class
End Class
