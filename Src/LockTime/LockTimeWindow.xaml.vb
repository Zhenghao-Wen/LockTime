'****************************************************************************
'    LockTime
'    Copyright (C) 2023-2025  CJH
'
'    This program is free software: you can redistribute it and/or modify
'    it under the terms of the GNU General Public License as published by
'    the Free Software Foundation, either version 3 of the License, or
'    (at your option) any later version.
'
'    This program is distributed in the hope that it will be useful,
'    but WITHOUT ANY WARRANTY; without even the implied warranty of
'    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
'    GNU General Public License for more details.
'
'    You should have received a copy of the GNU General Public License
'    along with this program.  If not, see <http://www.gnu.org/licenses/>.
'****************************************************************************
'/*****************************************************\
'*                                                     *
'*     LockTime - LockTimeWindow.xaml.vb               *
'*                                                     *
'*     Copyright (c) CJH.                              *
'*                                                     *
'*     Main Window.                                    *
'*                                                     *
'\*****************************************************/
Imports System.Runtime.InteropServices
Imports System.Windows.Media.Animation
Imports System.Windows.Threading
Imports Microsoft.VisualBasic
Imports System.Drawing
Imports iNKORE.UI.WPF.Modern.Controls
Imports iNKORE.UI.WPF.Modern
Imports iNKORE.UI.WPF.Modern.Controls.Helpers
Imports System.Reflection
Imports Microsoft.Win32
Imports System.Net
Imports System.IO
Imports Newtonsoft.Json.Linq
Class LockTimeWindow
    Dim Timer1 As New DispatcherTimer '更新时间的定时器
    Dim UpSettingTimer As New DispatcherTimer '定时更新设置定时器
    Dim MotionAppliedStyle As Integer = -1 '当前已经应用的动态样式
    Dim MotionDistance As Double '已经移动的距离（像素）
    Dim MotionTextDirty As Boolean = True '动态文本需要重建
    Dim MotionTimeTextWidth As Double '时间文本参考宽度
    Dim MotionDateTextWidth As Double '日期文本参考宽度
    Dim MotionTimeTransform As New TranslateTransform '时间标签渲染变换
    Dim MotionDateTransform As New TranslateTransform '日期标签渲染变换
    Dim MotionRenderAccumulator As Double '帧率限制累积时间
    Dim MotionClipRect As System.Windows.Rect = System.Windows.Rect.Empty '动态显示区域裁剪矩形
    Dim MotionRenderingHooked As Boolean = False '是否已挂接 CompositionTarget.Rendering
    Dim MotionLastRenderTime As Double = -1 '上一渲染帧时间（秒）
    Dim MotionLayoutDirty As Boolean = True '布局信息需要刷新
    Dim MotionSlotRect As System.Windows.Rect '当前显示区域
    Dim MotionTimeBaseY As Double '时间标签基准 Y
    Dim MotionDateBaseY As Double '日期标签基准 Y
    Dim TimeContentOffset As New TranslateTransform '时间整体垂直偏移
    Dim DateContentOffset As New TranslateTransform '日期整体垂直偏移
    Dim FlipContentOffset As New TranslateTransform '逐字符翻页层垂直偏移
    Dim FlipCharLabels As New List(Of TextBlock) '逐字符翻页标签
    Dim FlipCharLayoutWidths As New List(Of Double) '字符占位宽度
    Dim FlipCharOffsets As New List(Of Double) '字符实际绘制偏移
    Dim FlipStyleKey As String = ""
    Dim ToolbarBaseItems As New List(Of iNKORE.UI.WPF.Modern.Controls.ICommandBarElement) '工具栏原始顺序
    Dim ToolbarLeftOrderActive As Boolean = False
    Dim FpsFrameCount As Long
    Dim FpsLastUpdate As New Stopwatch()
    Dim MotionLastTimeX As Double = Double.NaN
    Dim MotionLastDateX As Double = Double.NaN

    '屏保/预览模式
    Public ScreenSaverMode As Boolean = False
    Public LoadOnly As Boolean = False
    Private ScreenSaverStart As DateTime
    'Public HideTextState As Integer
    'Delegate Sub HideTextStateSub(ByVal TextState As Integer)

    '初始化
    Private Sub MainWindow_Initialized() Handles MyBase.Initialized
        ReadAppRegistry()
        SetUIText()
    End Sub

    '窗口初始化
    Private Sub MainWindow_Loaded(sender As Object, e As System.Windows.RoutedEventArgs) Handles MyBase.Loaded
        '配置模式：只加载设置，不显示主窗口
        If LoadOnly Then
            Me.ShowInTaskbar = False
            Me.WindowStyle = WindowStyle.ToolWindow
            Me.Opacity = 0
            Me.Width = 1
            Me.Height = 1
            Me.Left = -10000
            Me.Top = -10000
            Hide()
            Exit Sub
        End If

        My.Application.SettingsState = 0 '初始化更新设置定时器的判断值
        'Me.Title = ""
        Me.WindowStartupLocation = WindowStartupLocation.CenterScreen '启动位置

        Timer1.Interval = TimeSpan.FromMilliseconds(1000) '设置更新时间定时器间隔
        AddHandler Timer1.Tick, AddressOf Timer1_Tick '关联更新时间定时器事件
        UpSettingTimer.Interval = TimeSpan.FromMilliseconds(1000) '设置更新配置定时器间隔
        AddHandler UpSettingTimer.Tick, AddressOf UpSettingTimer_Tick '关联更新配置定时器事件
        AddHandler MyBase.Closing, AddressOf MainWindow_Closing '关联窗口关闭事件

        '显示日期时，时间/日期整体下移 3% 内容高度
        timelabel.RenderTransform = TimeContentOffset
        datelabel.RenderTransform = DateContentOffset
        FlipClockCanvas.RenderTransform = FlipContentOffset
        UpdateContentOffset()

        '启动定时器
        Timer1.Start()
        UpSettingTimer.Start()
        AppStartCmds(sender, e)  '处理启动命令行

        If ScreenSaverMode Then
            CommandBar1.Visibility = Visibility.Hidden
            Me.Cursor = System.Windows.Input.Cursors.None
        End If

        '等全屏边界和布局完成后再初始化动态时间，避免先按 800x600 计算导致瞬移
        Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, New Action(AddressOf CompleteInitialLayout))

        If My.Application.UpdateSetting = 1 AndAlso Not ScreenSaverMode Then
            '延迟执行，避免更新检查阻塞首帧渲染
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, New Action(AddressOf PrgGetUpdate))
        End If
    End Sub

    '首帧准备：先确定实际窗口尺寸，再计算动态时间基准，最后显示屏保窗口
    Private Sub CompleteInitialLayout()
        Try
            If Me.WindowStyle = WindowStyle.None Then ApplyFullscreenBoundsNow()
            UpdateLayout()
            SetUIMotion()
            SetUIDebugFps()
            SetUIClockFlip()
            ApplyToolbarPosition()
            If ScreenSaverMode Then
                Me.Opacity = 1
                ScreenSaverStart = DateTime.Now
                AddHandler Me.PreviewMouseMove, AddressOf ScreenSaverMouseMove
                AddHandler Me.PreviewMouseDown, AddressOf ScreenSaverMouseDown
                AddHandler Me.PreviewKeyDown, AddressOf ScreenSaverKeyDown
            End If
        Catch ex As Exception
            If ScreenSaverMode Then Me.Opacity = 1
        End Try
    End Sub

    '日期显示时整体下移 3%，避免时间+日期视觉重心偏高
    Private Sub UpdateContentOffset()
        Dim showDate As Boolean = Not String.IsNullOrWhiteSpace(My.Application.DateFormat)
        Dim contentHeight As Double = Grid1.ActualHeight
        If contentHeight <= 0 Then contentHeight = Me.ActualHeight
        If contentHeight <= 0 Then contentHeight = 600
        Dim offset As Double = 0
        If showDate Then offset = contentHeight * 0.03
        TimeContentOffset.Y = offset
        DateContentOffset.Y = offset
        FlipContentOffset.Y = offset
        MotionLayoutDirty = True
    End Sub

    Private Sub Grid1_SizeChanged(sender As Object, e As SizeChangedEventArgs) Handles Grid1.SizeChanged
        UpdateContentOffset()
    End Sub

    '屏保模式下任意输入退出
    Private Sub ScreenSaverMouseMove(sender As Object, e As System.Windows.Input.MouseEventArgs)
        ExitScreenSaverByInput()
    End Sub

    Private Sub ScreenSaverMouseDown(sender As Object, e As System.Windows.Input.MouseButtonEventArgs)
        ExitScreenSaverByInput()
    End Sub

    Private Sub ScreenSaverKeyDown(sender As Object, e As System.Windows.Input.KeyEventArgs)
        ExitScreenSaverByInput()
    End Sub

    Private Sub ExitScreenSaverByInput()
        If (DateTime.Now - ScreenSaverStart).TotalMilliseconds < 1000 Then Exit Sub
        Me.Close()
    End Sub

