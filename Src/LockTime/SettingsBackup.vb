Imports System.Globalization
Imports System.IO
Imports System.Text
Imports Microsoft.Win32
Imports Newtonsoft.Json
Imports Newtonsoft.Json.Linq

''' <summary>
''' LockTime 注册表设置的 JSON 导入/导出。
''' </summary>
Public Module SettingsBackup
    Public Const SettingsRegistryPath As String = "Software\CJH\LockTime\2.0\Settings"
    Public Const BackupFormatVersion As Integer = 1

    '导出全部持久化设置
    Public Sub ExportSettings(filePath As String)
        Dim root As New JObject()
        root("app") = "LockTime"
        root("formatVersion") = BackupFormatVersion
        root("appVersion") = My.Application.Info.Version.ToString()
        root("exportedAt") = DateTime.Now.ToString("o", CultureInfo.InvariantCulture)

        Dim settings As New JObject()
        Using key As RegistryKey = Registry.CurrentUser.OpenSubKey(SettingsRegistryPath)
            If key Is Nothing Then Throw New InvalidOperationException("找不到 LockTime 设置注册表项。")
            For Each valueName As String In key.GetValueNames()
                Dim kind As RegistryValueKind = key.GetValueKind(valueName)
                Dim value As Object = key.GetValue(valueName, Nothing, RegistryValueOptions.DoNotExpandEnvironmentNames)
                Dim item As New JObject()
                item("type") = kind.ToString()
                item("value") = ToJsonValue(value, kind)
                settings(valueName) = item
            Next
        End Using
        root("settings") = settings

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

    '导入并覆盖同名设置；不删除文件中不存在的旧值
    Public Sub ImportSettings(filePath As String)
        Dim text As String = File.ReadAllText(filePath, Encoding.UTF8)
        Dim root As JObject = JObject.Parse(text)
        If String.Compare(Convert.ToString(root("app")), "LockTime", StringComparison.OrdinalIgnoreCase) <> 0 Then
            Throw New InvalidDataException("不是 LockTime 设置文件。")
        End If
        Dim formatVersion As Integer = 0
        Integer.TryParse(Convert.ToString(root("formatVersion")), formatVersion)
        If formatVersion <> BackupFormatVersion Then
            Throw New InvalidDataException("不支持的设置文件版本：" & formatVersion.ToString())
        End If
        Dim settings As JObject = TryCast(root("settings"), JObject)
        If settings Is Nothing Then Throw New InvalidDataException("设置文件缺少 settings 节点。")

        Using key As RegistryKey = Registry.CurrentUser.CreateSubKey(SettingsRegistryPath)
            If key Is Nothing Then Throw New InvalidOperationException("无法打开 LockTime 设置注册表项。")
            For Each prop As JProperty In settings.Properties()
                Dim item As JObject = TryCast(prop.Value, JObject)
                If item Is Nothing Then Continue For
                Dim kind As RegistryValueKind
                If Not [Enum].TryParse(Convert.ToString(item("type")), kind) Then Continue For
                If kind = RegistryValueKind.Unknown Then Continue For
                key.SetValue(prop.Name, FromJsonValue(item("value"), kind), kind)
            Next
        End Using
    End Sub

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
