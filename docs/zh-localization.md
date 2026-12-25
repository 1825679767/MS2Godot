# 韩服 2525 简体中文包

Windows 本地构建默认从独立的私有仓库读取汉化包。日常编译无需运行翻译工具。请保留这两个同级目录。

```text
MS2Godot/
  game/Directory.Build.targets
MS2Localization/
  manifest.sha256
  KR/
    cn/
    gameoptionlocale.xml
    Xml.m2h.sha256
  install.local          # 可选，仅本机使用
```

## 日常编译

编译和发布都会按清单核对 144 张中文表、语言配置和韩服资源头的校验值。缺文件或 SHA-256 不一致时构建会报错。构建输出中，`Localization/KR` 与 `Ms2.Formats.dll` 位于同一目录。

如需同时更新已经安装的客户端，在私有仓库根目录创建 UTF-8 文本文件 `install.local`。只填一行客户端根目录的绝对路径，不加引号，目录下应有 `MS2Godot.exe` 和 `Data`。

本机 Windows 正式构建（`Release` 或 `ExportRelease`，默认平台或 `win-x64`）会先核对安装目录中的 `Data/Xml.m2h`，然后把中文包同步到 `data_MS2Godot_windows_x86_64/Localization/KR`。同步仅写入清单中的文件，不更新程序、游戏原始数据或语音。运行中的客户端需要重启才能重新加载。

| MSBuild 参数 | 用途 |
| --- | --- |
| `-p:MS2LocalizationRoot=D:\Private\MS2Localization` | 指定私有仓库根目录 |
| `-p:MS2DeployLocalization=false` | 保留输出中的汉化包，跳过同步到本机安装目录 |
| `-p:MS2Localization=false` | 跳过独立中文包，适用于无私有资源的构建 |

GitHub Actions 和移动端默认跳过中文包。公开发布时请使用干净的输出目录，避免混入之前的本地资源。

## 合并上游或换电脑

1. 保留本分支的 `game/Directory.Build.targets`、`PackSet` 中文表加载逻辑和界面汉化。合并后如有相关冲突，检查这些逻辑仍然生效。
2. 换电脑时还原同级的私有仓库。如果使用 Git bundle，在两个仓库的父目录运行 `git clone <备份文件路径> MS2Localization`。按需重建本机专用的 `install.local`。
3. 在客户端仓库根目录运行 `dotnet msbuild game/MS2Godot.csproj -t:CheckMS2Localization -p:MS2Localization=true` 检查包，再按原流程编译。检查发布目录中是否存在 `Localization/KR/cn/ms2godot.xml`。

中文包版本更新和离线重建方法见私有仓库的 README。更换韩服资源版本后需要重新核对文本和参数，不能只替换资源头校验值。
