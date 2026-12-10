# Scrolling Lyrics

一个常驻桌面的滚动歌词工具。播放音乐时，歌词会跟随进度逐字高亮、平滑滚动，像卡拉 OK 一样悬浮在屏幕上方。

> 支持所有接入 **Windows SMTC（系统媒体控制）**的音乐软件，例如网易云音乐、QQ 音乐、Spotify 等（网易云音乐优先抓取）；歌词在网易云曲库中匹配获取

## 功能

- 逐字高亮 + 平滑滚动动画，Syllable 级进度（YRC 歌词优先）
- 双语歌词：自动匹配并显示翻译
- 显示行数 1 / 2 / 3 / 5 / 6 / 7 / 8 / 9 行可切换（歌曲开头与结尾自动排满，两端逐行推进不滚动）
- 歌词对齐方式：居中 / 左对齐 / 右对齐
- 向屏幕内吸入效果：近侧边缘不变，远侧各行向中线收拢并略收窄（仅左 / 右对齐可用，居中不启用）
- 俯视 3D 旋转效果（-60°～+60°，顺时针 / 逆时针）
- 字号、歌词框宽度实时调节，附框体轮廓预览
- 自定义字体、高亮色、基础色、描边色、背景色与透明度
- 歌词时间偏移微调（±0.5 秒）
- 鼠标穿透锁定模式（`Ctrl+Shift+L` 解锁），全屏游戏 / 视频不挡鼠标
- 托盘图标：隐藏 / 显示 / 锁定 / 退出
- 所有设置自动保存

## 运行要求

- Windows 10 2004（19041）及以上，或 Windows 11
- 任意接入 Windows SMTC 的音乐客户端（推荐网易云音乐，歌词匹配效果最好）
- 推荐使用 Release 中的安装包或免安装单文件版，无需安装 .NET

## 使用方法

1. 打开音乐客户端（如网易云音乐，需在设置中开启 SMTC）并播放歌曲
2. 启动 Scrolling Lyrics，歌词会自动出现
3. 鼠标悬停在歌词窗上显示控制栏（上一首 / 播放暂停 / 下一首 / 调整尺寸 / 锁定）
4. 点齿轮打开「调整尺寸」面板：字号、宽度、旋转、吸入强度，以及对齐方式切换
5. **对准歌词窗右键**可打开调节菜单：行数、对齐方式、3D 旋转、字体、颜色、同步偏移等
6. 托盘图标右键可隐藏或退出

## 从源码构建

需要 [.NET SDK 8](https://dotnet.microsoft.com/download/dotnet/8.0)：

```powershell
# 常规构建
dotnet build -c Release

# 免安装单文件版
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true

# 安装包（需要 Inno Setup 6）
iscc installer\ScrollingLyrics.iss
```

## 致谢

- 歌词搜索与解析：[Lyricify.Lyrics.Helper](https://github.com/WXRIW/Lyricify-Lyrics-Helper)（Apache-2.0）

## 免责声明

- 本项目仅供学习交流使用，歌词内容版权归原权利人所有
- 本项目不存储、不分发歌词数据，歌词通过第三方接口实时获取，可用性可能随时变化
- 使用本工具产生的相关责任由使用者自行承担

## License

[MIT](LICENSE)