#Region "处理启动命令行"
    '处理启动命令行
    Sub AppStartCmds(sender As Object, e As System.Windows.RoutedEventArgs)
        'Dim e As System.Windows.RoutedEventArgs
        Dim CurCommand() As String
        Dim SetWin As Integer = 0
        CurCommand = Split(Command.ToLower, " ")
        For i = 0 To CurCommand.Count - 1
            If CurCommand(i) = "/fulltext" Then
                Call Centerb_Click(sender, e)
            ElseIf CurCommand(i) = "/toptext" Then
                Call Topb_Click(sender, e)
            ElseIf CurCommand(i) = "/bottomtext" Then
                Call Bottomb_Click(sender, e)
            ElseIf CurCommand(i) = "/lefttext" Then
                Call Leftb_Click(sender, e)
            ElseIf CurCommand(i) = "/righttext" Then
                Call Rightb_Click(sender, e)
            ElseIf CurCommand(i) = "/hidetoolbar" Then
                CommandBar1.Visibility = Visibility.Hidden
            ElseIf CurCommand(i) = "/marquee" Then
                My.Application.MotionStyle = 1
            ElseIf CurCommand(i) = "/swing" Then
                My.Application.MotionStyle = 2
            ElseIf CurCommand(i) = "/cleanupdate" Then
                If System.IO.File.Exists(AppDomain.CurrentDomain.BaseDirectory & "LockTimeUpdateTmp.exe") Then
                    Try
                        System.IO.File.Delete(AppDomain.CurrentDomain.BaseDirectory & "LockTimeUpdateTmp.exe")
                    Catch ex As Exception
                        MessageBox.Show("删除更新临时文件失败", "错误", MessageBoxButton.OK, MessageBoxImage.Error)
                    End Try
                End If
                Try
                    System.IO.File.Delete(AppDomain.CurrentDomain.BaseDirectory & "LockTime.exe")
                Catch ex As Exception
                    MessageBox.Show("删除旧版本文件失败", "错误", MessageBoxButton.OK, MessageBoxImage.Error)
                End Try
                Try
                    File.Copy(AppDomain.CurrentDomain.BaseDirectory & "LockTimeNew.exe", AppDomain.CurrentDomain.BaseDirectory & "LockTime.exe", True)
                Catch ex As Exception
                    MessageBox.Show("更新程序失败", "错误", MessageBoxButton.OK, MessageBoxImage.Error)
                End Try
                System.Diagnostics.Process.Start(AppDomain.CurrentDomain.BaseDirectory & "LockTime.exe", "/cleanupdate2")
                End
            ElseIf CurCommand(i) = "/cleanupdate2" Then
                If System.IO.File.Exists(AppDomain.CurrentDomain.BaseDirectory & "LockTime.exe") Then
                    Try
                        System.IO.File.Delete(AppDomain.CurrentDomain.BaseDirectory & "LockTime.exe")
                    Catch ex As Exception
                        MessageBox.Show("删除旧版本文件失败", "错误", MessageBoxButton.OK, MessageBoxImage.Error)
                    End Try
                End If
            ElseIf CurCommand(i) = "/windowmode" Then
                Me.WindowStyle = WindowStyle.SingleBorderWindow
                Me.WindowState = WindowState.Normal
                Primitives.TitleBar.SetHeight(Me, 36)
                ' 获取当前窗体的 DPI
                Dim dpiX = CInt(GetType(SystemParameters).GetProperty("DpiX", BindingFlags.NonPublic Or BindingFlags.Static).GetValue(Nothing, Nothing))
                Dim dpiY = CInt(GetType(SystemParameters).GetProperty("Dpi", BindingFlags.NonPublic Or BindingFlags.Static).GetValue(Nothing, Nothing))
                'If currentDpiX <> DefaultDPI OrElse currentDpiY <> DefaultDPI Then
                '计算缩放比例
                Dim scaleX As Single = dpiX / 96
                Dim scaleY As Single = dpiY / 96
                'WPF 位置默认已经乘了DPI，如果调整位置，要给DPI模拟后的位置（Me.Width已经默认模拟了DPI）
                Me.Left = (System.Windows.Forms.SystemInformation.PrimaryMonitorSize.Width / scaleX - Me.Width) / 2
                Me.Top = (System.Windows.Forms.SystemInformation.PrimaryMonitorSize.Height / scaleY - Me.Height) / 2
                Me.Windowb.Label = "全屏"
                Me.Windowb.ToolTip = "全屏模式"
                SetWin = 1
            End If
        Next
        If SetWin = 0 Then
            Me.WindowStyle = WindowStyle.None
            Me.WindowState = WindowState.Maximized
            Me.Topmost = True
            ForceFullscreenBounds()
        End If
    End Sub
#End Region

