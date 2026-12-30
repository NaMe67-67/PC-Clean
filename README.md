# PCClean BETA · Windows 电脑清理工具

[![Windows](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4)](#系统要求)
[![.NET Framework](https://img.shields.io/badge/.NET%20Framework-4.8-512BD4)](#技术实现)
[![License](https://img.shields.io/badge/License-MIT-green)](LICENSE)

Windows 磁盘清理工具，用 C# WinForms 写成，单文件、免安装。扫描后会列出每项占用，确认后再清理；回收站单独处理，清空时能看到进度。

> 关键词：电脑清理 / C盘清理 / 垃圾清理 / Windows 清理工具 / 磁盘清理 / 免费开源

![界面预览](docs/preview.png)

## 功能

- 可清理临时文件、Windows 更新缓存、浏览器和显卡着色器缓存、缩略图、系统日志、错误报告等；系统目录和蓝屏转储需要管理员权限。
- 显卡缓存、浏览器配置按本机实际情况列出，没有对应目录或配置的项目不会显示。
- 回收站不参与自动清理，清空时需要二次确认，并显示进度。
- 支持管理员模式重启、深浅色主题和自定义强调色。
- 兼容 Windows 10（1809 及以上）和 Windows 11，64 位。不同系统版本的界面样式和可用接口可能有差别，个别显示效果在旧版本上会不一样。

## 下载安装

1. 打开 [Releases](../../releases) 页面，下载最新版本的 `PCClean.BETA.exe`
2. 双击运行即可，**免安装、无需 .NET 运行时额外安装**（Win10 1809+ / Win11 自带 .NET Framework 4.8）
3. 需要清理系统级项目时，点界面上的「管理员模式重启」

> 建议只从本仓库 Releases 下载，第三方转载的 exe 不保证安全。

## 使用说明

| 按钮 | 作用 |
| --- | --- |
| 重新扫描 | 只读扫描，不删除任何文件 |
| 开始清理 | 直接按当前扫描结果清理（回收站除外） |
| 管理员模式重启 | 以管理员权限重新启动，可清理系统级项目 |
| 打开回收站 | 打开系统回收站 |
| 清空回收站 | 需在应用内二次确认，删除后不可恢复 |

清理不会触碰个人文档、桌面文件、已安装程序本体。

## 系统要求

- Windows 10（1809 及以上）或 Windows 11，64 位
- 支持离线使用，不需要联网；也不需要额外安装 .NET 运行环境（Win10 1809+ / Win11 自带 .NET Framework 4.8）。
- 建议屏幕缩放 100%～150%

## 技术实现

- C# / WinForms，单文件编译，零第三方依赖
- `csc.exe` 直接编译，产物约 130 KB
- 自绘窗口：ULW 分层窗口 + GDI 文本绘制，深/浅主题共用同一套字体渲染
- 系统版本通过 `RtlGetVersion` 判断，不同版本的系统接口按实际支持情况调用。
- 回收站清空进度取 `SHQueryRecycleBin` 的剩余字节与项目数双指标推进

## 从源码编译

```powershell
# 需要 .NET Framework 4.x 自带的 csc.exe
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" `
  /target:winexe /out:PCClean.BETA.exe /win32icon:app.ico `
  /win32manifest:app.manifest /optimize+ /platform:anycpu `
  /reference:System.dll,System.Drawing.dll,System.Windows.Forms.dll `
  PCClean.cs
```

> 提示：请把工程放在纯英文路径下编译，中文路径可能触发 `CS1567 生成 Win32 资源时出错`。

## 目录结构

```
PCClean.cs         主程序源码（UI + 扫描 + 清理逻辑）
app.manifest       应用清单（管理员权限声明等）
app.ico            应用图标
pc-clean.png       图标源图
docs/preview.png   界面预览
.github/workflows  自动构建
```

## 参与贡献

欢迎提 Issue 反馈问题或建议功能。提交代码前请保证：能通过上面的命令编译、不引入第三方依赖、不改动清理目标的删除策略。

## 免责声明

本工具会删除系统临时文件、缓存和日志，这些内容通常可安全删除，但**任何清理操作都存在风险**。请在使用前自行确认重要数据已备份，作者不对因使用本工具造成的数据丢失负责。回收站清空不可恢复。

## 许可证

[MIT](LICENSE)

## 致谢

界面和代码在开发过程中使用了豆包 2.2 Turbo、DeepSeek V4.1 Flash 辅助生成和调试。
