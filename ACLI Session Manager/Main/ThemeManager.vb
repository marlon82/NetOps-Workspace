Imports System.Runtime.InteropServices
Imports System.Drawing.Drawing2D

Public Module ThemeManager
    Private ReadOnly OriginalItemImages As New Dictionary(Of ToolStripItem, Image)
    Private ReadOnly DarkItemImages As New Dictionary(Of Image, Image)
    Private ReadOnly OriginalImageLists As New Dictionary(Of ImageList, List(Of Image))
    Public ReadOnly AccentColor As Color = Color.FromArgb(0, 120, 212)
    Public ReadOnly DarkBackground As Color = Color.FromArgb(24, 24, 27)
    Public ReadOnly DarkSurface As Color = Color.FromArgb(35, 35, 40)
    Public ReadOnly DarkElevated As Color = Color.FromArgb(45, 45, 52)
    Public ReadOnly LightBackground As Color = Color.FromArgb(245, 247, 250)
    Public ReadOnly LightSurface As Color = Color.White

    Public Property IsDarkMode As Boolean
        Get
            Return Convert.ToBoolean(Application.UserAppDataRegistry.GetValue("DarkMode", False))
        End Get
        Set(value As Boolean)
            Application.UserAppDataRegistry.SetValue("DarkMode", value)
        End Set
    End Property

    Public ReadOnly Property MatchBackColor As Color
        Get
            Return If(IsDarkMode, Color.FromArgb(255, 193, 7), Color.Yellow)
        End Get
    End Property

    Public ReadOnly Property MatchForeColor As Color
        Get
            Return Color.Black
        End Get
    End Property

    Public Sub ApplyTheme(form As Form)
        ApplyDarkTitleBar(form.Handle, IsDarkMode)
        form.Font = New Font("Segoe UI", 10.0!, FontStyle.Regular)
        ApplyToControl(form, IsDarkMode)
    End Sub

    Public Sub ApplyToOpenForms()
        For Each form As Form In Application.OpenForms
            ApplyTheme(form)
        Next
    End Sub

    Private Sub ApplyToControl(control As Control, isDark As Boolean)
        Dim background = If(isDark, DarkBackground, LightBackground)
        Dim surface = If(isDark, DarkSurface, LightSurface)
        Dim foreground = If(isDark, Color.FromArgb(242, 242, 245), Color.FromArgb(32, 33, 36))

        Dim role = Convert.ToString(control.Tag)
        If role = "surface" Then
            control.BackColor = surface
        ElseIf role = "elevated" Then
            control.BackColor = If(isDark, DarkElevated, Color.FromArgb(235, 239, 245))
        Else
            control.BackColor = If(TypeOf control Is TextBoxBase OrElse TypeOf control Is TreeView OrElse
                                   TypeOf control Is ListBox OrElse TypeOf control Is DataGridView, surface, background)
        End If
        control.ForeColor = foreground
        If role = "secondary" Then control.ForeColor = If(isDark, Color.FromArgb(174, 178, 190), Color.FromArgb(92, 99, 112))

        If TypeOf control Is DataGridView Then
            Dim grid = DirectCast(control, DataGridView)
            grid.BackgroundColor = background
            grid.DefaultCellStyle.BackColor = surface
            grid.DefaultCellStyle.ForeColor = foreground
            grid.ColumnHeadersDefaultCellStyle.BackColor = background
            grid.ColumnHeadersDefaultCellStyle.ForeColor = foreground
            grid.EnableHeadersVisualStyles = Not isDark
            grid.BorderStyle = BorderStyle.None
            grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal
            grid.RowTemplate.Height = 32
            grid.ColumnHeadersHeight = 36
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect
        ElseIf TypeOf control Is Button Then
            Dim button = DirectCast(control, Button)
            button.FlatStyle = FlatStyle.Flat
            button.FlatAppearance.BorderSize = 0
            button.BackColor = If(isDark, DarkElevated, Color.FromArgb(232, 236, 241))
            button.Padding = New Padding(8, 3, 8, 3)
            button.Cursor = Cursors.Hand
        ElseIf TypeOf control Is TextBox Then
            DirectCast(control, TextBox).BorderStyle = BorderStyle.FixedSingle
        ElseIf TypeOf control Is GroupBox Then
            control.Font = New Font("Segoe UI Semibold", 9.5!, FontStyle.Regular)
        End If

        If TypeOf control Is ToolStrip Then
            ApplyToolStrip(DirectCast(control, ToolStrip), isDark)
        End If

        If TypeOf control Is TreeView Then
            ApplyImageList(DirectCast(control, TreeView).ImageList, isDark)
        End If

        For Each child As Control In control.Controls
            ApplyToControl(child, isDark)
        Next
    End Sub

    Public Sub ApplyToolStrip(strip As ToolStrip, isDark As Boolean)
        Dim background = If(isDark, DarkSurface, LightSurface)
        Dim foreground = If(isDark, Color.FromArgb(242, 242, 245), Color.FromArgb(32, 33, 36))
        strip.BackColor = background
        strip.ForeColor = foreground
        strip.RenderMode = ToolStripRenderMode.Professional
        strip.Renderer = New ModernToolStripRenderer(isDark)
        ApplyToolStripItems(strip.Items, background, foreground, isDark)
    End Sub

    Private Sub ApplyToolStripItems(items As ToolStripItemCollection, background As Color,
                                    foreground As Color, isDark As Boolean)
        For Each item As ToolStripItem In items
            item.BackColor = background
            item.ForeColor = foreground
            If item.Image IsNot Nothing AndAlso Not OriginalItemImages.ContainsKey(item) Then
                OriginalItemImages.Add(item, item.Image)
            End If
            If OriginalItemImages.ContainsKey(item) Then
                item.Image = If(isDark, DarkIcon(OriginalItemImages(item)), OriginalItemImages(item))
            End If
            If TypeOf item Is ToolStripDropDownItem Then
                ApplyToolStripItems(DirectCast(item, ToolStripDropDownItem).DropDownItems, background, foreground, isDark)
            End If
        Next
    End Sub

    Private Sub ApplyImageList(images As ImageList, isDark As Boolean)
        If images Is Nothing Then Return
        If Not OriginalImageLists.ContainsKey(images) Then
            Dim originals As New List(Of Image)
            For Each image As Image In images.Images
                originals.Add(New Bitmap(image))
            Next
            OriginalImageLists.Add(images, originals)
        End If
        For index As Integer = 0 To OriginalImageLists(images).Count - 1
            images.Images(index) = If(isDark, DarkIcon(OriginalImageLists(images)(index)), OriginalImageLists(images)(index))
        Next
    End Sub

    Private Function DarkIcon(lightImage As Image) As Image
        If DarkItemImages.ContainsKey(lightImage) Then Return DarkItemImages(lightImage)
        Dim source As New Bitmap(lightImage)
        Dim result As New Bitmap(source.Width, source.Height)
        For y = 0 To source.Height - 1
            For x = 0 To source.Width - 1
                Dim pixel = source.GetPixel(x, y)
                If pixel.A = 0 Then Continue For
                Dim brightness = pixel.R * 0.299 + pixel.G * 0.587 + pixel.B * 0.114
                If brightness < 145 Then
                    Dim lifted = Math.Min(255, CInt(225 + brightness * 0.2))
                    result.SetPixel(x, y, Color.FromArgb(pixel.A, lifted, lifted, lifted))
                Else
                    result.SetPixel(x, y, pixel)
                End If
            Next
        Next
        source.Dispose()
        DarkItemImages.Add(lightImage, result)
        Return result
    End Function

    <DllImport("dwmapi.dll")>
    Private Function DwmSetWindowAttribute(hwnd As IntPtr, attribute As Integer,
                                           ByRef value As Integer, size As Integer) As Integer
    End Function

    <DllImport("user32.dll", CharSet:=CharSet.Unicode)>
    Private Function SendMessage(handle As IntPtr, message As Integer, wParam As IntPtr, text As String) As IntPtr
    End Function

    Public Sub SetCueBanner(textBox As TextBox, text As String)
        Const EmSetCueBanner As Integer = &H1501
        SendMessage(textBox.Handle, EmSetCueBanner, CType(1, IntPtr), text)
    End Sub

    Private Sub ApplyDarkTitleBar(handle As IntPtr, enabled As Boolean)
        If Environment.OSVersion.Version.Major < 10 Then Return
        Dim value = If(enabled, 1, 0)
        DwmSetWindowAttribute(handle, 20, value, Marshal.SizeOf(value))
    End Sub