#Region "注册表读取"
    '注册表读取
    Sub ReadAppRegistry()
        '初始化读取
        Dim exists As Boolean = False
        Try
            If My.Computer.Registry.CurrentUser.OpenSubKey("Software\CJH\LockTime\2.0\Settings") IsNot Nothing Then
                exists = True
            End If
        Finally
            My.Computer.Registry.CurrentUser.Close()
        End Try
        If exists = False Then
            Try
                Dim newKey As RegistryKey
                newKey = My.Computer.Registry.CurrentUser.CreateSubKey("Software\CJH\LockTime\2.0\Settings")
            Catch ex As Exception
            End Try
        End If

        '颜色模式
        Dim keyValue As Object
        keyValue = My.Computer.Registry.GetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "Theme", Chr(10))
        keyValue = keyValue.ToString.ToLower
        If keyValue = "dark" Then
            ThemeManager.Current.ApplicationTheme = ApplicationTheme.Dark
            Themeb.ToolTip = "当前颜色为深色模式"
        ElseIf keyValue = "light" Then
            ThemeManager.Current.ApplicationTheme = ApplicationTheme.Light
            Themeb.ToolTip = "当前颜色为浅色模式"
        Else
            ThemeManager.Current.ApplicationTheme = ApplicationTheme.Light
            Themeb.ToolTip = "当前颜色为浅色模式"
            Try
                My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "Theme", "Light", RegistryValueKind.String)
            Catch ex As Exception
            End Try
        End If

        'OLED 纯黑背景
        My.Application.OledBlack = My.Computer.Registry.GetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "OledBlack", -1)
        If My.Application.OledBlack < 0 Or My.Application.OledBlack > 1 Then
            My.Application.OledBlack = 0
            Try
                My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "OledBlack", 0, RegistryValueKind.DWord)
            Catch ex As Exception
            End Try
        End If

        '背景
        Dim keyValue2 As Object
        keyValue2 = My.Computer.Registry.GetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "Background", Chr(10))
        keyValue2 = keyValue2.ToString.ToLower
        If keyValue2 = "mica" Then
            Backgroundb.ToolTip = "当前背景为云母"
            WindowHelper.SetSystemBackdropType(Me, iNKORE.UI.WPF.Modern.Helpers.Styles.BackdropType.Mica)
        ElseIf keyValue2 = "acrylic" Then
            Backgroundb.ToolTip = "当前背景为亚克力"
            WindowHelper.SetSystemBackdropType(Me, iNKORE.UI.WPF.Modern.Helpers.Styles.BackdropType.Acrylic)
        ElseIf keyValue2 = "tabbed" Then
            Backgroundb.ToolTip = "当前背景为Tabbed"
            WindowHelper.SetSystemBackdropType(Me, iNKORE.UI.WPF.Modern.Helpers.Styles.BackdropType.Tabbed)
        ElseIf keyValue2 = "acrylic10" Then
            Backgroundb.ToolTip = "当前背景为亚克力10"
            WindowHelper.SetSystemBackdropType(Me, iNKORE.UI.WPF.Modern.Helpers.Styles.BackdropType.Acrylic10)
        ElseIf keyValue2 = "acrylic11" Then
            Backgroundb.ToolTip = "当前背景为亚克力11"
            WindowHelper.SetSystemBackdropType(Me, iNKORE.UI.WPF.Modern.Helpers.Styles.BackdropType.Acrylic11)
        ElseIf keyValue2 = "none" Then
            Backgroundb.ToolTip = "当前没有背景效果"
            WindowHelper.SetSystemBackdropType(Me, iNKORE.UI.WPF.Modern.Helpers.Styles.BackdropType.None)
        Else
            Dim OSVer As New Version(10, 0)
            If GetOSVersion() <= OSVer Then
                Backgroundb.ToolTip = "当前没有背景效果"
                WindowHelper.SetSystemBackdropType(Me, iNKORE.UI.WPF.Modern.Helpers.Styles.BackdropType.None)
                Try
                    My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "Background", "None", RegistryValueKind.String)
                Catch ex As Exception
                End Try
            Else
                Backgroundb.ToolTip = "当前背景为亚克力"
                WindowHelper.SetSystemBackdropType(Me, iNKORE.UI.WPF.Modern.Helpers.Styles.BackdropType.Acrylic)
                Try
                    My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "Background", "Acrylic", RegistryValueKind.String)
                Catch ex As Exception
                End Try
            End If
        End If

        '是否隐藏工具栏文字
        My.Application.HideTextState = My.Computer.Registry.GetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "HideText", -1)
        If My.Application.HideTextState = -1 Then
            My.Application.HideTextState = 0
            Try
                My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "HideText", 0, RegistryValueKind.DWord)
            Catch ex As Exception
            End Try
        ElseIf My.Application.HideTextState > 1 Then
            My.Application.HideTextState = 0
            Try
                My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "HideText", 0, RegistryValueKind.DWord)
            Catch ex As Exception
            End Try
        End If

        '时间字体大小
        My.Application.TimeFontSize = My.Computer.Registry.GetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "TimeFontSize", -1)
        If My.Application.TimeFontSize < 1 Then
            My.Application.TimeFontSize = timelabel.FontSize
            Try
                My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "TimeFontSize", timelabel.FontSize, RegistryValueKind.DWord)
            Catch ex As Exception
            End Try
        End If
        Me.timelabel.FontSize = My.Application.TimeFontSize

        '时间字体名称
        My.Application.TimeFontName = My.Computer.Registry.GetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "TimeFontName", Chr(10))
        If My.Application.TimeFontName = Chr(10) Then
            My.Application.TimeFontName = timelabel.FontFamily.Source
            Try
                My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "TimeFontName", timelabel.FontFamily.Source, RegistryValueKind.String)
            Catch ex As Exception
            End Try
        End If
        Me.timelabel.FontFamily = New System.Windows.Media.FontFamily(My.Application.TimeFontName)

        '日期字体大小
        My.Application.DateFontSize = My.Computer.Registry.GetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "DateFontSize", -1)
        If My.Application.DateFontSize < 1 Then
            My.Application.DateFontSize = datelabel.FontSize
            Try
                My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "DateFontSize", datelabel.FontSize, RegistryValueKind.DWord)
            Catch ex As Exception
            End Try
        End If
        Me.datelabel.FontSize = My.Application.DateFontSize

        '日期字体名称
        My.Application.DateFontName = My.Computer.Registry.GetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "DateFontName", Chr(10))
        If My.Application.DateFontName = Chr(10) Then
            My.Application.DateFontName = datelabel.FontFamily.Source
            Try
                My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "DateFontName", datelabel.FontFamily.Source, RegistryValueKind.String)
            Catch ex As Exception
            End Try
        End If
        Me.datelabel.FontFamily = New System.Windows.Media.FontFamily(My.Application.DateFontName)

        '时间格式
        My.Application.TimeFormat = My.Computer.Registry.GetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "TimeFormat", Chr(10))
        If My.Application.TimeFormat = Chr(10) Or My.Application.TimeFormat = "" Then
            My.Application.TimeFormat = "HH:mm:ss"
            Try
                My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "TimeFormat", My.Application.TimeFormat, RegistryValueKind.String)
            Catch ex As Exception
            End Try
        End If

        '日期格式
        My.Application.DateFormat = My.Computer.Registry.GetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "DateFormat", Chr(10))
        If My.Application.DateFormat = Chr(10) Or My.Application.DateFormat = "" Then
            My.Application.DateFormat = "yyyy年 M月 d日"
            Try
                My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "DateFormat", My.Application.DateFormat, RegistryValueKind.String)
            Catch ex As Exception
            End Try
        End If

        '时间颜色
        Dim TimeColorR As Integer
        Dim TimeColorG As Integer
        Dim TimeColorB As Integer
        TimeColorR = My.Computer.Registry.GetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "TimeColorR", -1)
        If TimeColorR = -1 Or My.Application.DateFontSize > 255 Then
            If ThemeManager.Current.ApplicationTheme = ApplicationTheme.Light Then
                TimeColorR = 0
                Try
                    My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "TimeColorR", 0, RegistryValueKind.DWord)
                Catch ex As Exception
                End Try
            Else
                TimeColorR = 255
                Try
                    My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "TimeColorR", 255, RegistryValueKind.DWord)
                Catch ex As Exception
                End Try
            End If
        End If
        TimeColorG = My.Computer.Registry.GetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "TimeColorG", -1)
        If TimeColorG = -1 Or My.Application.DateFontSize > 255 Then
            If ThemeManager.Current.ApplicationTheme = ApplicationTheme.Light Then
                TimeColorG = 0
                Try
                    My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "TimeColorG", 0, RegistryValueKind.DWord)
                Catch ex As Exception
                End Try
            Else
                TimeColorG = 255
                Try
                    My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "TimeColorG", 255, RegistryValueKind.DWord)
                Catch ex As Exception
                End Try
            End If
        End If
        TimeColorB = My.Computer.Registry.GetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "TimeColorB", -1)
        If TimeColorB = -1 Or My.Application.DateFontSize > 255 Then
            If ThemeManager.Current.ApplicationTheme = ApplicationTheme.Light Then
                TimeColorB = 0
                Try
                    My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "TimeColorB", 0, RegistryValueKind.DWord)
                Catch ex As Exception
                End Try
            Else
                TimeColorB = 255
                Try
                    My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "TimeColorB", 255, RegistryValueKind.DWord)
                Catch ex As Exception
                End Try
            End If
        End If
        My.Application.TimeColor = Color.FromArgb(TimeColorR, TimeColorG, TimeColorB)
        Me.timelabel.Foreground = New SolidColorBrush(System.Windows.Media.Color.FromRgb(My.Application.TimeColor.R, My.Application.TimeColor.G, My.Application.TimeColor.B))

        '日期颜色
        Dim DateColorR As Integer
        Dim DateColorG As Integer
        Dim DateColorB As Integer
        DateColorR = My.Computer.Registry.GetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "DateColorR", -1)
        If DateColorR = -1 Or My.Application.DateFontSize > 255 Then
            If ThemeManager.Current.ApplicationTheme = ApplicationTheme.Light Then
                DateColorR = 0
                Try
                    My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "DateColorR", 0, RegistryValueKind.DWord)
                Catch ex As Exception
                End Try
            Else
                DateColorR = 255
                Try
                    My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "DateColorR", 255, RegistryValueKind.DWord)
                Catch ex As Exception
                End Try
            End If
        End If
        DateColorG = My.Computer.Registry.GetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "DateColorG", -1)
        If DateColorG = -1 Or My.Application.DateFontSize > 255 Then
            If ThemeManager.Current.ApplicationTheme = ApplicationTheme.Light Then
                DateColorG = 0
                Try
                    My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "DateColorG", 0, RegistryValueKind.DWord)
                Catch ex As Exception
                End Try
            Else
                DateColorG = 255
                Try
                    My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "DateColorG", 255, RegistryValueKind.DWord)
                Catch ex As Exception
                End Try
            End If
        End If
        DateColorB = My.Computer.Registry.GetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "DateColorB", -1)
        If DateColorB = -1 Or My.Application.DateFontSize > 255 Then
            If ThemeManager.Current.ApplicationTheme = ApplicationTheme.Light Then
                DateColorB = 0
                Try
                    My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "DateColorB", 0, RegistryValueKind.DWord)
                Catch ex As Exception
                End Try
            Else
                DateColorB = 255
                Try
                    My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "DateColorB", 255, RegistryValueKind.DWord)
                Catch ex As Exception
                End Try
            End If
        End If
        My.Application.DateColor = Color.FromArgb(DateColorR, DateColorG, DateColorB)
        Me.datelabel.Foreground = New SolidColorBrush(System.Windows.Media.Color.FromRgb(My.Application.DateColor.R, My.Application.DateColor.G, My.Application.DateColor.B))

        '顶置
        My.Application.AppTopMost = My.Computer.Registry.GetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "TopMost", -1)
        If My.Application.AppTopMost < 0 Or My.Application.AppTopMost > 1 Then
            My.Application.AppTopMost = 1
            Try
                My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "TopMost", 1, RegistryValueKind.DWord)
            Catch ex As Exception
            End Try
        End If
        If My.Application.AppTopMost = 1 Then
            Me.Topmost = True
        Else
            Me.Topmost = False
        End If

        '自动更新
        My.Application.UpdateSetting = My.Computer.Registry.GetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "AutoGetUpdate", -1)
        If My.Application.UpdateSetting < 0 Or My.Application.UpdateSetting > 1 Then
            My.Application.UpdateSetting = 0
            Try
                My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "AutoGetUpdate", 0, RegistryValueKind.DWord)
            Catch ex As Exception
            End Try
        End If

        '时间位置
        My.Application.TimePosition = My.Computer.Registry.GetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "TimePosition", -1)
        If My.Application.TimePosition < 0 Or My.Application.TimePosition > 4 Then
            My.Application.TimePosition = 0
            Try
                My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "TimePosition", 0, RegistryValueKind.DWord)
            Catch ex As Exception
            End Try
        End If

        '时钟翻页动画
        My.Application.ClockFlip = My.Computer.Registry.GetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "ClockFlip", -1)
        If My.Application.ClockFlip < 0 Or My.Application.ClockFlip > 1 Then
            My.Application.ClockFlip = 0
            Try
                My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "ClockFlip", 0, RegistryValueKind.DWord)
            Catch ex As Exception
            End Try
        End If

        '显示实际帧率（调试）
        My.Application.ShowFps = My.Computer.Registry.GetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "ShowFps", -1)
        If My.Application.ShowFps < 0 Or My.Application.ShowFps > 1 Then
            My.Application.ShowFps = 0
            Try
                My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "ShowFps", 0, RegistryValueKind.DWord)
            Catch ex As Exception
            End Try
        End If

        '工具栏移位
        My.Application.ToolbarShift = My.Computer.Registry.GetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "ToolbarShift", -1)
        If My.Application.ToolbarShift < 0 Or My.Application.ToolbarShift > 1 Then
            My.Application.ToolbarShift = 0
            Try
                My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "ToolbarShift", 0, RegistryValueKind.DWord)
            Catch ex As Exception
            End Try
        End If

        '动态时间显示
        My.Application.MotionStyle = My.Computer.Registry.GetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "MotionStyle", -1)
        If My.Application.MotionStyle < 0 Or My.Application.MotionStyle > 2 Then
            My.Application.MotionStyle = 0
            Try
                My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "MotionStyle", 0, RegistryValueKind.DWord)
            Catch ex As Exception
            End Try
        End If

        My.Application.MotionDirection = My.Computer.Registry.GetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "MotionDirection", -1)
        If My.Application.MotionDirection < 0 Or My.Application.MotionDirection > 1 Then
            My.Application.MotionDirection = 0
            Try
                My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "MotionDirection", 0, RegistryValueKind.DWord)
            Catch ex As Exception
            End Try
        End If

        Dim motionSpeed As Object = My.Computer.Registry.GetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "MotionSpeed", -1)
        Dim motionSpeedValue As Double = -1
        Try
            If motionSpeed IsNot Nothing Then motionSpeedValue = CDbl(motionSpeed)
        Catch ex As Exception
        End Try
        If motionSpeedValue < 20 Or motionSpeedValue > 800 Then
            motionSpeedValue = 240
            Try
                My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "MotionSpeed", 240, RegistryValueKind.DWord)
            Catch ex As Exception
            End Try
        End If
        My.Application.MotionSpeed = motionSpeedValue

        Dim motionMargin As Object = My.Computer.Registry.GetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "MotionMargin", -1)
        Dim motionMarginValue As Double = -1
        Try
            If motionMargin IsNot Nothing Then motionMarginValue = CDbl(motionMargin)
        Catch ex As Exception
        End Try
        If motionMarginValue < 0 Or motionMarginValue > 600 Then
            motionMarginValue = 120
            Try
                My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "MotionMargin", 120, RegistryValueKind.DWord)
            Catch ex As Exception
            End Try
        End If
        My.Application.MotionMargin = motionMarginValue

        My.Application.MotionFps = My.Computer.Registry.GetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "MotionFps", -1)
        If My.Application.MotionFps <> 0 AndAlso My.Application.MotionFps <> 30 AndAlso My.Application.MotionFps <> 60 AndAlso My.Application.MotionFps <> 90 AndAlso My.Application.MotionFps <> 120 Then
            My.Application.MotionFps = 60
            Try
                My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "MotionFps", 60, RegistryValueKind.DWord)
            Catch ex As Exception
            End Try
        End If

        '退出时是否确认
        My.Application.ExitConfirm = My.Computer.Registry.GetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "ExitConfirm", -1)
        If My.Application.ExitConfirm < 0 Or My.Application.ExitConfirm > 1 Then
            My.Application.ExitConfirm = 1
            Try
                My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "ExitConfirm", 1, RegistryValueKind.DWord)
            Catch ex As Exception
            End Try
        End If

        My.Application.ExitClick = My.Computer.Registry.GetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "ExitClick", -1)
        If My.Application.ExitClick < 0 Or My.Application.ExitClick > 1 Then
            My.Application.ExitClick = 0
            Try
                My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "ExitClick", 0, RegistryValueKind.DWord)
            Catch ex As Exception
            End Try
        End If

        ApplyTimePosition(My.Application.TimePosition)
        SetUIBackground()
    End Sub
#End Region

