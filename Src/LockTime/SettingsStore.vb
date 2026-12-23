Imports System.Collections.Generic
Imports System.Globalization
Imports System.IO
Imports System.Text
Imports Microsoft.Win32
Imports Newtonsoft.Json
Imports Newtonsoft.Json.Linq

''' <summary>
''' 统一设置存储：应用目录存在 LockTime-settings.json 时使用 portable 文件，否则使用注册表。
''' </summary>
Public Module SettingsStore
    Public Const SettingsRegistryPath As String = "Software\CJH\LockTime\2.0\Settings"
    Public Const SettingsFullRegistryPath As String = "HKEY_CURRENT_USER\Software\CJH\LockTime\2.0\Settings"
    Public Const PortableFileName As String = "LockTime-settings.json"
    Public Const BackupFormatVersion As Integer = 1

    Private Class SettingEntry
        Public Kind As RegistryValueKind
        Public Value As Object
    End Class

    Private ReadOnly Sync As New Object()
    Private _initialized As Boolean = False
    Private _portable As Boolean = False
    Private _portablePath As String = ""
    Private _values As New Dictionary(Of String, SettingEntry)(StringComparer.OrdinalIgnoreCase)
    Private _comments As New List(Of String)

    Public ReadOnly Property IsPortable As Boolean
        Get
            EnsureInitialized()
            SyncLock Sync
                Return _portable
            End SyncLock
        End Get
    End Property

    Public ReadOnly Property PortablePath As String
        Get
            EnsureInitialized()
            SyncLock Sync
                Return _portablePath
            End SyncLock
        End Get
    End Property

    '应用启动时调用：检测 portable 文件并更新其中时间/版本信息
    Public Sub EnsureInitialized()
        If _initialized Then Exit Sub
        SyncLock Sync
            If _initialized Then Exit Sub
            _initialized = True
            Try
                _portablePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, PortableFileName)
                If Not File.Exists(_portablePath) Then
                    _portable = False
                    Exit Sub
                End If

                Dim entries As New Dictionary(Of String, SettingEntry)(StringComparer.OrdinalIgnoreCase)
                Dim comments As New List(Of String)
                If TryParseFile(_portablePath, entries, comments) Then
                    _values = entries
                    _comments = comments
                    _portable = True
                    '每次 portable 启动更新版本与时间元数据
                    Try
                        SavePortable()
                    Catch ex As Exception
                    End Try
                Else
                    '文件没有合法结构：从注册表读取当前设置并完整覆盖文件
                    _values = ReadRegistryValues()
                    _comments.Clear()
                    _portable = True
                    Try
                        SavePortable()
                    Catch ex As Exception
                        _portable = False
                        _values.Clear()
                    End Try
                End If
            Catch ex As Exception
                _portable = False
                _values.Clear()
                _comments.Clear()
            End Try
        End SyncLock
    End Sub

    Public Sub EnsureStore()
        EnsureInitialized()
        SyncLock Sync
            If _portable Then Exit Sub
        End SyncLock
        Try
            Using key As RegistryKey = Registry.CurrentUser.CreateSubKey(SettingsRegistryPath)
            End Using
        Catch ex As Exception
        End Try
    End Sub

    Public Function GetValue(name As String, defaultValue As Object) As Object
        Return GetValue(SettingsFullRegistryPath, name, defaultValue)
    End Function

    Public Function GetValue(registryPath As String, name As String, defaultValue As Object) As Object
        EnsureInitialized()
        SyncLock Sync
            If _portable Then
                Dim entry As SettingEntry = Nothing
                If _values.TryGetValue(name, entry) Then Return entry.Value
                Return defaultValue
            End If
        End SyncLock
        Return Registry.GetValue(SettingsFullRegistryPath, name, defaultValue)
    End Function

    Public Sub SetValue(registryPath As String, name As String, value As Object, kind As RegistryValueKind)
        EnsureInitialized()
        SyncLock Sync
            If _portable Then
                Dim entry As New SettingEntry()
                entry.Kind = kind
                entry.Value = value
                _values(name) = entry
                SavePortable()
                Exit Sub
            End If
        End SyncLock
        Registry.SetValue(SettingsFullRegistryPath, name, value, kind)
    End Sub

    Public Function CreateBackupObject() As JObject
        EnsureInitialized()
        SyncLock Sync
            Return BuildRoot(If(_portable, _values, ReadRegistryValues()), _portable AndAlso _comments.Count > 0)
        End SyncLock
    End Function

    '外部导入：覆盖同名设置；portable 模式写回同目录设置文件，否则写注册表
    Public Sub ApplyBackupRoot(root As JObject)
        EnsureInitialized()
        Dim entries As New Dictionary(Of String, SettingEntry)(StringComparer.OrdinalIgnoreCase)
        Dim comments As New List(Of String)
        If Not TryParseRoot(root, entries, comments) Then
            Throw New InvalidDataException("不是合法的 LockTime 设置文件。")
        End If
        SyncLock Sync
            If _portable Then
                For Each kv As KeyValuePair(Of String, SettingEntry) In entries
                    _values(kv.Key) = kv.Value
                Next
                _comments.Clear()
                _comments.AddRange(comments)
                SavePortable()
            Else
                Using key As RegistryKey = Registry.CurrentUser.CreateSubKey(SettingsRegistryPath)
                    If key Is Nothing Then Throw New InvalidOperationException("无法打开 LockTime 设置注册表项。")
                    For Each kv As KeyValuePair(Of String, SettingEntry) In entries
                        key.SetValue(kv.Key, kv.Value.Value, kv.Value.Kind)
                    Next
                End Using
            End If
        End SyncLock
    End Sub

    Public Sub WriteJsonAtomic(filePath As String, root As JObject)
        Dim tempPath As String = filePath & ".tmp"
        Try
            File.WriteAllText(tempPath, root.ToString(Formatting.Indented), New UTF8Encoding(False))
            If File.Exists(filePath) Then
                File.Replace(tempPath, filePath, Nothing)
            Else
                File.Move(tempPath, filePath)
            End If
        Finally
            If File.Exists(tempPath) Then
                Try
                    File.Delete(tempPath)
                Catch ex As Exception
                End Try
            End If
        End Try
    End Sub

    Private Sub SavePortable()
        If Not _portable OrElse String.IsNullOrEmpty(_portablePath) Then Exit Sub
        WriteJsonAtomic(_portablePath, BuildRoot(_values, _comments.Count > 0))
    End Sub

    Private Function BuildRoot(values As Dictionary(Of String, SettingEntry), includeComments As Boolean) As JObject
        Dim root As New JObject()
        root("app") = "LockTime"
        root("formatVersion") = BackupFormatVersion
        root("appVersion") = My.Application.Info.Version.ToString()
        root("exportedAt") = DateTime.Now.ToString("o", CultureInfo.InvariantCulture)
        Dim settings As New JObject()
        For Each kv As KeyValuePair(Of String, SettingEntry) In values
            Dim item As New JObject()
            item("type") = kv.Value.Kind.ToString()
            item("value") = ToJsonValue(kv.Value.Value, kv.Value.Kind)
            settings(kv.Key) = item
        Next
        root("settings") = settings
        If includeComments AndAlso _comments.Count > 0 Then
            Dim arr As New JArray()
            For Each c As String In _comments
                arr.Add(c)
            Next
            root("comments") = arr
        End If
        Return root
    End Function

    Private Function ReadRegistryValues() As Dictionary(Of String, SettingEntry)
        Dim result As New Dictionary(Of String, SettingEntry)(StringComparer.OrdinalIgnoreCase)
        Try
            Using key As RegistryKey = Registry.CurrentUser.OpenSubKey(SettingsRegistryPath)
                If key Is Nothing Then Return result
                For Each valueName As String In key.GetValueNames()
                    Dim entry As New SettingEntry()
                    entry.Kind = key.GetValueKind(valueName)
                    entry.Value = key.GetValue(valueName, Nothing, RegistryValueOptions.DoNotExpandEnvironmentNames)
                    result(valueName) = entry
                Next
            End Using
        Catch ex As Exception
        End Try
        Return result
    End Function

    Private Function TryParseFile(filePath As String, entries As Dictionary(Of String, SettingEntry), comments As List(Of String)) As Boolean
        Try
            Dim text As String = File.ReadAllText(filePath, Encoding.UTF8)
            Dim root As JObject = JObject.Parse(text)
            Return TryParseRoot(root, entries, comments)
        Catch ex As Exception
            Return False
        End Try
    End Function

    Private Function TryParseRoot(root As JObject, entries As Dictionary(Of String, SettingEntry), comments As List(Of String)) As Boolean
        If root Is Nothing Then Return False
        If String.Compare(Convert.ToString(root("app")), "LockTime", StringComparison.OrdinalIgnoreCase) <> 0 Then Return False
        Dim formatVersion As Integer = 0
        Integer.TryParse(Convert.ToString(root("formatVersion")), formatVersion)
        If formatVersion <> BackupFormatVersion Then Return False
        Dim settings As JObject = TryCast(root("settings"), JObject)
        If settings Is Nothing Then Return False

        Dim commentsToken As JArray = TryCast(root("comments"), JArray)
        If commentsToken IsNot Nothing Then
            For Each t As JToken In commentsToken
                comments.Add(t.ToString())
            Next
        End If

        Dim known As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase) From {"app", "formatVersion", "appVersion", "exportedAt", "settings", "comments"}
        For Each prop As JProperty In root.Properties()
            If Not known.Contains(prop.Name) Then
                comments.Add("// 无法识别的信息块 " & prop.Name & ":" & prop.Value.ToString(Formatting.None))
            End If
        Next

        For Each prop As JProperty In settings.Properties()
            Dim item As JObject = TryCast(prop.Value, JObject)
            If item Is Nothing Then
                comments.Add("// 无法识别的设置项 " & prop.Name)
                Continue For
            End If
            Dim kind As RegistryValueKind
            If Not [Enum].TryParse(Convert.ToString(item("type")), kind) OrElse kind = RegistryValueKind.Unknown Then
                comments.Add("// 无法识别的设置项 " & prop.Name & ":" & prop.Value.ToString(Formatting.None))
                Continue For
            End If
            Try
                Dim entry As New SettingEntry()
                entry.Kind = kind
                entry.Value = FromJsonValue(item("value"), kind)
                entries(prop.Name) = entry
            Catch ex As Exception
                comments.Add("// 无法识别的设置项 " & prop.Name & ":" & prop.Value.ToString(Formatting.None))
            End Try
        Next
        Return True
    End Function

    Private Function ToJsonValue(value As Object, kind As RegistryValueKind) As JToken
        Select Case kind
            Case RegistryValueKind.Binary
                If value Is Nothing Then Return New JValue("")
                Return New JValue(Convert.ToBase64String(CType(value, Byte())))
            Case RegistryValueKind.MultiString
                Dim array As New JArray()
                If value IsNot Nothing Then
                    For Each s As String In CType(value, String())
                        array.Add(s)
                    Next
                End If
                Return array
            Case RegistryValueKind.DWord, RegistryValueKind.QWord
                Return New JValue(Convert.ToInt64(value, CultureInfo.InvariantCulture))
            Case Else
                Return New JValue(If(value Is Nothing, "", Convert.ToString(value, CultureInfo.InvariantCulture)))
        End Select
    End Function

    Private Function FromJsonValue(value As JToken, kind As RegistryValueKind) As Object
        If value Is Nothing Then Return Nothing
        Select Case kind
            Case RegistryValueKind.Binary
                Dim s As String = value.ToString()
                If String.IsNullOrEmpty(s) Then Return New Byte() {}
                Return Convert.FromBase64String(s)
            Case RegistryValueKind.MultiString
                Dim array As JArray = TryCast(value, JArray)
                If array Is Nothing Then Return New String() {}
                Return array.Select(Function(item) item.ToString()).ToArray()
            Case RegistryValueKind.DWord
                Return CInt(Convert.ToInt64(value.ToString(), CultureInfo.InvariantCulture))
            Case RegistryValueKind.QWord
                Return Convert.ToInt64(value.ToString(), CultureInfo.InvariantCulture)
            Case Else
                Return value.ToString()
        End Select
    End Function
End Module
