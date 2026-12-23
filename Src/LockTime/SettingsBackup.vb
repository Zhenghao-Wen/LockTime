Imports System.IO
Imports System.Text
Imports Newtonsoft.Json.Linq

''' <summary>
''' LockTime 设置的 JSON 导入/导出（portable 文件模式下也写回 portable 文件）。
''' </summary>
Public Module SettingsBackup
    Public Const SettingsRegistryPath As String = SettingsStore.SettingsRegistryPath
    Public Const BackupFormatVersion As Integer = SettingsStore.BackupFormatVersion

    '导出全部持久化设置
    Public Sub ExportSettings(filePath As String)
        SettingsStore.WriteJsonAtomic(filePath, SettingsStore.CreateBackupObject())
    End Sub

    '导入并覆盖同名设置；portable 模式绕开注册表
    Public Sub ImportSettings(filePath As String)
        Dim text As String = File.ReadAllText(filePath, Encoding.UTF8)
        Dim root As JObject = JObject.Parse(text)
        SettingsStore.ApplyBackupRoot(root)
    End Sub
End Module