#Region "动态设置函数"
    '设置工具栏文字UI
    Public Sub SetUIText()
        If My.Application.HideTextState = 1 Then '隐藏文字
            'Exitb.LabelPosition = CommandBarLabelPosition.Collapsed
            'Settingb.LabelPosition = CommandBarLabelPosition.Collapsed
            'Aboutb.LabelPosition = CommandBarLabelPosition.Collapsed
            'Themeb.LabelPosition = CommandBarLabelPosition.Collapsed
            'Backgroundb.LabelPosition = CommandBarLabelPosition.Collapsed
            'Windowb.LabelPosition = CommandBarLabelPosition.Collapsed
            'Centerb.LabelPosition = CommandBarLabelPosition.Collapsed
            'Topb.LabelPosition = CommandBarLabelPosition.Collapsed
            'Bottomb.LabelPosition = CommandBarLabelPosition.Collapsed
            'Leftb.LabelPosition = CommandBarLabelPosition.Collapsed
            'Rightb.LabelPosition = CommandBarLabelPosition.Collapsed
            Exitb.Label = ""
            Settingb.Label = ""
            Themeb.Label = ""
            Backgroundb.Label = ""
            Windowb.Label = ""
            Centerb.Label = ""
            Topb.Label = ""
            Bottomb.Label = ""
            Leftb.Label = ""
            Rightb.Label = ""
        Else '显示文字
            'Exitb.LabelPosition = CommandBarLabelPosition.Default
            'Settingb.LabelPosition = CommandBarLabelPosition.Default
            'Aboutb.LabelPosition = CommandBarLabelPosition.Default
            'Themeb.LabelPosition = CommandBarLabelPosition.Default
            'Backgroundb.LabelPosition = CommandBarLabelPosition.Default
            'Windowb.LabelPosition = CommandBarLabelPosition.Default
            'Centerb.LabelPosition = CommandBarLabelPosition.Default
            'Topb.LabelPosition = CommandBarLabelPosition.Default
            'Bottomb.LabelPosition = CommandBarLabelPosition.Default
            'Leftb.LabelPosition = CommandBarLabelPosition.Default
            'Rightb.LabelPosition = CommandBarLabelPosition.Default
            Exitb.Label = "退出"
            Settingb.Label = "设置"
            Themeb.Label = "颜色"
            Backgroundb.Label = "背景"
            If Me.WindowState = WindowState.Maximized Then
                Windowb.Label = "窗口"
            Else
                Windowb.Label = "全屏"
            End If
            Centerb.Label = "居中"
            Topb.Label = "顶部"
            Bottomb.Label = "底部"
            Leftb.Label = "左侧"
            Rightb.Label = "右侧"
        End If
    End Sub
    '设置字体
    Sub SetUIFont()
        Me.timelabel.FontFamily = New System.Windows.Media.FontFamily(My.Application.TimeFontName)
        Me.timelabel.FontSize = My.Application.TimeFontSize
        Me.datelabel.FontSize = My.Application.DateFontSize
        Me.datelabel.FontFamily = New System.Windows.Media.FontFamily(My.Application.DateFontName)
        MotionTimeTextWidth = 0
        MotionDateTextWidth = 0
        MotionTextDirty = True
        MotionLayoutDirty = True
        UpdateContentOffset()
    End Sub

    '更新显示颜色
    Sub SetUIColor()
        Me.timelabel.Foreground = New SolidColorBrush(System.Windows.Media.Color.FromRgb(My.Application.TimeColor.R, My.Application.TimeColor.G, My.Application.TimeColor.B))
        Me.datelabel.Foreground = New SolidColorBrush(System.Windows.Media.Color.FromRgb(My.Application.DateColor.R, My.Application.DateColor.G, My.Application.DateColor.B))
        SetUIBackground()
    End Sub

    '供设置页单独切换背景效果
    Public Sub ApplyBackdropByName(name As String)
        Select Case name.ToLowerInvariant()
            Case "mica"
                WindowHelper.SetSystemBackdropType(Me, iNKORE.UI.WPF.Modern.Helpers.Styles.BackdropType.Mica)
            Case "acrylic"
                WindowHelper.SetSystemBackdropType(Me, iNKORE.UI.WPF.Modern.Helpers.Styles.BackdropType.Acrylic)
            Case "tabbed"
                WindowHelper.SetSystemBackdropType(Me, iNKORE.UI.WPF.Modern.Helpers.Styles.BackdropType.Tabbed)
            Case "acrylic10"
                WindowHelper.SetSystemBackdropType(Me, iNKORE.UI.WPF.Modern.Helpers.Styles.BackdropType.Acrylic10)
            Case "acrylic11"
                WindowHelper.SetSystemBackdropType(Me, iNKORE.UI.WPF.Modern.Helpers.Styles.BackdropType.Acrylic11)
            Case Else
                WindowHelper.SetSystemBackdropType(Me, iNKORE.UI.WPF.Modern.Helpers.Styles.BackdropType.None)
        End Select
    End Sub

    '深色模式下可选纯黑背景，适合 OLED 屏幕
    Private Sub SetUIBackground()
        If ThemeManager.Current.ApplicationTheme = ApplicationTheme.Dark AndAlso My.Application.OledBlack = 1 Then
            Me.Background = System.Windows.Media.Brushes.Black
        Else
            Me.ClearValue(Window.BackgroundProperty)
        End If
    End Sub

    '设置是否顶置
    Sub SetUITopMost()
        If My.Application.AppTopMost = 1 Then
            Me.Topmost = True
        Else
            Me.Topmost = False
        End If
    End Sub

    '应用动态时间显示设置
    Public Sub SetUIMotion()
        Dim style As Integer = My.Application.MotionStyle
        If style <> 1 AndAlso style <> 2 Then
            StopMotionRendering()
            MotionCanvas.Visibility = Visibility.Collapsed
            MotionCanvas.Clip = Nothing
            MotionClipRect = System.Windows.Rect.Empty
            MotionTimeTransform.X = 0
            MotionDateTransform.X = 0
            MotionLastTimeX = Double.NaN
            MotionLastDateX = Double.NaN
            MotionLabel.Visibility = Visibility.Collapsed
            MotionDateLabel.Visibility = Visibility.Collapsed
            MotionLabel.CacheMode = Nothing
            MotionDateLabel.CacheMode = Nothing
            timelabel.Visibility = Visibility.Visible
            datelabel.Visibility = Visibility.Visible
            MotionAppliedStyle = -1
            MotionLayoutDirty = True
            UpdateFlipClock(timelabel.Text)
            Exit Sub
        End If

        MotionLabel.RenderTransform = MotionTimeTransform
        MotionLabel.RenderTransformOrigin = New System.Windows.Point(0, 0)
        MotionDateLabel.RenderTransform = MotionDateTransform
        MotionDateLabel.RenderTransformOrigin = New System.Windows.Point(0, 0)
        MotionCanvas.Visibility = Visibility.Visible
        MotionLabel.Visibility = Visibility.Visible
        MotionDateLabel.Visibility = Visibility.Visible
        timelabel.Visibility = Visibility.Hidden
        datelabel.Visibility = Visibility.Hidden

        If style <> MotionAppliedStyle Then
            MotionAppliedStyle = style
            MotionDistance = 0
            MotionTimeTextWidth = 0
            MotionDateTextWidth = 0
            MotionTextDirty = True
            MotionLayoutDirty = True
        End If

        If MotionTextDirty Then UpdateMotionText()
        If MotionLayoutDirty Then RefreshMotionLayout()
        MotionRenderAccumulator = 0
        UpdateMotionPosition()
        StartMotionRendering()
        HideFlipClock(False)
    End Sub

    '刷新一次布局信息（显示区域、基准位置、裁剪），避免逐帧查询布局
    Private Sub RefreshMotionLayout()
        If MotionCanvas.Visibility <> Visibility.Visible Then Exit Sub
        If Not MotionCanvas.IsLoaded Then Exit Sub
        If MotionCanvas.ActualHeight <= 0 Then Exit Sub

        Dim slot As System.Windows.Rect = System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(timelabel)
        If slot.Width <= 0 Then Exit Sub

        MotionSlotRect = slot
        MotionTimeBaseY = timelabel.TranslatePoint(New System.Windows.Point(0, 0), MotionCanvas).Y
        MotionDateBaseY = datelabel.TranslatePoint(New System.Windows.Point(0, 0), MotionCanvas).Y

        '把动画限制在当前显示区域内：居中为全屏，左/右为半屏
        Dim clipRect As New System.Windows.Rect(slot.X, 0, slot.Width, MotionCanvas.ActualHeight)
        If MotionClipRect <> clipRect Then
            MotionClipRect = clipRect
            MotionCanvas.Clip = New RectangleGeometry(clipRect)
        End If

        '基准位置只设置一次，后续动画只改变渲染变换，不触发布局
        Canvas.SetLeft(MotionLabel, 0)
        Canvas.SetTop(MotionLabel, MotionTimeBaseY)
        Canvas.SetLeft(MotionDateLabel, 0)
        Canvas.SetTop(MotionDateLabel, MotionDateBaseY)
        MotionLayoutDirty = False
    End Sub

    '刷新动态时间和日期位置（只更新渲染变换）
    Private Function UpdateMotionPosition() As Boolean
        If MotionCanvas.Visibility <> Visibility.Visible Then Return False
        If Not MotionCanvas.IsLoaded Then Return False
        If MotionTextDirty Then UpdateMotionText()
        If MotionLayoutDirty Then RefreshMotionLayout()
        If MotionLayoutDirty Then Return False
        If MotionTimeTextWidth <= 0 OrElse MotionDateTextWidth <= 0 Then Return False

        Dim slot As System.Windows.Rect = MotionSlotRect
        Dim timeWidth As Double = MotionTimeTextWidth
        Dim dateWidth As Double = MotionDateTextWidth
        Dim targetTimeX As Double = 0
        Dim targetDateX As Double = 0

        If My.Application.MotionStyle = 1 Then
            Dim travel As Double = slot.Width + timeWidth
            If travel <= 0 Then Return False
            Dim distance As Double = MotionDistance - Math.Floor(MotionDistance / travel) * travel
            Dim localX As Double
            If My.Application.MotionDirection = 1 Then
                localX = -timeWidth + distance '向右
            Else
                localX = slot.Width - distance '向左
            End If
            targetTimeX = slot.X + localX
        ElseIf My.Application.MotionStyle = 2 Then
            Dim margin As Double = My.Application.MotionMargin
            If margin < 0 Then margin = 0
            Dim minX As Double = slot.X + margin
            Dim maxX As Double = slot.X + slot.Width - timeWidth - margin
            If maxX < minX Then
                Dim centerX As Double = (slot.X + (slot.Width - timeWidth) / 2)
                minX = centerX
                maxX = centerX
            End If

            Dim amplitude As Double = (maxX - minX) / 2
            Dim offset As Double = 0
            If amplitude > 0.5 Then
                Dim cycle As Double = amplitude * 4
                Dim distance As Double = MotionDistance - Math.Floor(MotionDistance / cycle) * cycle
                If distance <= amplitude Then
                    offset = distance
                ElseIf distance <= amplitude * 3 Then
                    offset = amplitude * 2 - distance
                Else
                    offset = distance - cycle
                End If
            End If

            targetTimeX = (minX + maxX) / 2 + offset
        End If

        targetDateX = targetTimeX + (timeWidth - dateWidth) / 2
        Dim changed As Boolean = Double.IsNaN(MotionLastTimeX) OrElse
                                 Math.Abs(targetTimeX - MotionLastTimeX) > 0.01 OrElse
                                 Math.Abs(targetDateX - MotionLastDateX) > 0.01
        MotionTimeTransform.X = targetTimeX
        MotionDateTransform.X = targetDateX
        MotionLastTimeX = targetTimeX
        MotionLastDateX = targetDateX
        Return changed
    End Function

    '同步动态时间和日期的显示文本
    Private Sub UpdateMotionText()
        If MotionCanvas.Visibility <> Visibility.Visible Then Exit Sub
        MotionLabel.Text = timelabel.Text
        MotionDateLabel.Text = datelabel.Text
        MotionLabel.Measure(New System.Windows.Size(Double.PositiveInfinity, Double.PositiveInfinity))
        MotionDateLabel.Measure(New System.Windows.Size(Double.PositiveInfinity, Double.PositiveInfinity))
        If MotionTimeTextWidth <= 0 Then MotionTimeTextWidth = MotionLabel.DesiredSize.Width
        If MotionDateTextWidth <= 0 Then MotionDateTextWidth = MotionDateLabel.DesiredSize.Width
        MotionTextDirty = False
    End Sub

    '使用 CompositionTarget.Rendering 与显示器刷新同步，避免 DispatcherTimer 抖动
    '强制窗口覆盖整个显示器（包括 Win7 任务栏）
    Private Sub ApplyFullscreenBoundsNow()
        Try
            Dim handle As IntPtr = New System.Windows.Interop.WindowInteropHelper(Me).Handle
            If handle = IntPtr.Zero Then Exit Sub
            Dim bounds As System.Drawing.Rectangle = System.Windows.Forms.Screen.FromHandle(handle).Bounds
            Dim HWND_TOPMOST As New IntPtr(-1)
            SetWindowPos(handle, HWND_TOPMOST, bounds.Left, bounds.Top, bounds.Width, bounds.Height, &H40 Or &H20)
        Catch ex As Exception
        End Try
    End Sub

    Private Sub ForceFullscreenBounds()
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, New Action(AddressOf ApplyFullscreenBoundsNow))
    End Sub

    <DllImport("user32.dll")>
    Private Shared Function SetWindowPos(hWnd As IntPtr, hWndInsertAfter As IntPtr, X As Integer, Y As Integer, cx As Integer, cy As Integer, uFlags As Integer) As Boolean
    End Function

    Private Sub StartMotionRendering()
        If MotionAppliedStyle <> 1 AndAlso MotionAppliedStyle <> 2 Then Exit Sub
        If Not MotionRenderingHooked Then
            AddHandler CompositionTarget.Rendering, AddressOf CompositionTarget_Rendering
            MotionRenderingHooked = True
            MotionLastRenderTime = -1
            MotionRenderAccumulator = 0
        End If
    End Sub

    Private Sub StopMotionRendering()
        If MotionRenderingHooked Then
            RemoveHandler CompositionTarget.Rendering, AddressOf CompositionTarget_Rendering
            MotionRenderingHooked = False
            MotionLastRenderTime = -1
            MotionRenderAccumulator = 0
        End If
    End Sub

    Private Sub CompositionTarget_Rendering(sender As Object, e As EventArgs)
        Dim args As RenderingEventArgs = TryCast(e, RenderingEventArgs)
        If args Is Nothing Then Exit Sub
        Dim now As Double = args.RenderingTime.TotalSeconds
        If MotionLastRenderTime < 0 Then
            MotionLastRenderTime = now
            Exit Sub
        End If
        Dim elapsed As Double = now - MotionLastRenderTime
        MotionLastRenderTime = now
        If elapsed <= 0 Then Exit Sub
        If elapsed > 0.25 Then elapsed = 0.016
        MotionRenderAccumulator += elapsed
        Dim fps As Integer = My.Application.MotionFps
        If fps > 0 Then
            If MotionRenderAccumulator < (1.0 / fps) * 0.9 Then Exit Sub
        End If
        Dim dt As Double = MotionRenderAccumulator
        MotionRenderAccumulator = 0
        Dim speed As Double = My.Application.MotionSpeed
        If speed < 20 Then speed = 240
        MotionDistance += speed * dt
        If UpdateMotionPosition() Then CountAppFrame()
    End Sub

    '布局/尺寸变化时才刷新基准信息
    Private Sub MotionCanvas_SizeChanged(sender As Object, e As SizeChangedEventArgs) Handles MotionCanvas.SizeChanged
        MotionLayoutDirty = True
    End Sub

    Private Sub MotionLabels_LayoutUpdated(sender As Object, e As EventArgs) Handles timelabel.LayoutUpdated, datelabel.LayoutUpdated
        If MotionAppliedStyle = 1 OrElse MotionAppliedStyle = 2 Then MotionLayoutDirty = True
    End Sub

    '显示/隐藏动态时间实际渲染帧率，而不是显示器刷新率
    Private Sub SetUIDebugFps()
        If FpsLabel Is Nothing Then Exit Sub
        If My.Application.ShowFps = 1 Then
            FpsLabel.Visibility = Visibility.Visible
            If My.Application.MotionStyle = 0 Then
                FpsLastUpdate.Stop()
                FpsLabel.Text = "动态未启用"
            Else
                If Not FpsLastUpdate.IsRunning Then
                    FpsFrameCount = 0
                    FpsLastUpdate.Restart()
                    FpsLabel.Text = "动态 -- FPS"
                End If
            End If
        Else
            FpsLabel.Visibility = Visibility.Collapsed
            FpsLastUpdate.Stop()
        End If
    End Sub

    '动态时间实际改变了渲染位置才算一帧
    Private Sub CountAppFrame()
        If My.Application.ShowFps <> 1 OrElse My.Application.MotionStyle = 0 Then Exit Sub
        FpsFrameCount += 1
        If FpsLastUpdate.ElapsedMilliseconds >= 1000 Then
            Dim seconds As Double = FpsLastUpdate.Elapsed.TotalSeconds
            Dim fps As Double = If(seconds > 0, FpsFrameCount / seconds, 0)
            FpsLabel.Text = "动态 " & fps.ToString("0") & " FPS"
            FpsFrameCount = 0
            FpsLastUpdate.Restart()
        End If
    End Sub

    Private Sub MainWindow_Closed(sender As Object, e As EventArgs) Handles MyBase.Closed
        StopMotionRendering()
    End Sub

