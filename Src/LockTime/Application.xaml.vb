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
'*     LockTime - Application.xaml.vb                  *
'*                                                     *
'*     Copyright (c) CJH.                              *
'*                                                     *
'*     Application Code.                               *
'*                                                     *
'\*****************************************************/
Imports System.IO
Imports System.Net
Imports System.Windows.Threading
Imports iNKORE.UI.WPF.Modern
Imports iNKORE.UI.WPF.Modern.Controls
Imports Newtonsoft.Json.Linq

Class Application
    '启动模式：0=普通，1=屏保，2=配置，3=预览
    Public Shared ScreenSaverMode As Integer = 0
    Public Shared PreviewHandle As IntPtr = IntPtr.Zero

    '屏保命令行入口
    Private Sub Application_Startup(sender As Object, e As StartupEventArgs) Handles Me.Startup
        '先检测 portable 设置文件（若存在则全程使用文件，不读取注册表）
        SettingsStore.EnsureInitialized()
        '在创建窗口前应用主题，避免窗口构建完成后再次重载整套主题资源
        Try
            Dim themeValue As String = CStr(SettingsStore.GetValue("Theme", "Light")).ToLowerInvariant()
            If themeValue = "dark" Then
                ThemeManager.Current.ApplicationTheme = ApplicationTheme.Dark
            Else
                ThemeManager.Current.ApplicationTheme = ApplicationTheme.Light
            End If
        Catch ex As Exception
        End Try

        Dim args() As String = Environment.GetCommandLineArgs()
        Dim mode As Integer = 0
        Dim preview As IntPtr = IntPtr.Zero

        For i As Integer = 1 To args.Length - 1
            Dim a As String = args(i).ToLowerInvariant()
            If a = "/s" Then
                mode = 1
            ElseIf a = "/c" OrElse a.StartsWith("/c:") Then
                mode = 2
            ElseIf a = "/p" OrElse a.StartsWith("/p:") Then
                mode = 3
                Dim handleText As String = ""
                If a.StartsWith("/p:") Then
                    handleText = a.Substring(3)
                ElseIf i + 1 < args.Length Then
                    handleText = args(i + 1)
                End If
                Dim handleValue As Long
                If Long.TryParse(handleText, handleValue) Then preview = New IntPtr(handleValue)
            End If
        Next

        ScreenSaverMode = mode
        PreviewHandle = preview

        Select Case mode
            Case 1
                Dim saver As New LockTimeWindow()
                saver.ScreenSaverMode = True
                '先离屏隐藏，等全屏布局和动态时间位置准备好后再显示，避免白屏和瞬移
                saver.WindowStyle = WindowStyle.None
                saver.WindowState = WindowState.Normal
                saver.ResizeMode = ResizeMode.NoResize
                saver.ShowInTaskbar = False
                saver.Topmost = True
                saver.WindowStartupLocation = WindowStartupLocation.Manual
                saver.Opacity = 0
                saver.Left = -10000
                saver.Top = -10000
                saver.Width = 320
                saver.Height = 240
                saver.Show()
            Case 2
                '先加载一次设置，再打开独立设置窗口
                Dim loader As New LockTimeWindow()
                loader.LoadOnly = True
                loader.Opacity = 0
                loader.ShowInTaskbar = False
                loader.WindowStyle = WindowStyle.ToolWindow
                loader.Width = 1
                loader.Height = 1
                loader.Left = -10000
                loader.Top = -10000
                loader.Show()
                Dim settings As New LockTimeSettingWindow(False)
                settings.ShowDialog()
                loader.Close()
            Case 3
                Dim previewWindow As New LockTimePreviewWindow()
                previewWindow.PreviewHandle = preview
                previewWindow.Show()
            Case Else
                Dim main As New LockTimeWindow()
                main.Show()
        End Select
    End Sub

    ''' <summary>
    ''' 全局变量
    ''' </summary>
    Public Const AppBuildNumber As Integer = 5
    '更新设置判断状态
    Public SettingsState As Integer
    '隐藏工具栏文字
    Public HideTextState As Integer
    '时间字体
    Public TimeFontName As String
    Public TimeFontSize As Integer
    '日期字体
    Public DateFontName As String
    Public DateFontSize As Integer
    '显示格式
    Public DateFormat As String
    Public TimeFormat As String
    '颜色
    Public DateColor As System.Drawing.Color
    Public TimeColor As System.Drawing.Color
    '顶置
    Public AppTopMost As Integer
    '退出时是否弹出确认对话框
    Public ExitConfirm As Integer
    '动态时间显示
    Public MotionStyle As Integer      '0=关闭 1=跑马灯 2=左右摆动
    Public MotionDirection As Integer  '0=向左 1=向右（仅跑马灯）
    Public MotionSpeed As Double       '像素/秒
    Public MotionMargin As Double      '左右摆动时距屏幕边缘的反弹边距（像素）
    Public MotionFps As Integer        '动态刷新率限制：0=无限制，否则 30/60/90/120
    Public ExitClick As Integer        '关闭退出确认时，是否点击空白处直接退出
    Public OledBlack As Integer        '深色模式使用纯黑背景（OLED）
    Public TimePosition As Integer     '时间位置：0=居中 1=靠左 2=靠右 3=顶部 4=底部
    Public ToolbarShift As Integer     '工具栏跟随时钟位置移位'
    Public ShowFps As Integer          '显示实际帧率（调试）
    Public ClockFlip As Integer        '时钟翻页动画
    '更新提示内容
    Public UpdateSetting As Integer
    Public UpdateOK As Integer
    Public UpdateTitle As String
    Public UpdateVer As String
    Public UpdateMsg As String
    Public UpdateUrl As String
    'Public Runa As Integer = 0
    ' 应用程序级事件(例如 Startup、Exit 和 DispatcherUnhandledException)
    ' 可以在此文件中进行处理。

    '获取内容函数
    Public Function GetSource(ByVal url As String) As String
        Try
            'Need .Net Framework 4.5 +
            '解决无法建立安全的TLS/SSL连接问题
            ServicePointManager.Expect100Continue = True
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 Or SecurityProtocolType.Tls11 Or SecurityProtocolType.Tls
            ServicePointManager.ServerCertificateValidationCallback = Function(sender, certificate, chain, errors) True
            'ServicePointManager.SecurityProtocol = CType(192, SecurityProtocolType) Or CType(768, SecurityProtocolType) Or CType(3072, SecurityProtocolType)

            Dim httpReq As System.Net.HttpWebRequest 'HttpWebRequest 类对 WebRequest 中定义的属性和方法提供支持'，也对使用户能够直接与使用 HTTP 的服务器交互的附加属性和方法提供支持。
            Dim httpResp As System.Net.HttpWebResponse ' HttpWebResponse 类用于生成发送 HTTP 请求和接收 HTTP 响'应的 HTTP 独立客户端应用程序。
            Dim httpURL As New System.Uri(url)
            httpReq = CType(WebRequest.Create(httpURL), HttpWebRequest)
            httpReq.Timeout = 5000
            httpReq.Method = "GET"
            httpResp = CType(httpReq.GetResponse(), HttpWebResponse)
            'Dim reader As StreamReader = New StreamReader(httpResp.GetResponseStream, System.Text.Encoding.GetEncoding("GB2312")) '如是中文，要设置编码格式为“GB2312”。
            Dim reader As StreamReader = New StreamReader(httpResp.GetResponseStream, System.Text.Encoding.UTF8)
            Dim respHTML As String = reader.ReadToEnd() 'respHTML就是网页源代码
            Return respHTML
            httpResp.Close()
        Catch e As Exception
            'MessageBox.Show(e.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error)
            'Return e.Message
            Return Nothing
        End Try
    End Function
End Class
