# 快贴 KuaiTie

Windows 剪贴板历史 + 快速粘贴小工具。复制过的内容自动保存，一键调出、搜索、快速粘贴。

## 功能

- 📋 自动记录剪贴板历史
- 🔍 历史内快速搜索
- ⚡ 全局快捷键唤出（默认 F1），双击即粘贴
- 🖥️ 后台常驻系统托盘，开机自启

## 编译

依赖 .NET Framework 4.x（Windows 自带），无需安装任何东西：

```powershell
powershell -ExecutionPolicy Bypass -File compile.ps1
```

## 使用

运行 `KuaiTie.exe`，程序驻留托盘。按快捷键唤出历史面板，双击条目即粘贴到当前光标位置。

## 说明

- 单文件绿色程序，数据保存在 `data/` 目录（已被 .gitignore 排除，不上传）
- 图标：深蓝渐变 + 剪贴板 + 金色闪电（`app.ico`，可用 `gen` 脚本思路重新生成）
