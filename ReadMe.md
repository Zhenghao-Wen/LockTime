<h1 align="center">
  <a href="https://github.com/Zhenghao-Wen/LockTime">LockTime - 时钟锁屏</a>
</h1>

## 📝关于本项目

一个具有深/浅色主题，云母/亚克力背景（需要系统支持），Fluent UI 2界面的时钟锁屏（屏保），支持 Windows 7 及以上版本系统，可以作为屏保使用，也可以自习时在教学白板上使用。

## 💡功能

本程序支持的功能有：

- [x] 显示时间
- [x] 支持改变时间的位置，避免因屏幕被遮挡而导致时间被遮挡问题（支持通过参数启动）
- [x] 支持跑马灯、左右摆动两种动态时间样式，可调速度、方向和反弹边距
- [x] 支持自定义显示格式
- [x] 支持自定义显示字体、大小、颜色
- [x] 支持窗口/全屏模式
- [x] 多种背景效果，深/浅色主题
- [x] OLED 深色模式可切换纯黑背景
- [x] 隐藏底部工具栏（单击时间文字隐藏或显示底部工具栏）
- [x] 可作为 Windows 屏保运行（生成 LockTime.scr）
- [x] 把主题和背景移动一份到设置里面

## 🗓️To Do

- [ ] 实现自定义显示时间粗体、斜体、下划线样式，实现时间多行时靠左、居中、靠右选择

## 📥下载

转到[发布页](https://github.com/Zhenghao-Wen/LockTime/releases)下载程序或源代码。

早期版本的程序和源代码也在下载页里。

> 注意：本仓库自行构建的发布包未进行代码签名，Windows 可能显示“未知发布者”或 SmartScreen 提示。

> 运行需要 .NET Framework 4.8（Windows 7 SP1 及以上可安装）。

> 图标字体下载地址：[Segoe Fluent Icon](https://aka.ms/SegoeFluentIcons)（Windows 11 系统已自带）

> 推荐搭配 [鸿蒙黑体（HarmonyOS Sans）](https://developer.huawei.com/consumer/cn/doc/doccenter-ux-design/font-0000001828772001)。

## 📦Portable 设置模式

将 `LockTime-settings.json` 放在与 `LockTime.exe` 相同的目录即可启用：

- 启动时优先读取该文件，不读取、也不清理注册表
- 每次启动会更新文件中的版本和更新时间
- 每次修改设置或手动导入设置都会写回同目录文件，不再使用注册表
- 文件缺少合法结构时，会从当前注册表读取并完整覆盖该文件
- 无法识别的信息块会移入 `comments` 后继续加载其余设置
- 删除该文件后恢复原来的注册表模式

## 🖥️作为 Windows 屏保

Release 构建会同时生成：

- `LockTime.exe`：普通应用
- `LockTime.scr`：屏保入口（同一程序）
- `LockTime.scr.config`：屏保配置（包含依赖探测路径）

支持 Windows 屏保参数：

- `/s`：全屏运行屏保，鼠标移动、点击或按键退出
- `/c`：打开设置
- `/p <HWND>`：嵌入 Windows 屏保设置中的预览窗口

直接双击 `LockTime.scr` 可在输出目录中预览。要出现在系统“屏幕保护程序”列表中，需要管理员权限：

1. 将 Release 目录中的依赖文件复制到 `C:\Windows\System32\LockTime\`。
2. 将 `LockTime.scr` 和 `LockTime.scr.config` 复制到 `C:\Windows\System32\`。
3. 在“屏幕保护程序设置”中选择 `LockTime`。

> 未签名 `.scr` 放入 System32 可能被安全软件/EDR 拦截，请先确认环境允许。

## 🖼️程序截图（可能已过时）

![主程序界面](Assets/MainUI.png)

## 📄License

本程序基于`GPL-3.0`协议授权。