End Module

Public Class ModernToolStripRenderer
    Inherits ToolStripProfessionalRenderer

    Public Sub New(isDark As Boolean)
        MyBase.New(New ModernColorTable(isDark))
        RoundedEdges = False
    End Sub

    Protected Overrides Sub OnRenderItemText(e As ToolStripItemTextRenderEventArgs)
        e.TextColor = If(Convert.ToString(e.Item.Tag) = "primary", Color.White,
                         If(ThemeManager.IsDarkMode, Color.FromArgb(242, 242, 245), Color.FromArgb(32, 33, 36)))
        MyBase.OnRenderItemText(e)
    End Sub

    Protected Overrides Sub OnRenderButtonBackground(e As ToolStripItemRenderEventArgs)
        RenderCommandBackground(e)
    End Sub

    Protected Overrides Sub OnRenderDropDownButtonBackground(e As ToolStripItemRenderEventArgs)
        RenderCommandBackground(e)
    End Sub

    Protected Overrides Sub OnRenderSplitButtonBackground(e As ToolStripItemRenderEventArgs)
        RenderCommandBackground(e)
        MyBase.OnRenderSplitButtonBackground(e)
    End Sub

    Private Sub RenderCommandBackground(e As ToolStripItemRenderEventArgs)
        Dim primary = Convert.ToString(e.Item.Tag) = "primary"
        Dim hot = e.Item.Selected OrElse e.Item.Pressed
        Dim fill As Color
        If primary Then
            fill = If(hot, Color.FromArgb(0, 98, 173), ThemeManager.AccentColor)
        ElseIf hot Then
            fill = If(ThemeManager.IsDarkMode, ThemeManager.DarkElevated, Color.FromArgb(230, 236, 244))
        Else
            fill = If(ThemeManager.IsDarkMode, Color.FromArgb(40, 40, 46), Color.FromArgb(246, 248, 251))
        End If

        Dim bounds = New Rectangle(1, 1, Math.Max(1, e.Item.Width - 3), Math.Max(1, e.Item.Height - 3))
        Using path = RoundedRectangle(bounds, 8), brush As New SolidBrush(fill)
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias
            e.Graphics.FillPath(brush, path)
        End Using
    End Sub

    Private Function RoundedRectangle(bounds As Rectangle, radius As Integer) As GraphicsPath
        Dim path As New GraphicsPath
        Dim diameter = radius * 2
        path.AddArc(bounds.X, bounds.Y, diameter, diameter, 180, 90)
        path.AddArc(bounds.Right - diameter, bounds.Y, diameter, diameter, 270, 90)
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90)
        path.AddArc(bounds.X, bounds.Bottom - diameter, diameter, diameter, 90, 90)
        path.CloseFigure()
        Return path
    End Function
