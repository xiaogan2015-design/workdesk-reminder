# 待办笔记 · WorkDesk

待办笔记是 Windows 本地应用，用来管理事项和截止提醒、安排今日重点、记录工作总结。数据保存在本机；关闭主窗口后，应用仍可在系统托盘运行并提醒。

## 下载与版本

[查看历史版本](https://github.com/xiaogan2015-design/workdesk-reminder/tags) · [查看版本记录](https://github.com/xiaogan2015-design/workdesk-reminder/blob/master/CHANGELOG.md)

当前版本为 **v2.0.11**，本页截图使用隔离样例数据拍摄。[下载单文件 EXE](https://raw.githubusercontent.com/xiaogan2015-design/workdesk-reminder/master/release/WorkDesk-v2.0.11.exe)（388,096 字节），SHA-256：`3c59c86a2c4dc276ac1dcc0d14799f3d973e7abc92252656e1e6b91103925d74`。

支持安装了 .NET Framework 4.8 或 4.8.1 的 Windows 10／11。更新前，建议先导出完整备份，并从托盘退出旧版，再运行新版 EXE。

快速按两次 Ctrl 可唤起待办笔记，窗口在前台时再按两次会收回托盘。同时按下左 Ctrl 和左 Alt 一次，松开即可直达备忘录。在「设置 → 全局快捷键」可分别更换两个快捷键。

## 工作台与子事项

事项可记录图文详情、截止时间和提前提醒。在工作台可以搜索、筛选、分组、复制或导出清单，也能查看今日到期、已逾期和今日完成的事项。标题、子事项进度和分组标签在同一行；右侧显示状态和时间。点击事项行可编辑，点击「×」会先要求确认删除。

![工作台：父子事项展开、折叠及同一行的进度和分组标签](docs/images/readme-workbench.png)

**创建和折叠。** 点击普通待办事项右侧「＋」创建子事项；子事项只缩进一层，不会再出现「＋」。有子事项的父项最左侧可展开或折叠。子事项继承父项分组，也可以分别设置截止时间和提醒。

**拖动排序和调整父子关系。** 在「全部待办」和「今日到期」中，拖到行的上沿或下沿可排序，父事项会带着子事项一起移动。拖到普通事项行的中间可设为子事项，拖到普通事项行的上沿或下沿可将子事项移出。两种筛选共用保存的手动顺序。

![新建子事项：显示所属父事项](docs/images/readme-subtask-editor.png)

**完成父项。** 子事项全部完成后，父项才可标记完成；如果还有未完成子事项，会提示剩余数量。子事项可先单独完成。父项仍待办时，已完成的子事项会在「已完成」列表中单独显示，并在标题旁标明父项。

![父项仍有未完成子事项时的提示](docs/images/readme-subtask-guard.png)

![已完成列表：完整父子事项及先完成的单独子事项](docs/images/readme-subtask-completed.png)

删除父项时，现有子事项会保留为普通事项；删除任何事项都需要再次确认。父子关系也会随完整备份、换机包及新版事项导出保留。

事项可以选已有分组，也能在编辑时创建新分组。工作台可在平铺和按分组之间切换；设置里可以管理分组。不再需要的事项可归档，之后仍可搜索和查看。

## 备忘录

从侧栏打开「备忘录」，光标会落在正文中，输入后自动保存。点「＋ 新建」可以另写一条，标题选填。右侧历史按更新时间排列，点行尾的「×」确认删除。

正文可以直接用 Ctrl+V 粘贴截图，也可以点「插入图片」选择文件。右键图片可以复制或移除，改动会自动保存。

「设置 → 导入与导出」支持带图备忘录的 Markdown 和 ZIP，图片沿用内嵌编码或独立文件设置。数据目录迁移、自动备份、完整备份和换机包都会带上已保存的备忘录及其图片。

![备忘录：正文插入图片和右侧历史记录](docs/images/readme-memo.png)

## 工作规划与总结

「工作规划」可选今日重点，并用四象限安排事项。今日重点默认最多 3 项，可在设置中改为 1–20 项；调低上限前须先移出多余的已选事项。重点和四象限的事项行把标题、子事项进度、分组、状态和时间排在同一行。新建或编辑事项时也能直接设置今日重点和象限。

![工作规划：今日重点与四象限事项单行显示](docs/images/readme-planning.png)

![设置：今日重点最多数量，默认 3 项](docs/images/readme-focus-settings.png)

「工作总结」支持日报、周报、月报和固定天数的自定义周期，至少保留一种。日报空白时可自动填入当天完成的事项，也可点「填入今日完成」手动填入；同日完成的父项和子项会放在一起，子项缩进显示。正文可编辑文字格式、任务清单和图片，也能切换到 Markdown 编辑状态；已保存的总结可从日历和历史列表查看。

![日报：同日完成的父子事项按层级填入](docs/images/readme-summary.png)

总结可复制 Markdown，或导出为 Markdown、HTML、ZIP。事项和总结也能从 Markdown／ZIP 导入；带图内容可使用内嵌图片或随文件打包。

## 外观与数据

「设置 → 界面外观」提供七套配色、五种布局；还可调整字体、字号、工作台与工作规划的事项详情预览，以及双击清单空白处新建事项的开关。

![界面外观与导入导出设置](docs/images/readme-settings.png)

**另外四种配色与布局实拍**

**中性雾灰 × 顶栏工作台**

![中性雾灰配色与顶栏工作台布局](docs/images/appearance-examples/current-neutral-gray-top.png)

**青绿 × 原始默认**

![青绿配色与原始默认布局](docs/images/appearance-examples/current-teal-original.png)

**暖米白 × 线框清单**

![暖米白配色与线框清单布局](docs/images/appearance-examples/current-warm-ivory-lines.png)

**柔雾蓝灰 × 紧凑表格**

![柔雾蓝灰配色与紧凑表格布局](docs/images/appearance-examples/current-soft-mist-compact.png)

默认数据目录是 `%LOCALAPPDATA%\WorkDesk`，可在「设置 → 本地数据与备份」查看或迁移。自动备份可设为每周、每月或自定义间隔；也可以随时导出完整 JSON。

换电脑时，在旧电脑导出换机 ZIP，将 ZIP 和新版 EXE 带到新电脑，再从同一设置页恢复。换机包包含设置、事项、归档、备忘录、总结和图片。恢复前会确认，当前数据会保留备份。

![本地数据、自动备份与换机数据包](docs/images/readme-transfer.png)

## 从源码构建

在 Windows PowerShell 中运行：

```powershell
.\build.ps1
.\test.ps1
```

构建产物是 `dist/WorkDesk.exe`。需要了解原始方案，可查看仓库中的[需求](https://github.com/xiaogan2015-design/workdesk-reminder/blob/master/docs/requirements.md)和[架构设计](https://github.com/xiaogan2015-design/workdesk-reminder/blob/master/docs/design.md)。

本页截图均使用隔离样例数据，不含用户实际事项。
