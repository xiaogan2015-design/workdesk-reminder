# 待办笔记 · WorkDesk

Windows 本地待办应用：管理事项与截止提醒，规划今日重点和四象限，记录工作总结。数据保存在本机。

## 下载

[前往 CodeHub 下载与查看历史版本](https://codehub-g.huawei.com/g00618307/workdesk-reminder/files/releases) · [版本记录](https://codehub-g.huawei.com/g00618307/workdesk-reminder/files?ref=main&filePath=CHANGELOG.md&isFile=true)

适用于安装了 .NET Framework 4.8 或 4.8.1 的 Windows 10／11。更新前先从托盘退出旧版，再运行新 EXE。

当前源码版本为 **2.0.0 开发预览**，可按下方说明本地构建。升级前建议从旧版导出完整备份，再从托盘退出旧版。备份、换机包及新版事项导出可保留父子关系。

已发布的 v1.14.0 仓库文件为 **331,264 字节**，SHA-256：`50977a5a3fbd598f1ef83889092708a753014eb82703ffa6385d31521e9b5b61`。

## 界面预览

以下截图用 2.0.0 开发预览和隔离样例数据拍摄，主图采用「深蓝 × 卡片工作台」。

![工作台：季度复盘的子事项已展开，发布资料的子事项已折叠](docs/images/readme-workbench.png)

<details>
<summary>查看子事项创建、完成提示和已完成列表</summary>

![新建子事项窗口显示所属父事项](docs/design-previews/appearance/subtasks/wpf-create.png)

![父项完成前的提示：还有两项子事项未完成](docs/design-previews/appearance/subtasks/wpf-parent-completion.png)

![已完成的子事项单独显示，标题下方显示所属父事项](docs/design-previews/appearance/subtasks/wpf-completed-child.png)

</details>

![工作总结：日报自动填入今日完成的事项，父子同日完成时按层级显示](docs/images/readme-summary.png)

![当前设置：深蓝配色与卡片工作台布局](docs/images/readme-settings.png)

![当前设置：自动备份与换机数据打包](docs/images/readme-transfer.png)

可在设置中搭配七套配色和五种布局，下方还有其他组合的实际界面截图。

## 主要功能

- **事项与提醒**：记录标题、图文详情、截止时间和完成时间；按状态筛选、搜索和归档。关闭窗口后继续在托盘提醒。
- **子事项**：点待办事项右侧「＋」新建子事项，也可从编辑窗口创建。子事项缩进一层，可独立设置截止时间和提醒。用父项最左侧的按钮展开或折叠，进度和分组名称在标题下方同一行显示。勾选父项时，如果还有子项未完成，弹窗会提示剩余数量。父项仍待办时，已完成的子项在「已完成」里单独显示，并标注父项名称。
- **删除事项**：点工作台事项行右侧「×」，再次确认后删除。删除父项时，子项保留为普通事项。
- **事项分组**：新建或编辑事项时可搜索已有分组，也可输入名称并随事项一并创建。设置里可新增分组，设置和分组选择列表都可删除已有组。确认删除后，组内事项会转到「未分组」。工作台支持平铺、分组显示和折叠。
- **工作规划**：选最多三项今日重点，用四象限安排事项；新建或编辑事项时也能直接设置。
- **工作总结**：日报填入今日完成的事项时，会把同日完成的父子事项放在一起，子项缩进显示。日报和周报默认开启，可在设置中选择日报、周报、月报和固定天数的自定义总结，至少保留一种。实时状态可直接编辑格式、图片和任务清单，MD 编辑状态可修改 Markdown。支持历史日历和 Markdown／HTML／ZIP 导出。
- **导入导出**：事项和总结可从 Markdown 或 ZIP 导入；复制与导出清单会保留完整详情，图片可内嵌或随文件打包。
- **外观设置**：七套配色与五种布局可自由搭配；字体、字号、工作台事项详情预览，以及双击清单下方空白处新建事项的开关也可调整。

### 更多外观组合

以下同样使用当前源码与隔离样例数据。

**中性雾灰 × 顶栏工作台**

![中性雾灰配色与顶栏工作台布局](docs/images/appearance-examples/current-neutral-gray-top.png)

**青绿 × 原始默认**

![青绿配色与原始默认布局](docs/images/appearance-examples/current-teal-original.png)

**暖米白 × 线框清单**

![暖米白配色与线框清单布局](docs/images/appearance-examples/current-warm-ivory-lines.png)

**柔雾蓝灰 × 紧凑表格**

![柔雾蓝灰配色与紧凑表格布局](docs/images/appearance-examples/current-soft-mist-compact.png)

## 数据与换机

默认数据目录为 `%LOCALAPPDATA%\WorkDesk`，可在「设置 → 本地数据与备份」查看和迁移。自动备份按周、按月或自定义天数生成完整 JSON；也可随时手动导出。

换电脑时，在旧电脑点「导出换机包」，把 ZIP 和新版 EXE 带到新电脑，再点「从换机包恢复」。确认后会恢复设置、事项、归档、总结、图片及登录启动偏好，并把现有数据留作上一份备份。

旧的完整 JSON 备份仍可恢复：先从托盘退出应用并另存当前数据目录，再把 JSON 复制为数据目录中的 `state.json`，最后重新打开应用。

## 构建与自测

在 Windows PowerShell 中运行：

```powershell
.\build.ps1
.\test.ps1
```

构建产物为 `dist/WorkDesk.exe`。设计背景见 CodeHub 上的[需求](https://codehub-g.huawei.com/g00618307/workdesk-reminder/files?ref=main&filePath=docs%2Frequirements.md&isFile=true)和[架构设计](https://codehub-g.huawei.com/g00618307/workdesk-reminder/files?ref=main&filePath=docs%2Fdesign.md&isFile=true)。
