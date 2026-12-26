# YueDuq 阅读器

基于 **.NET 10 / WPF** 的本地电子书与漫画阅读工具：支持 EPUB / MOBI / PDF / CBZ 漫画压缩包，本地书库扫描、同步文件夹管理与阅读进度持久化。

## 解决方案结构

| 工程 | 说明 |
| --- | --- |
| `YueDuq.App` | WPF 桌面应用界面、视图模型、主题与页面 |
| `YueDuq.Core` | 核心模型与共享服务 |
| `YueDuq.Formats` | 书籍格式解析：EPUB、MOBI、PDF、CBZ 漫画归档、封面与图像渲染 |
| `YueDuq.Sources` | 书源：本地文件夹、书库扫描、同步文件夹 |
| `YueDuq.Data` | EF Core / SQLite 书库与阅读进度持久化 |
| `YueDuq.Server` | 本地后端服务 |
| `YueDuq.Tests` | 单元与集成测试 |

## 环境要求

- Windows 10 / 11（x64）
- .NET 10 SDK

## 构建与运行

```powershell
dotnet restore
dotnet build
dotnet run --project src/YueDuq.App
```

## 测试样例数据

`testdata/` 下的样例书籍为二进制，由 `tools/make-testdata.ps1` 生成，未纳入版本库。

## 许可

Copyright © 2026 Kou Shigehiro. 保留所有权利。
