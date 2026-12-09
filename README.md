# Scrolling Lyrics

一个常驻桌面的滚动歌词工具。播放音乐时，歌词会跟随进度逐字高亮、平滑滚动，像卡拉 OK 一样悬浮在屏幕上方。

> **目前仅支持网易云音乐**（通过 Windows 系统媒体控制 SMTC 读取播放状态与歌曲进度，其他播放器暂未适配）

## 功能

- 逐字高亮 + 平滑滚动动画，Syllable 级进度（YRC 歌词优先）
- 双语歌词：自动匹配并显示翻译
- 显示行数 1 / 3 / 5 行可切换
- 字号、歌词框宽度实时调节，附框体轮廓预览
- 自定义字体、高亮色、基础色、描边色、背景色与透明度
- 歌词时间偏移微调（±0.5 秒）
- 鼠标穿透锁定模式（`Ctrl+Alt+L` 解锁），全屏游戏 / 视频不挡鼠标
- 托盘图标：隐藏 / 显示 / 锁定 / 退出
- 所有设置自动保存

## 运行要求

- Windows 10 2004（19041）及以上，或 Windows 11
- **网易云音乐客户端**（其他播放器暂不支持）
- 推荐使用 Release 中的安装包或免安装单文件版，无需安装 .NET

## 使用方法

1. 打开网易云音乐并播放任意歌曲
2. 启动 Scrolling Lyrics，歌词会自动出现
3. 鼠标悬停在歌词窗上显示控制栏（上一首 / 播放暂停 / 下一首 / 调整尺寸 / 锁定）
4. 右键菜单可调整行数、字体、颜色、同步偏移等
5. 托盘图标右键可隐藏或退出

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

## 截图

<!-- 建议补一张运行截图：保存为 docs/screenshot.png，然后取消下一行注释 -->
<!-- ![](docs/screenshot.png) -->

## 致谢

- 歌词搜索与解析：[Lyricify.Lyrics.Helper](https://github.com/WXRIW/Lyricify-Lyrics-Helper)（Apache-2.0）

## 免责声明

- 本项目仅供学习交流使用，歌词内容版权归原权利人所有
- 本项目不存储、不分发歌词数据，歌词通过第三方接口实时获取，可用性可能随时变化
- 使用本工具产生的相关责任由使用者自行承担

## License

[MIT](LICENSE)