#End Region

#Region "检查更新模块"
    '获取更新（延迟到启动渲染完成后，在后台线程执行网络请求）
    Private Async Sub PrgGetUpdate()
        Await Task.Delay(1200)
        Await Task.Run(Sub()
                           Try
                               Dim Upstate As Boolean
                               Upstate = CheckUpdate()
                               If Upstate = True Then
                                   Dim Getup As Integer
                                   Getup = GetUpdate()
                                   If Not Getup = 2 Then
                                       My.Application.UpdateOK = 0
                                   Else
                                       My.Application.UpdateOK = 1
                                       My.Application.UpdateTitle = Replace(My.Application.UpdateTitle, "{upver}", My.Application.UpdateVer)
                                       My.Application.UpdateMsg = Replace(My.Application.UpdateMsg, "{upver}", My.Application.UpdateVer)
                                       My.Application.UpdateTitle = Replace(My.Application.UpdateTitle, "{cuver}", My.Application.Info.Version.ToString)
                                       My.Application.UpdateMsg = Replace(My.Application.UpdateMsg, "{cuver}", My.Application.Info.Version.ToString)
                                   End If
                               Else
                                   My.Application.UpdateOK = 0
                               End If
                           Catch ex As Exception
                               My.Application.UpdateOK = 0
                           End Try
                       End Sub)
    End Sub

    '检查更新
    Public Function CheckUpdate()
        '版本检查
        Dim verf As String
        Dim verstr As String = ""
        Dim vernum As Integer
        verf = My.Application.GetSource(My.Resources.updateurl & "/upver.json")
        If verf = "" Then
            Return False
            Exit Function
        End If
        Try
            Dim NoticeObject As JObject = JObject.Parse(verf)
            vernum = CInt(NoticeObject("verm"))
            verstr = CStr(NoticeObject("ver"))
        Catch ex As Exception
        End Try
        Dim needupt As Boolean
        If vernum > My.Application.AppBuildNumber Then
            needupt = True
        Else
            needupt = False
        End If
        My.Application.UpdateVer = verstr
        Return needupt
    End Function
    '获取更新
    Public Function GetUpdate()
        '获取更新信息
        Dim veri As String
        veri = My.Application.GetSource(My.Resources.updateurl & "/upinfo.json")
        If veri = "" Then
            Return (1)
            Exit Function
        End If
        Dim applink As String = ""
        Dim updatetitle As String = ""
        Dim updateinfo As String = ""
        Dim focupdate As Integer
        Dim rurl As String = ""
        Try
            Dim VerObject As JObject = JObject.Parse(veri)

            rurl = CStr(VerObject("rurl"))
            If rurl <> "" Then
                Exit Try
            End If

            applink = CStr(VerObject("upl"))
            updatetitle = CStr(VerObject("upt"))
            Dim InfoText As JArray = VerObject("upm")
            For i = 0 To InfoText.Count - 1
                If i = InfoText.Count - 1 Then
                    updateinfo = updateinfo & InfoText(i).ToString
                Else
                    updateinfo = updateinfo & InfoText(i).ToString & vbCrLf
                End If
            Next
            'updateinfo = CStr(VerObject("updateinfo"))
            focupdate = CStr(VerObject("uf"))
            'verstr = CStr(NoticeObject("ver"))
        Catch ex As Exception
        End Try
        '获取更新信息（重定向）
        If rurl <> "" Then
            Dim veri2 As String
            veri2 = My.Application.GetSource(rurl)
            If veri2 = "" Then
                Return (1)
                Exit Function
            End If
            Try
                Dim VerObject As JObject = JObject.Parse(veri2)

                applink = CStr(VerObject("upl"))
                updatetitle = CStr(VerObject("upt"))
                Dim InfoText As JArray = VerObject("upm")
                For i = 0 To InfoText.Count - 1
                    If i = InfoText.Count - 1 Then
                        updateinfo = updateinfo & InfoText(i).ToString
                    Else
                        updateinfo = updateinfo & InfoText(i).ToString & vbCrLf
                    End If
                Next
                'updateinfo = CStr(VerObject("updateinfo"))
                focupdate = CStr(VerObject("uf"))
                'verstr = CStr(NoticeObject("ver"))
            Catch ex As Exception
            End Try
        End If
        My.Application.UpdateUrl = applink
        My.Application.UpdateTitle = updatetitle
        My.Application.UpdateMsg = updateinfo
        Return (2)
    End Function
