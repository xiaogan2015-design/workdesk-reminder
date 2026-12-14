using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WorkDesk
{
    internal sealed class StatusTone
    {
        public static readonly StatusTone Pending = new StatusTone("待处理", "#305382", "#F5F8FD", "#E4EDF9");
        public static readonly StatusTone Upcoming = new StatusTone("即将到期", "#87430A", "#FFF8EE", "#FFEBD2");
        public static readonly StatusTone Overdue = new StatusTone("已逾期", "#A12449", "#FFF3F5", "#FCE1EA");
        public static readonly StatusTone Completed = new StatusTone("已完成", "#076149", "#EFFAF5", "#D9F1E7");
        public static readonly StatusTone Suspended = new StatusTone("已挂起", "#514960", "#F5F2F8", "#EBE5F1");
        public static readonly StatusTone Weekly = new StatusTone("周报提醒", "#59369D", "#F6F1FF", "#EDE3FD");

        public readonly string Label;
        public readonly Brush Text;
        public readonly Brush Badge;
        private readonly Brush surface;

        private StatusTone(string label, string text, string surface, string badge)
        {
            Label = label;
            Text = Ui.Color(text);
            Badge = Ui.Color(badge);
            this.surface = Ui.Color(surface);
        }

        public Border Card(Thickness padding)
        {
            return new Border {
                Background = surface,
                CornerRadius = new CornerRadius(10), Padding = padding
            };
        }
    }
}
