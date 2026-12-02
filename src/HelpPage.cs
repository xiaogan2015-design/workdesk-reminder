using System.Windows;
using System.Windows.Controls;

namespace WorkDesk
{
    internal sealed partial class MainWindow
    {
        private void OpenHelp()
        {
            if (page == DeskPage.Help || !CanLeaveSummary()) return;
            SetPage(DeskPage.Help, "帮助", BuildHelpPage());
        }

        private static UIElement BuildHelpPage()
        {
            var panel = new StackPanel();
            panel.Children.Add(Ui.Text("待办工作方法", "SectionTitle"));
            var intro = Ui.Text("把时间留给最有价值的工作，同时把要处理、要跟进的事项记下来。", "Hint");
            intro.Margin = new Thickness(0, 6, 0, 0);
            panel.Children.Add(intro);
            AddHelpSection(panel, "推荐处理流程", "把 GTD、两分钟法则、四象限、每日三件事和等待清单串成日常流程。", new[,] {
                { "收集", "把新收到的事项记入 Inbox。两分钟内能做完且不会打断重要工作的，可以直接处理。" },
                { "明确", "写出具体的下一步。按重要性和紧急程度筛选，选出今天最重要的三件事。" },
                { "执行与跟进", "为核心工作留出时间块。批量处理零碎事项，把等别人反馈的任务放进 Waiting 并约定跟进时间。" },
                { "回顾", "下班前检查完成项和阻塞项，写下当天的成果，并安排明天要推进的事。" }
            });
            AddHelpSection(panel, "十个待办处理技巧", null, new[,] {
                { "两分钟法则（2-Minute Rule）", "两分钟内能做完且不会打断重要工作，就可以直接做，如回复简单邮件或确认信息。" },
                { "四象限法则（艾森豪威尔矩阵）", "重要又紧急的先做，重要但不紧急的安排时间，紧急但不重要的酌情委派，两者皆非的考虑删减。" },
                { "GTD 工作法", "把待办从脑子移到清单，依次收集、明确、组织、回顾和执行。" },
                { "二八法则", "找出能带来大部分工作价值的少数关键事项，先给它们留出精力。" },
                { "时间块管理法（Time Blocking）", "给任务约定执行时段，例如上午 9 点至 11 点做核心开发，下午集中沟通。" },
                { "每日三件事（MIT）", "挑出今天最重要的三件事，先确保核心目标有进展。" },
                { "下一步行动法（Next Action）", "把笼统的任务写成可立即执行的动作。例如把「解决性能问题」拆成「采集性能日志，定位最耗时的函数」。" },
                { "批量处理法（Task Batching）", "把同类任务放到一起做，例如集中回复消息或做代码评审，减少切换。" },
                { "等待清单（Waiting For）", "记录依赖谁、预期何时完成，以及自己什么时候跟进。" },
                { "帕金森定律", "工作容易占满预留的时间。提前定一个合理的用时上限，到点检查是否该收尾、拆分或重新排期。" }
            });
            AddHelpSection(panel, "研发工作常用的六种清单状态", "Today 适合用来安排今天的工作，Doing 和 Waiting 用来记录进展。", new[,] {
                { "Inbox · 待整理", "新收到、尚未明确下一步的事项。" },
                { "Today · 今日计划", "今天计划完成或推进的事项。" },
                { "Next · 下一步", "后续计划执行的事项。" },
                { "Doing · 进行中", "正在执行的事项。" },
                { "Waiting · 等待中", "正在等待他人回复或外部条件的事项。" },
                { "Done · 已完成", "已经完成的事项。" }
            });
            AddHelpSection(panel, "每日回顾清单", null, new[,] {
                { "上班后", "清理 Inbox 并明确新增事项。确定今天最重要的三件事。" },
                { "工作中", "优先处理核心任务并控制并行数量。集中处理零碎事项，查看 Waiting 并跟进阻塞。" },
                { "下班前", "回顾当天成果，安排明天要推进的任务。" }
            });
            return Ui.Card(panel);
        }

        private static void AddHelpSection(StackPanel panel, string heading, string intro, string[,] entries)
        {
            var section = Ui.Text(heading, "SectionTitle");
            section.Margin = new Thickness(0, 22, 0, 0);
            section.TextWrapping = TextWrapping.Wrap;
            panel.Children.Add(section);
            if (intro != null)
            {
                var hint = Ui.Text(intro, "Hint");
                hint.Margin = new Thickness(0, 5, 0, 0);
                panel.Children.Add(hint);
            }
            for (int i = 0; i < entries.GetLength(0); i++)
            {
                var title = Ui.Text(entries[i, 0]);
                title.FontWeight = FontWeights.SemiBold;
                title.TextWrapping = TextWrapping.Wrap;
                title.Margin = new Thickness(0, 12, 0, 3);
                panel.Children.Add(title);
                panel.Children.Add(Ui.Text(entries[i, 1], "Hint"));
            }
        }
    }
}
