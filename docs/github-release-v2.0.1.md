# 待办笔记 WorkDesk v2.0.1

本版在 v2.0.0 的单层子事项基础上，完善了今日重点的数量设置和事项行布局，并修正设置页分组列表的对齐。

![工作规划：今日重点单行显示](https://raw.githubusercontent.com/xiaogan2015-design/workdesk-reminder/main/docs/images/readme-planning.png)

## 更新内容

- 在「设置 → 今日重点」可把每天最多选择的事项数设为 **1–20 项**，默认仍为 3。若今天已选数量超过新上限，保存时会提示先移出多余事项，不会自动删除已选重点。
- 工作规划中的今日重点事项把标题、子事项进度或所属父项、分组、状态和时间排在同一行；操作按钮垂直居中。窄窗口下长文字省略，悬停可查看完整内容。
- 设置页事项分组列表中的名称、事项数和删除按钮现在垂直居中。

![设置：今日重点数量](https://raw.githubusercontent.com/xiaogan2015-design/workdesk-reminder/main/docs/images/readme-focus-settings.png)

## 下载与升级

下载本 Release 附件中的 **`WorkDesk-v2.0.1.exe`** 运行。支持 Windows 10／11，需要 .NET Framework 4.8 或 4.8.1，无需安装程序。

从 v2.0.0 升级前，建议先导出完整备份，并从系统托盘退出旧版，再运行新 EXE。已有数据可直接读取；未设置今日重点上限的旧数据仍按默认 3 项处理。默认数据目录为 `%LOCALAPPDATA%\WorkDesk`。

文件大小：**346,624 字节**

SHA-256：`a531f0a214465f4db42f0361636ff45581157ff991adfbc65c2b336d1ddc054e`

更多操作和截图见 [README](https://github.com/xiaogan2015-design/workdesk-reminder/blob/main/README.md)，完整版本记录见 [CHANGELOG](https://github.com/xiaogan2015-design/workdesk-reminder/blob/main/CHANGELOG.md)。