#End Region

    '获取系统版本函数
    Function GetOSVersion() As Version
        Dim strBuild1, strBuild2, strBuild3, strBuild4 As String
        Try '尝试读取HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion，因为.Net内置的版本函数在Win10以上使用会获取到错误的版本
            Dim regKey As Microsoft.Win32.RegistryKey
            regKey = Microsoft.Win32.Registry.LocalMachine.OpenSubKey("SOFTWARE\Microsoft\Windows NT\CurrentVersion")
            strBuild1 = regKey.GetValue("CurrentMajorVersionNumber").ToString
            strBuild2 = regKey.GetValue("CurrentMinorVersionNumber").ToString
            strBuild3 = regKey.GetValue("CurrentBuild").ToString
            strBuild4 = regKey.GetValue("UBR").ToString
            regKey.Close()
        Catch ex As Exception
            Return Environment.OSVersion.Version '如果读取注册表出错就返回.Net内置的版本函数获取到的版本号
            Exit Function
        End Try
        Return New Version(strBuild1, strBuild2, strBuild3, strBuild4) '返回读取的系统版本
    End Function
    '定时器获取时间
    '只翻动发生变化的字符；未变化字符保持静止
    Private Sub UpdateFlipClock(text As String)
        If My.Application.ClockFlip <> 1 OrElse My.Application.MotionStyle <> 0 Then
            HideFlipClock(My.Application.MotionStyle = 0)
            Exit Sub
        End If
        If text Is Nothing Then text = timelabel.Text
        timelabel.Visibility = Visibility.Hidden
        FlipClockCanvas.Visibility = Visibility.Visible

        Dim styleKey As String = GetFlipStyleKey()
        If styleKey <> FlipStyleKey OrElse FlipCharLabels.Count <> text.Length Then
            FlipStyleKey = styleKey
            BuildFlipClock(text)
            Exit Sub
        End If

        For i As Integer = 0 To text.Length - 1
            Dim oldChar As String = Convert.ToString(FlipCharLabels(i).Tag)
            Dim newChar As String = text.Substring(i, 1)
            If oldChar <> newChar Then
                If oldChar = ":" OrElse newChar = ":" Then
                    '冒号与数字互相切换时重建上下文标签
                    BuildFlipClock(text)
                    Exit Sub
                End If
                AnimateFlipChar(FlipCharLabels(i), newChar)
            End If
        Next
    End Sub

    Private Function GetFlipStyleKey() As String
        Dim colorText As String = ""
        Dim brush As SolidColorBrush = TryCast(timelabel.Foreground, SolidColorBrush)
        If brush IsNot Nothing Then colorText = brush.Color.ToString()
        Return timelabel.FontFamily.Source & "|" & timelabel.FontSize.ToString() & "|" &
               timelabel.FontWeight.ToString() & "|" & timelabel.FontStyle.ToString() & "|" & colorText
    End Function

    Private Function MeasureFlipTextWidth(text As String, size As Double, weight As FontWeight, style As System.Windows.FontStyle) As Double
        Dim probe As New TextBlock()
        probe.FontFamily = timelabel.FontFamily
        probe.FontSize = size
        probe.FontWeight = weight
        probe.FontStyle = style
        probe.Text = text
        probe.SetValue(System.Windows.Documents.Typography.NumeralAlignmentProperty,
                       timelabel.GetValue(System.Windows.Documents.Typography.NumeralAlignmentProperty))
        probe.SetValue(System.Windows.Documents.Typography.ContextualAlternatesProperty, True)
        probe.Measure(New System.Windows.Size(Double.PositiveInfinity, Double.PositiveInfinity))
        Return probe.DesiredSize.Width
    End Function

    Private Sub BuildFlipClock(text As String)
        FlipClockCanvas.Children.Clear()
        FlipCharLabels.Clear()
        FlipCharLayoutWidths.Clear()
        FlipCharOffsets.Clear()
        For i As Integer = 0 To text.Length - 1
            Dim ch As String = text.Substring(i, 1)
            Dim label As New TextBlock()
            label.FontFamily = timelabel.FontFamily
            label.FontSize = timelabel.FontSize
            label.FontWeight = timelabel.FontWeight
            label.FontStyle = timelabel.FontStyle
            label.Foreground = timelabel.Foreground
            label.RenderTransformOrigin = New System.Windows.Point(0.5, 0.5)
            label.RenderTransform = New ScaleTransform(1, 1)
            label.SetValue(System.Windows.Documents.Typography.NumeralAlignmentProperty,
                           timelabel.GetValue(System.Windows.Documents.Typography.NumeralAlignmentProperty))
            label.SetValue(System.Windows.Documents.Typography.ContextualAlternatesProperty, True)

            If ch = ":" Then
                '冒号在逐字符层中是孤立的；用不可见数字提供 calt 上下文，
                '字符占位仍按冒号本身计算，不可见数字只作为透明绘制越界，不改变时间宽度。
                Dim contextWidth As Double = MeasureFlipTextWidth("0:0", timelabel.FontSize, timelabel.FontWeight, timelabel.FontStyle)
                Dim zeroWidth As Double = MeasureFlipTextWidth("0", timelabel.FontSize, timelabel.FontWeight, timelabel.FontStyle)
                Dim colonWidth As Double = contextWidth - zeroWidth * 2
                If colonWidth <= 0 Then
                    colonWidth = MeasureFlipTextWidth(":", timelabel.FontSize, timelabel.FontWeight, timelabel.FontStyle)
                End If
                label.Inlines.Add(New Run("0") With {.Foreground = System.Windows.Media.Brushes.Transparent})
                label.Inlines.Add(New Run(":"))
                label.Inlines.Add(New Run("0") With {.Foreground = System.Windows.Media.Brushes.Transparent})
                label.Tag = ":"
                label.Measure(New System.Windows.Size(Double.PositiveInfinity, Double.PositiveInfinity))
                FlipCharLayoutWidths.Add(colonWidth)
                FlipCharOffsets.Add(-zeroWidth)
            Else
                label.Text = ch
                label.Tag = ch
                label.Measure(New System.Windows.Size(Double.PositiveInfinity, Double.PositiveInfinity))
                FlipCharLayoutWidths.Add(label.DesiredSize.Width)
                FlipCharOffsets.Add(0)
            End If
            FlipClockCanvas.Children.Add(label)
            FlipCharLabels.Add(label)
        Next
        LayoutFlipChars()
    End Sub

    Private Sub LayoutFlipChars()
        If FlipCharLabels.Count = 0 OrElse FlipCharLayoutWidths.Count <> FlipCharLabels.Count Then Exit Sub
        Dim totalWidth As Double = 0
        For i As Integer = 0 To FlipCharLayoutWidths.Count - 1
            totalWidth += FlipCharLayoutWidths(i)
        Next
        Dim canvasWidth As Double = FlipClockCanvas.ActualWidth
        If canvasWidth <= 0 Then canvasWidth = timelabel.ActualWidth
        If canvasWidth <= 0 Then canvasWidth = totalWidth
        Dim x As Double = (canvasWidth - totalWidth) / 2
        For i As Integer = 0 To FlipCharLabels.Count - 1
            Canvas.SetLeft(FlipCharLabels(i), x + FlipCharOffsets(i))
            Canvas.SetTop(FlipCharLabels(i), 0)
            x += FlipCharLayoutWidths(i)
        Next
    End Sub

    Private Sub AnimateFlipChar(label As TextBlock, newChar As String)
        Dim scale As ScaleTransform = TryCast(label.RenderTransform, ScaleTransform)
        If scale Is Nothing Then
            label.Text = newChar
            label.Tag = newChar
            Exit Sub
        End If
        Dim flipOut As New DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(110)) With {
            .EasingFunction = New CubicEase() With {.EasingMode = EasingMode.EaseIn}
        }
        AddHandler flipOut.Completed, Sub(sender As Object, e As EventArgs)
                                          label.Text = newChar
                                          label.Tag = newChar
                                          label.Measure(New System.Windows.Size(Double.PositiveInfinity, Double.PositiveInfinity))
                                          Dim idx As Integer = FlipCharLabels.IndexOf(label)
                                          If idx >= 0 AndAlso idx < FlipCharLayoutWidths.Count Then
                                              FlipCharLayoutWidths(idx) = label.DesiredSize.Width
                                          End If
                                          LayoutFlipChars()
                                          Dim flipIn As New DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)) With {
                                              .EasingFunction = New CubicEase() With {.EasingMode = EasingMode.EaseOut}
                                          }
                                          AddHandler flipIn.Completed, Sub(s2 As Object, e2 As EventArgs)
                                                                           scale.BeginAnimation(ScaleTransform.ScaleYProperty, Nothing)
                                                                           scale.ScaleY = 1
                                                                       End Sub
                                          scale.BeginAnimation(ScaleTransform.ScaleYProperty, flipIn)
                                      End Sub
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, flipOut)
    End Sub

    Private Sub HideFlipClock(showBaseLabel As Boolean)
        For Each label As TextBlock In FlipCharLabels
            Dim scale As ScaleTransform = TryCast(label.RenderTransform, ScaleTransform)
            If scale IsNot Nothing Then
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, Nothing)
                scale.ScaleY = 1
            End If
        Next
        FlipCharLabels.Clear()
        FlipCharLayoutWidths.Clear()
        FlipCharOffsets.Clear()
        FlipStyleKey = ""
        FlipClockCanvas.Children.Clear()
        FlipClockCanvas.Visibility = Visibility.Collapsed
        If showBaseLabel AndAlso My.Application.MotionStyle = 0 Then timelabel.Visibility = Visibility.Visible
    End Sub

    '关闭翻页或动态时间模式时复原
    Private Sub SetUIClockFlip()
        If My.Application.ClockFlip = 1 AndAlso My.Application.MotionStyle = 0 Then
            UpdateFlipClock(timelabel.Text)
        Else
            HideFlipClock(My.Application.MotionStyle = 0)
        End If
    End Sub

    Private Sub Timer1_Tick()
        Dim aa As String = ""
        Try
            aa = Format(Now, My.Application.TimeFormat)
        Catch ex As Exception
            aa = Format(Now, "HH:mm:ss")
            My.Application.TimeFormat = "HH:mm:ss"
            Try
                My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "TimeFormat", My.Application.TimeFormat, RegistryValueKind.String)
            Catch eex As Exception
            End Try
            MessageBox.Show("格式化时间失败，已重置默认时间格式。", "错误", MessageBoxButton.OK, MessageBoxImage.Error)
        End Try
        Dim timeChanged As Boolean = (timelabel.Text <> aa)
        If timeChanged Then
            If My.Application.ClockFlip = 1 AndAlso My.Application.MotionStyle = 0 Then
                UpdateFlipClock(aa)
                timelabel.Text = aa
            Else
                timelabel.Text = aa
            End If
        End If
        Dim a As String = ""
        Try
            a = Format(Now, My.Application.DateFormat)
        Catch ex As Exception
            a = Format(Now, "yyyy年 M月 d日")
            My.Application.DateFormat = "yyyy年 M月 d日"
            Try
                My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "DateFormat", My.Application.DateFormat, RegistryValueKind.String)
            Catch eex As Exception
            End Try
            MessageBox.Show("格式化日期失败，已重置默认日期格式。", "错误", MessageBoxButton.OK, MessageBoxImage.Error)
        End Try
        Dim dateChanged As Boolean = (a <> datelabel.Text)
        If dateChanged Then
            datelabel.Text = a
            UpdateContentOffset()
        End If
        If (timeChanged OrElse dateChanged) AndAlso My.Application.MotionStyle <> 0 Then
            MotionTextDirty = True
            UpdateMotionText()
        End If
        a = Nothing
        aa = Nothing
    End Sub
    '定时器更新设置
    Private Sub UpSettingTimer_Tick()
        If My.Application.SettingsState = 1 Then
            My.Application.SettingsState = 0
            SetUIText()
            SetUIFont()
            SetUIColor()
            SetUITopMost()
            ApplyTimePosition(My.Application.TimePosition)
            SetUIMotion()
            SetUIDebugFps()
            SetUIClockFlip()
            'If HideTextState = 1 Then
            '    Me.Dispatcher.Invoke(New HideTextStateSub(AddressOf SetUIText), 0)
            'Else
            '    Me.Dispatcher.Invoke(New HideTextStateSub(AddressOf SetUIText), 1)
            'End If
        End If
    End Sub
    '主题
    Private Async Sub Themeb_Click(sender As Object, e As RoutedEventArgs)
        '切换主题会重载资源并触发布局，暂停动画避免与主题更新争抢 UI 线程
        StopMotionRendering()
        If ThemeManager.Current.ApplicationTheme = ApplicationTheme.Dark Then
            ThemeManager.Current.ApplicationTheme = ApplicationTheme.Light
            Themeb.Label = "浅色"
            Themeb.ToolTip = "当前颜色为浅色模式"
            If CType(timelabel.Foreground, SolidColorBrush).Color = System.Windows.Media.Color.FromRgb(255, 255, 255) Then
                timelabel.Foreground = New SolidColorBrush(System.Windows.Media.Color.FromRgb(0, 0, 0))
                My.Application.TimeColor = System.Drawing.Color.FromArgb(0, 0, 0)
                Try
                    My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "TimeColorR", 0, RegistryValueKind.DWord)
                Catch ex As Exception
                End Try
                Try
                    My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "TimeColorG", 0, RegistryValueKind.DWord)
                Catch ex As Exception
                End Try
                Try
                    My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "TimeColorB", 0, RegistryValueKind.DWord)
                Catch ex As Exception
                End Try
            End If
            If CType(datelabel.Foreground, SolidColorBrush).Color = System.Windows.Media.Color.FromRgb(255, 255, 255) Then
                datelabel.Foreground = New SolidColorBrush(System.Windows.Media.Color.FromRgb(0, 0, 0))
                My.Application.DateColor = System.Drawing.Color.FromArgb(0, 0, 0)
                Try
                    My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "DateColorR", 0, RegistryValueKind.DWord)
                Catch ex As Exception
                End Try
                Try
                    My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "DateColorG", 0, RegistryValueKind.DWord)
                Catch ex As Exception
                End Try
                Try
                    My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "DateColorB", 0, RegistryValueKind.DWord)
                Catch ex As Exception
                End Try
            End If
            SetUIBackground()
            Dispatcher.BeginInvoke(DispatcherPriority.Render, New Action(AddressOf StartMotionRendering))
            Await Task.Delay(2000)
            If Themeb.Label = "浅色" Then
                If My.Application.HideTextState = 0 Then
                    Themeb.Label = "颜色"
                Else
                    Themeb.Label = ""
                End If
                Try
                    My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "Theme", "Light", RegistryValueKind.String)
                Catch ex As Exception
                End Try
            End If
        Else
            ThemeManager.Current.ApplicationTheme = ApplicationTheme.Dark
            Themeb.Label = "深色"
            Themeb.ToolTip = "当前颜色为深色模式"
            If CType(timelabel.Foreground, SolidColorBrush).Color = System.Windows.Media.Color.FromRgb(0, 0, 0) Then
                timelabel.Foreground = New SolidColorBrush(System.Windows.Media.Color.FromRgb(255, 255, 255))
                My.Application.TimeColor = System.Drawing.Color.FromArgb(255, 255, 255)
                Try
                    My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "TimeColorR", 255, RegistryValueKind.DWord)
                Catch ex As Exception
                End Try
                Try
                    My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "TimeColorG", 255, RegistryValueKind.DWord)
                Catch ex As Exception
                End Try
                Try
                    My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "TimeColorB", 255, RegistryValueKind.DWord)
                Catch ex As Exception
                End Try
            End If
            If CType(datelabel.Foreground, SolidColorBrush).Color = System.Windows.Media.Color.FromRgb(0, 0, 0) Then
                datelabel.Foreground = New SolidColorBrush(System.Windows.Media.Color.FromRgb(255, 255, 255))
                My.Application.DateColor = System.Drawing.Color.FromArgb(255, 255, 255)
                Try
                    My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "DateColorR", 255, RegistryValueKind.DWord)
                Catch ex As Exception
                End Try
                Try
                    My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "DateColorG", 255, RegistryValueKind.DWord)
                Catch ex As Exception
                End Try
                Try
                    My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "DateColorB", 255, RegistryValueKind.DWord)
                Catch ex As Exception
                End Try
            End If

            SetUIBackground()
            Dispatcher.BeginInvoke(DispatcherPriority.Render, New Action(AddressOf StartMotionRendering))
            Await Task.Delay(2000)
            If Themeb.Label = "深色" Then
                If My.Application.HideTextState = 0 Then
                    Themeb.Label = "颜色"
                Else
                    Themeb.Label = ""
                End If
                Try
                    My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "Theme", "Dark", RegistryValueKind.String)
                Catch ex As Exception
                End Try
            End If
        End If
        SetUIBackground()
    End Sub
    '设置
    Private Sub Settingb_Click(sender As Object, e As RoutedEventArgs)
        Dim isFullscreen As Boolean = (Me.WindowStyle = WindowStyle.None AndAlso Me.WindowState = WindowState.Maximized)
        Dim SettingWindow As New LockTimeSettingWindow(isFullscreen)
        SettingWindow.Owner = Me
        SettingWindow.ShowDialog()
        'Await Task.Run(Sub()
        '                   Dim SettingWindow As New LockTimeSettingWindow
        '                   SettingWindow.ShowDialog()
        '               End Sub)
    End Sub
    '退出
    Private Sub Exitb_Click(sender As Object, e As RoutedEventArgs)
        Me.Close()
    End Sub
    '退出事件
    Private Async Sub MainWindow_Closing(sender As Object, e As ComponentModel.CancelEventArgs) 'Handles Me.Closing
        If ScreenSaverMode OrElse LoadOnly Then
            e.Cancel = False
            Exit Sub
        End If

        If My.Application.ExitConfirm = 0 Then
            '用户已关闭退出确认，直接关闭窗口
            e.Cancel = False
            Exit Sub
        End If

        e.Cancel = True
        Dim dialog As ContentDialog = New ContentDialog()
        dialog.Title = "确定要退出时钟锁屏吗？"
        dialog.PrimaryButtonText = "确定"
        'dialog.SecondaryButtonText = "Don't Save"
        dialog.CloseButtonText = "取消"
        dialog.DefaultButton = ContentDialogButton.Close
        dialog.Content = "这将会退出时钟锁屏"
        Dim result = Await dialog.ShowAsync()
        If result = ContentDialogResult.Primary Then
            e.Cancel = False
            'Me.Close()
            End
        Else
            e.Cancel = True
        End If
    End Sub
    '窗口/非窗口化
    Private Sub Windowsb_Click(sender As Object, e As RoutedEventArgs)
        If Me.WindowState = WindowState.Maximized Then
            Primitives.TitleBar.SetHeight(Me, 36)
            Me.WindowStyle = WindowStyle.SingleBorderWindow
            Me.WindowState = WindowState.Normal
            Me.Topmost = (My.Application.AppTopMost = 1)
            If My.Application.HideTextState = 0 Then
                Me.Windowb.Label = "全屏"
            Else
                Me.Windowb.Label = ""
            End If

            Me.Windowb.ToolTip = "全屏模式"
            ' 获取当前窗体的 DPI
            Dim dpiX = CInt(GetType(SystemParameters).GetProperty("DpiX", BindingFlags.NonPublic Or BindingFlags.Static).GetValue(Nothing, Nothing))
            Dim dpiY = CInt(GetType(SystemParameters).GetProperty("Dpi", BindingFlags.NonPublic Or BindingFlags.Static).GetValue(Nothing, Nothing))
            'If currentDpiX <> DefaultDPI OrElse currentDpiY <> DefaultDPI Then
            '计算缩放比例
            Dim scaleX As Single = dpiX / 96
            Dim scaleY As Single = dpiY / 96
            'WPF 位置默认已经乘了DPI，如果调整位置，要给DPI模拟后的位置（Me.Width已经默认模拟了DPI）
            Me.Left = (System.Windows.Forms.SystemInformation.PrimaryMonitorSize.Width / scaleX - Me.Width) / 2
            Me.Top = (System.Windows.Forms.SystemInformation.PrimaryMonitorSize.Height / scaleY - Me.Height) / 2
            'Dim FontIcon1 = New FontIcon()
            'FontIcon1.FontFamily = New FontFamily("Segoe Fluent Icons")
            'FontIcon1.Glyph = "\xE740"
            'Windowb.Icon = FontIcon1
        Else
            Primitives.TitleBar.SetHeight(Me, 0)
            Me.WindowStyle = WindowStyle.None
            Me.WindowState = WindowState.Maximized
            Me.Topmost = True
            ForceFullscreenBounds()
            If My.Application.HideTextState = 0 Then
                Me.Windowb.Label = "窗口"
            Else
                Me.Windowb.Label = ""
            End If
            Me.Windowb.ToolTip = "窗口模式"
            Me.Left = 0
            Me.Top = 0
            'Dim FontIcon1 = New FontIcon()
            'FontIcon1.FontFamily = New FontFamily("Segoe Fluent Icons")
            'FontIcon1.Glyph = "\xF597"
            'Windowb.Icon = FontIcon1
        End If
    End Sub
    '应用时间位置；persist 为 True 时同时写入注册表
    Private Sub ApplyTimePosition(position As Integer, Optional persist As Boolean = False)
        If position < 0 OrElse position > 4 Then position = 0
        My.Application.TimePosition = position

        datelabel.SetValue(Grid.ColumnProperty, 0)
        datelabel.SetValue(Grid.ColumnSpanProperty, 2)
        timelabel.SetValue(Grid.ColumnProperty, 0)
        timelabel.SetValue(Grid.ColumnSpanProperty, 2)
        timelabel.SetValue(Grid.RowProperty, 0)
        timelabel.SetValue(Grid.RowSpanProperty, 2)
        datelabel.SetValue(Grid.RowProperty, 2)
        datelabel.SetValue(Grid.RowSpanProperty, 2)

        Select Case position
            Case 1 '靠左
                timelabel.SetValue(Grid.ColumnSpanProperty, 1)
                datelabel.SetValue(Grid.ColumnSpanProperty, 1)
            Case 2 '靠右
                timelabel.SetValue(Grid.ColumnProperty, 1)
                timelabel.SetValue(Grid.ColumnSpanProperty, 1)
                datelabel.SetValue(Grid.ColumnProperty, 1)
                datelabel.SetValue(Grid.ColumnSpanProperty, 1)
            Case 3 '顶部
                timelabel.SetValue(Grid.RowSpanProperty, 1)
                datelabel.SetValue(Grid.RowProperty, 1)
                datelabel.SetValue(Grid.RowSpanProperty, 1)
            Case 4 '底部
                timelabel.SetValue(Grid.RowProperty, 2)
                timelabel.SetValue(Grid.RowSpanProperty, 1)
                datelabel.SetValue(Grid.RowProperty, 3)
                datelabel.SetValue(Grid.RowSpanProperty, 1)
        End Select

        If persist Then
            Try
                My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "TimePosition", position, RegistryValueKind.DWord)
            Catch ex As Exception
            End Try
        End If
        SyncFlipClockToTimeLabel()
        ApplyToolbarPosition()
    End Sub

    '工具栏位置：RightLow（右下）、LeftLow（左下，反向排列）、RightHigh（右上）
    Private Sub ApplyToolbarPosition()
        Dim target As String = "RightLow"
        If My.Application.ToolbarShift = 1 Then
            Select Case My.Application.TimePosition
                Case 1 : target = "LeftLow"
                Case 3 : target = "RightHigh"
                Case Else : target = "RightLow"
            End Select
        End If

        Grid.SetRow(CommandBar1, 4)
        Grid.SetRowSpan(CommandBar1, 1)
        Grid.SetColumn(CommandBar1, 0)
        Grid.SetColumnSpan(CommandBar1, 2)
        If My.Application.ToolbarShift = 1 Then
            '窗口模式或较窄屏幕下不限制为半屏，避免工具栏被裁剪；全屏宽屏时才约束到时钟所在半区
            Dim canConstrain As Boolean = (Me.WindowStyle = WindowStyle.None) AndAlso Me.ActualWidth >= 1500
            If canConstrain Then
                Select Case My.Application.TimePosition
                    Case 1
                        Grid.SetColumn(CommandBar1, 0)
                        Grid.SetColumnSpan(CommandBar1, 1)
                    Case 2
                        Grid.SetColumn(CommandBar1, 1)
                        Grid.SetColumnSpan(CommandBar1, 1)
                End Select
            End If
        End If
        CommandBar1.VerticalAlignment = VerticalAlignment.Bottom
        CommandBar1.HorizontalAlignment = HorizontalAlignment.Right
        CommandBar1.FlowDirection = FlowDirection.LeftToRight

        Select Case target
            Case "LeftLow"
                CommandBar1.HorizontalAlignment = HorizontalAlignment.Left
            Case "RightHigh"
                Grid.SetRow(CommandBar1, 0)
                CommandBar1.VerticalAlignment = VerticalAlignment.Top
        End Select
        ApplyToolbarItemOrder()
    End Sub

    '左低时只调整按钮顺序：位置按钮显示为“左 右 顶 底”，退出仍在最内侧
    Private Sub ApplyToolbarItemOrder()
        If ToolbarBaseItems.Count = 0 Then
            For Each item As iNKORE.UI.WPF.Modern.Controls.ICommandBarElement In CommandBar1.PrimaryCommands
                ToolbarBaseItems.Add(item)
            Next
        End If
        Dim wantLeft As Boolean = (My.Application.ToolbarShift = 1 AndAlso My.Application.TimePosition = 1)
        If wantLeft = ToolbarLeftOrderActive Then Exit Sub
        If ToolbarBaseItems.Count < 12 Then Exit Sub

        CommandBar1.PrimaryCommands.Clear()
        If wantLeft Then
            '左低视觉从左到右：左、右、顶、底、居中、窗口、背景、颜色、|、设置、|、退出
            CommandBar1.PrimaryCommands.Add(Leftb)
            CommandBar1.PrimaryCommands.Add(Rightb)
            CommandBar1.PrimaryCommands.Add(Topb)
            CommandBar1.PrimaryCommands.Add(Bottomb)
            CommandBar1.PrimaryCommands.Add(Centerb)
            CommandBar1.PrimaryCommands.Add(Windowb)
            CommandBar1.PrimaryCommands.Add(Backgroundb)
            CommandBar1.PrimaryCommands.Add(Themeb)
            CommandBar1.PrimaryCommands.Add(ToolbarBaseItems(3))
            CommandBar1.PrimaryCommands.Add(Settingb)
            CommandBar1.PrimaryCommands.Add(ToolbarBaseItems(1))
            CommandBar1.PrimaryCommands.Add(Exitb)
        Else
            For Each item As iNKORE.UI.WPF.Modern.Controls.ICommandBarElement In ToolbarBaseItems
                CommandBar1.PrimaryCommands.Add(item)
            Next
        End If
        ToolbarLeftOrderActive = wantLeft
    End Sub

    '逐字符翻页层必须跟随时间标签的 Grid 行/列/跨度和对齐方式
    Private Sub SyncFlipClockToTimeLabel()
        If FlipClockCanvas Is Nothing Then Exit Sub
        FlipClockCanvas.SetValue(Grid.RowProperty, timelabel.GetValue(Grid.RowProperty))
        FlipClockCanvas.SetValue(Grid.RowSpanProperty, timelabel.GetValue(Grid.RowSpanProperty))
        FlipClockCanvas.SetValue(Grid.ColumnProperty, timelabel.GetValue(Grid.ColumnProperty))
        FlipClockCanvas.SetValue(Grid.ColumnSpanProperty, timelabel.GetValue(Grid.ColumnSpanProperty))
        FlipClockCanvas.HorizontalAlignment = timelabel.HorizontalAlignment
        FlipClockCanvas.VerticalAlignment = timelabel.VerticalAlignment
    End Sub

    '居中
    Private Sub Centerb_Click(sender As Object, e As RoutedEventArgs)
        ApplyTimePosition(0, True)
    End Sub
    '靠左
    Private Sub Leftb_Click(sender As Object, e As RoutedEventArgs)
        ApplyTimePosition(1, True)
    End Sub
    '靠右
    Private Sub Rightb_Click(sender As Object, e As RoutedEventArgs)
        ApplyTimePosition(2, True)
    End Sub
    '顶部
    Private Sub Topb_Click(sender As Object, e As RoutedEventArgs)
        ApplyTimePosition(3, True)
    End Sub
    '底部
    Private Sub Bottomb_Click(sender As Object, e As RoutedEventArgs)
        ApplyTimePosition(4, True)
    End Sub
    '关闭退出确认时，点击非底部功能按钮区域直接退出
    Private Sub MainWindow_PreviewMouseDown(sender As Object, e As MouseButtonEventArgs) Handles Me.PreviewMouseDown
        If My.Application.ExitConfirm = 0 AndAlso My.Application.ExitClick = 1 Then
            If Not CommandBar1.IsMouseOver Then
                e.Handled = True
                Me.Close()
            End If
        End If
    End Sub

    '是否隐藏工具栏
    Private Sub Grid1_MouseDown(sender As Object, e As MouseButtonEventArgs) Handles Grid1.MouseDown
        If CommandBar1.Visibility = Visibility.Hidden Then
            CommandBar1.Visibility = Visibility.Visible
        Else
            CommandBar1.Visibility = Visibility.Hidden
        End If
    End Sub
    '更换背景
    Private Async Sub Backgroundb_Click(sender As Object, e As RoutedEventArgs)
        If WindowHelper.GetSystemBackdropType(Me) = iNKORE.UI.WPF.Modern.Helpers.Styles.BackdropType.None Then
            WindowHelper.SetSystemBackdropType(Me, iNKORE.UI.WPF.Modern.Helpers.Styles.BackdropType.Mica)
            Backgroundb.Label = "云母"
            Backgroundb.ToolTip = "当前背景效果为云母"
            Await Task.Delay(2000)
            If Backgroundb.Label = "云母" Then
                If My.Application.HideTextState = 0 Then
                    Backgroundb.Label = "背景"
                Else
                    Backgroundb.Label = ""
                End If
                Try
                    My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "Background", "Mica", RegistryValueKind.String)
                Catch ex As Exception
                End Try
            End If
        ElseIf WindowHelper.GetSystemBackdropType(Me) = iNKORE.UI.WPF.Modern.Helpers.Styles.BackdropType.Mica Then
            WindowHelper.SetSystemBackdropType(Me, iNKORE.UI.WPF.Modern.Helpers.Styles.BackdropType.Acrylic)
            Backgroundb.Label = "亚克力"
            Backgroundb.ToolTip = "当前背景效果为亚克力"
            Await Task.Delay(2000)
            If Backgroundb.Label = "亚克力" Then
                If My.Application.HideTextState = 0 Then
                    Backgroundb.Label = "背景"
                Else
                    Backgroundb.Label = ""
                End If
                Try
                    My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "Background", "Acrylic", RegistryValueKind.String)
                Catch ex As Exception
                End Try
            End If
        ElseIf WindowHelper.GetSystemBackdropType(Me) = iNKORE.UI.WPF.Modern.Helpers.Styles.BackdropType.Acrylic Then
            WindowHelper.SetSystemBackdropType(Me, iNKORE.UI.WPF.Modern.Helpers.Styles.BackdropType.Tabbed)
            Backgroundb.Label = "Tabbed"
            Backgroundb.ToolTip = "当前背景效果为Tabbed"
            Await Task.Delay(2000)
            If Backgroundb.Label = "Tabbed" Then
                If My.Application.HideTextState = 0 Then
                    Backgroundb.Label = "背景"
                Else
                    Backgroundb.Label = ""
                End If
                Try
                    My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "Background", "Tabbed", RegistryValueKind.String)
                Catch ex As Exception
                End Try
            End If
        ElseIf WindowHelper.GetSystemBackdropType(Me) = iNKORE.UI.WPF.Modern.Helpers.Styles.BackdropType.Tabbed Then
            WindowHelper.SetSystemBackdropType(Me, iNKORE.UI.WPF.Modern.Helpers.Styles.BackdropType.Acrylic10)
            Backgroundb.Label = "亚克力10"
            Backgroundb.ToolTip = "当前背景效果为亚克力10"
            Await Task.Delay(2000)
            If Backgroundb.Label = "亚克力10" Then
                If My.Application.HideTextState = 0 Then
                    Backgroundb.Label = "背景"
                Else
                    Backgroundb.Label = ""
                End If
                Try
                    My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "Background", "Acrylic10", RegistryValueKind.String)
                Catch ex As Exception
                End Try
            End If
        ElseIf WindowHelper.GetSystemBackdropType(Me) = iNKORE.UI.WPF.Modern.Helpers.Styles.BackdropType.Acrylic10 Then
            WindowHelper.SetSystemBackdropType(Me, iNKORE.UI.WPF.Modern.Helpers.Styles.BackdropType.Acrylic11)
            Backgroundb.Label = "亚克力11"
            Backgroundb.ToolTip = "当前背景效果为亚克力11"
            Await Task.Delay(2000)
            If Backgroundb.Label = "亚克力11" Then
                If My.Application.HideTextState = 0 Then
                    Backgroundb.Label = "背景"
                Else
                    Backgroundb.Label = ""
                End If
                Try
                    My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "Background", "Acrylic11", RegistryValueKind.String)
                Catch ex As Exception
                End Try
            End If
        ElseIf WindowHelper.GetSystemBackdropType(Me) = iNKORE.UI.WPF.Modern.Helpers.Styles.BackdropType.Acrylic11 Then
            WindowHelper.SetSystemBackdropType(Me, iNKORE.UI.WPF.Modern.Helpers.Styles.BackdropType.None)
            Backgroundb.Label = "无"
            Backgroundb.ToolTip = "当前没有背景效果"
            Await Task.Delay(2000)
            If Backgroundb.Label = "无" Then
                If My.Application.HideTextState = 0 Then
                    Backgroundb.Label = "背景"
                Else
                    Backgroundb.Label = ""
                End If
                Try
                    My.Computer.Registry.SetValue("HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings", "Background", "None", RegistryValueKind.String)
                Catch ex As Exception
                End Try
            End If
        End If
    End Sub

    'Private Sub timelabel_MouseDown(sender As Object, e As MouseButtonEventArgs) Handles timelabel.MouseUp
    '    If CommandBar1.Visibility = Visibility.Hidden Then
    '        CommandBar1.Visibility = Visibility.Visible
    '    Else
    '        CommandBar1.Visibility = Visibility.Hidden
    '    End If
    'End Sub

    'Private Sub datelabel_MouseDown(sender As Object, e As MouseButtonEventArgs) Handles datelabel.MouseUp
    '    If CommandBar1.Visibility = Visibility.Hidden Then
    '        CommandBar1.Visibility = Visibility.Visible
    '    Else
    '        CommandBar1.Visibility = Visibility.Hidden
    '    End If
    'End Sub
End Class