End Class

Public Class ModernColorTable
    Inherits ProfessionalColorTable
    Private ReadOnly dark As Boolean

    Public Sub New(isDark As Boolean)
        dark = isDark
        UseSystemColors = False
    End Sub

    Public Overrides ReadOnly Property ToolStripGradientBegin As Color
        Get
            Return If(dark, ThemeManager.DarkSurface, ThemeManager.LightSurface)
        End Get
    End Property
    Public Overrides ReadOnly Property ToolStripGradientMiddle As Color
        Get
            Return ToolStripGradientBegin
        End Get
    End Property
    Public Overrides ReadOnly Property ToolStripGradientEnd As Color
        Get
            Return ToolStripGradientBegin
        End Get
    End Property
    Public Overrides ReadOnly Property MenuItemSelected As Color
        Get
            Return If(dark, ThemeManager.DarkElevated, Color.FromArgb(230, 240, 250))
        End Get
    End Property
    Public Overrides ReadOnly Property MenuItemBorder As Color
        Get
            Return ThemeManager.AccentColor
        End Get
    End Property
    Public Overrides ReadOnly Property ButtonSelectedHighlight As Color
        Get
            Return MenuItemSelected
        End Get
    End Property
    Public Overrides ReadOnly Property ButtonSelectedBorder As Color
        Get
            Return ThemeManager.AccentColor
        End Get
    End Property
    Public Overrides ReadOnly Property SeparatorDark As Color
        Get
            Return If(dark, Color.FromArgb(65, 65, 72), Color.FromArgb(220, 224, 230))
        End Get
    End Property
    Public Overrides ReadOnly Property ImageMarginGradientBegin As Color
        Get
            Return ToolStripGradientBegin
        End Get
    End Property
    Public Overrides ReadOnly Property ImageMarginGradientMiddle As Color
        Get
            Return ToolStripGradientBegin
        End Get
    End Property
    Public Overrides ReadOnly Property ImageMarginGradientEnd As Color
        Get
            Return ToolStripGradientBegin
        End Get
    End Property
End Class
