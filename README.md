<img src="Ripple/Assets/Ripple.png" width="112" alt="Ripple">

# Ripple

Windows 11 屏幕顶部的一枚玻璃胶囊。平时显示时间，有事时轻轻荡开。

![来消息时荡开涟漪](docs/images/v0.9.0/message.webp)

![展开后的胶囊](docs/images/v0.10.0/open.png)

当前版本 **0.10.0** · [版本记录与效果图](CHANGELOG.md) · [下一版计划](#下一版计划)

## 功能

- **正在播放**：封面、歌名、切歌、拖动进度，多个播放器时可以选择控制哪一个；边缘流光取自专辑封面
- **文件暂存**：把文件拖到胶囊上先放着，换个窗口再拖出来；只记住位置，不动原文件
- **音量**：拖动、滚轮、静音
- **消息**：显示 Windows 通知，点击打开对应软件；验证码一键复制。微信、QQ 等不使用 Windows 通知的软件只能提示“有新消息”
- **设备**：连接、断开和低电量提示
- **隐私提示灯**：麦克风或摄像头使用中亮点
- 全屏时自动隐藏，所有功能都能在设置里单独开关

所有数据只在本机处理，不上传。设置保存在 `%APPDATA%\Ripple\settings.json`。

## 下一版计划

我们计划在胶囊里加入一个组件中心，叫 **Ripple Hub**。点开它，就能预览桌面组件，挑出常用的几张卡片，拖动调整顺序。

喜欢的卡片还可以固定到桌面，收起 Hub 后依然可用。比如写邮件时，把**文件暂存**固定在桌面一角。你可以先把附件拖到胶囊上，写好邮件后再从桌面卡片里一次拖出。两处共用同一份暂存列表。

首批桌面组件计划支持**文件暂存**和**正在播放**。倒计时、便签和设备电量也在考虑中。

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

### 发布新版本

1. 修改 `Ripple/Ripple.csproj` 里的 `Version`，以及本页的当前版本。
2. 在 [CHANGELOG.md](CHANGELOG.md) 把“未发布”的内容归入新版本，效果图放进 `docs/images/v<版本>/`。
3. 运行 `.\pack.ps1`，没有写版本记录时会停下来提醒。
4. 提交后打标签并上传：`git tag -a v<版本> -m "Ripple <版本>"`，`git push origin main --follow-tags`。
