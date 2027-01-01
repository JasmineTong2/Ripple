<img src="Ripple/Assets/Ripple.png" width="112" alt="Ripple">

# Ripple

Windows 11 屏幕顶部的一枚玻璃胶囊。平时显示时间，有事时轻轻荡开。

- **正在播放**：封面、歌名、切歌、拖动进度，多个播放器时可以选择控制哪一个；边缘流光取自专辑封面
- **文件暂存**：把文件拖到胶囊上先放着，换个窗口再拖出来；只记住位置，不动原文件
- **音量**：拖动、滚轮、静音
- **消息**：显示 Windows 通知，点击打开对应软件；验证码一键复制。微信、QQ 等不使用 Windows 通知的软件只能提示“有新消息”
- **设备**：连接、断开和低电量提示
- **隐私提示灯**：麦克风或摄像头使用中亮点
- 全屏时自动隐藏，所有功能都能在设置里单独开关

所有数据只在本机处理，不上传。设置保存在 `%APPDATA%\Ripple\settings.json`。

## 开发

需要 Windows 11 和 .NET 10 SDK。

```powershell
dotnet build Ripple -c Release
```

修改图标后重新生成：

```powershell
dotnet run --project tools/IconMaker -- Ripple/Assets
```

生成安装包（自带运行环境，输出到 `releases\Ripple-Setup-<版本>.exe`）：

```powershell
.\pack.ps1
```
