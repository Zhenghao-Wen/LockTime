Imports System.Runtime.InteropServices
Imports System.Windows.Threading
Imports Microsoft.Win32

''' <summary>
''' Windows 屏保预览窗口，嵌入系统提供的预览 HWND。
''' </summary>
Public Class LockTimePreviewWindow
    Inherits Window

    Public PreviewHandle As IntPtr = IntPtr.Zero

    Private timeLabel As TextBlock
    Private dateLabel As TextBlock
    Private timer As New DispatcherTimer()
    Private layoutTimer As New DispatcherTimer()
    Private layoutTicks As Integer = 0
    Private Const SWP_NOSIZE As Integer = &H1
    Private Const SWP_NOMOVE As Integer = &H2
    Private Const SWP_NOZORDER As Integer = &H4
    Private Const SWP_FRAMECHANGED As Integer = &H20
    Private Const SWP_SHOWWINDOW As Integer = &H40
    Private Const GWL_STYLE As Integer = -16
    Private Const WS_CHILD As Integer = &H40000000
    Private Const WS_POPUP As Integer = &H80000000
    Private Const WS_VISIBLE As Integer = &H10000000
    Private _embeddedWidth As Integer = 0
    Private _embeddedHeight As Integer = 0

    <StructLayout(LayoutKind.Sequential)>
    Private Structure RECT
        Public Left As Integer
        Public Top As Integer
        Public Right As Integer
        Public Bottom As Integer
    End Structure

    <DllImport("user32.dll", SetLastError:=True)>
    Private Shared Function SetParent(hWndChild As IntPtr, hWndNewParent As IntPtr) As IntPtr
    End Function
    <DllImport("user32.dll")>
    Private Shared Function GetClientRect(hWnd As IntPtr, ByRef lpRect As RECT) As Boolean
    End Function
    <DllImport("user32.dll")>
    Private Shared Function SetWindowPos(hWnd As IntPtr, hWndInsertAfter As IntPtr, X As Integer, Y As Integer, cx As Integer, cy As Integer, uFlags As Integer) As Boolean
    End Function
    <DllImport("user32.dll")>
    Private Shared Function IsWindow(hWnd As IntPtr) As Boolean
    End Function
    <DllImport("user32.dll", SetLastError:=True)>
    Private Shared Function GetWindowLong(hWnd As IntPtr, nIndex As Integer) As Integer
    End Function
    <DllImport("user32.dll", SetLastError:=True)>
    Private Shared Function SetWindowLong(hWnd As IntPtr, nIndex As Integer, dwNewLong As Integer) As Integer
    End Function

    Public Sub New()
        InitializeComponent()

        WindowStyle = WindowStyle.None
        ResizeMode = ResizeMode.NoResize
        ShowInTaskbar = False
        Topmost = False
        Background = System.Windows.Media.Brushes.Black
        Width = 320
        Height = 240
        WindowStartupLocation = WindowStartupLocation.Manual
        Left = -10000
        Top = -10000

        timeLabel = New TextBlock With {
            .FontSize = 32,
            .Foreground = System.Windows.Media.Brushes.White,
            .TextAlignment = TextAlignment.Center,
            .HorizontalAlignment = HorizontalAlignment.Center
        }
        dateLabel = New TextBlock With {
            .FontSize = 13,
            .Foreground = New SolidColorBrush(System.Windows.Media.Color.FromRgb(210, 210, 210)),
            .TextAlignment = TextAlignment.Center,
            .HorizontalAlignment = HorizontalAlignment.Center,
            .Margin = New Thickness(0, 6, 0, 0)
        }
        Dim panel As New StackPanel With {
            .VerticalAlignment = VerticalAlignment.Center,
            .HorizontalAlignment = HorizontalAlignment.Center
        }
        panel.Children.Add(timeLabel)
        panel.Children.Add(dateLabel)
        Content = panel

        timer.Interval = TimeSpan.FromSeconds(1)
        AddHandler timer.Tick, AddressOf Timer_Tick
        layoutTimer.Interval = TimeSpan.FromMilliseconds(100)
        AddHandler layoutTimer.Tick, AddressOf LayoutTimer_Tick
        AddHandler Loaded, AddressOf PreviewWindow_Loaded
        AddHandler Closed, AddressOf PreviewWindow_Closed
    End Sub

    '无 XAML 的预览窗口，提供一个空的初始化入口
    Private Sub InitializeComponent()
    End Sub

    Protected Overrides Sub OnSourceInitialized(e As EventArgs)
        MyBase.OnSourceInitialized(e)
        If PreviewHandle = IntPtr.Zero OrElse Not IsWindow(PreviewHandle) Then
            Close()
            Exit Sub
        End If
        If New System.Windows.Interop.WindowInteropHelper(Me).Handle = IntPtr.Zero Then
            Close()
            Exit Sub
        End If
    End Sub

    Private Sub PreviewWindow_Loaded(sender As Object, e As RoutedEventArgs)
        UpdateClock()
        timer.Start()
        EmbedPreviewWindow()
        ResizeEmbeddedWindowOnUi()
        layoutTicks = 0
        layoutTimer.Start()
    End Sub

    '启动后短时间快速检查父窗口尺寸，避免父窗口刚创建时客户区为 0 导致首屏黑屏
    Private Sub LayoutTimer_Tick()
        ResizeEmbeddedWindowOnUi()
        layoutTicks += 1
        If layoutTicks >= 20 Then layoutTimer.Stop()
    End Sub

    'Window.Show 完成后再改子窗口样式并 SetParent，避免 WPF 后续重置父子关系
    Private Sub EmbedPreviewWindow()
        Dim handle As IntPtr = New System.Windows.Interop.WindowInteropHelper(Me).Handle
        If handle = IntPtr.Zero OrElse PreviewHandle = IntPtr.Zero OrElse Not IsWindow(PreviewHandle) Then
            Close()
            Exit Sub
        End If
        Dim style As Integer = GetWindowLong(handle, GWL_STYLE)
        style = (style And Not WS_POPUP) Or WS_CHILD Or WS_VISIBLE
        SetWindowLong(handle, GWL_STYLE, style)
        SetParent(handle, PreviewHandle)
        ResizeEmbeddedWindow(handle)
    End Sub

    Private Sub ResizeEmbeddedWindowOnUi()
        Dim handle As IntPtr = New System.Windows.Interop.WindowInteropHelper(Me).Handle
        ResizeEmbeddedWindow(handle)
    End Sub

    Private Sub ResizeEmbeddedWindow(handle As IntPtr)
        If handle = IntPtr.Zero OrElse PreviewHandle = IntPtr.Zero OrElse Not IsWindow(PreviewHandle) Then Exit Sub
        Dim rect As New RECT
        If Not GetClientRect(PreviewHandle, rect) Then Exit Sub
        Dim w As Integer = Math.Max(1, rect.Right - rect.Left)
        Dim h As Integer = Math.Max(1, rect.Bottom - rect.Top)
        If w = _embeddedWidth AndAlso h = _embeddedHeight Then Exit Sub
        _embeddedWidth = w
        _embeddedHeight = h
        SetWindowPos(handle, IntPtr.Zero, 0, 0, w, h,
                     SWP_FRAMECHANGED Or SWP_SHOWWINDOW)
    End Sub

    Private Sub PreviewWindow_Closed(sender As Object, e As EventArgs)
        timer.Stop()
        layoutTimer.Stop()
    End Sub

    Private Sub Timer_Tick()
        UpdateClock()
        ResizeEmbeddedWindowOnUi()
    End Sub

    Private Sub UpdateClock()
        Dim timeFormat As String = TryCast(SettingsStore.GetValue(
            "HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "TimeFormat", Nothing), String)
        Dim dateFormat As String = TryCast(SettingsStore.GetValue(
            "HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "DateFormat", Nothing), String)
        If String.IsNullOrEmpty(timeFormat) Then timeFormat = "HH:mm:ss"
        If String.IsNullOrEmpty(dateFormat) Then dateFormat = "yyyy年 M月 d日"
        Try
            timeLabel.Text = Format(Now, timeFormat)
            dateLabel.Text = Format(Now, dateFormat)
        Catch ex As Exception
            timeLabel.Text = Format(Now, "HH:mm:ss")
            dateLabel.Text = Format(Now, "yyyy年 M月 d日")
        End Try
    End Sub
End Class
