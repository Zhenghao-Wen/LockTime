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
    Private Const SWP_NOSIZE As Integer = &H1
    Private Const SWP_NOMOVE As Integer = &H2
    Private Const SWP_NOZORDER As Integer = &H4
    Private Const SWP_FRAMECHANGED As Integer = &H20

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
        Dim handle As IntPtr = New System.Windows.Interop.WindowInteropHelper(Me).Handle
        If handle = IntPtr.Zero Then
            Close()
            Exit Sub
        End If
        SetParent(handle, PreviewHandle)
        Dim rect As New RECT
        If GetClientRect(PreviewHandle, rect) Then
            SetWindowPos(handle, IntPtr.Zero, 0, 0, rect.Right - rect.Left, rect.Bottom - rect.Top,
                         SWP_NOMOVE Or SWP_NOZORDER Or SWP_FRAMECHANGED)
        End If
    End Sub

    Private Sub PreviewWindow_Loaded(sender As Object, e As RoutedEventArgs)
        UpdateClock()
        timer.Start()
    End Sub

    Private Sub PreviewWindow_Closed(sender As Object, e As EventArgs)
        timer.Stop()
    End Sub

    Private Sub Timer_Tick()
        UpdateClock()
    End Sub

    Private Sub UpdateClock()
        Dim timeFormat As String = TryCast(My.Computer.Registry.GetValue(
            "HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "TimeFormat", Nothing), String)
        Dim dateFormat As String = TryCast(My.Computer.Registry.GetValue(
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
