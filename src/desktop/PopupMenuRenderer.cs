using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal static class MenuCaption {
        const TextFormatFlags LabelFlags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping;
        internal const TextFormatFlags PaintFlags = LabelFlags | TextFormatFlags.EndEllipsis;

        // Legacy script menus prefix a tick, while the capture-size menu appends it.
        // Keep the command text, Tag and event handlers intact for their owners.
        internal static string Text(ToolStripItem item) {
            string text = (item.Text ?? "").Trim();
            if (text.StartsWith("✓ ", StringComparison.Ordinal)) return text.Substring(2).TrimStart();
            if (text.EndsWith("  ✓", StringComparison.Ordinal)) return text.Substring(0, text.Length - 3).TrimEnd();
            return text;
        }
        internal static bool Checked(ToolStripItem item) {
            var command = item as ToolStripMenuItem;
            string text = item.Text ?? "";
            return (command != null && command.Checked) || text.StartsWith("✓ ", StringComparison.Ordinal)
                || text.EndsWith("  ✓", StringComparison.Ordinal);
        }
        internal static bool Exit(ToolStripItem item) { return (item.Tag as string) == "exit"; }
        internal static Color Ink(Palette colors, ToolStripItem item) {
            if (!Exit(item)) return colors.Text;
            return colors.Surface.GetBrightness() < .4f ? Color.FromArgb(255, 135, 137) : Color.FromArgb(192, 43, 61);
        }
        internal static Size Measure(ToolStripItem item) {
            return TextRenderer.MeasureText(Text(item), item.Font, Size.Empty, LabelFlags);
        }
        internal static bool Submenu(ToolStripItem item) {
            var command = item as ToolStripMenuItem;
            return command != null && command.HasDropDownItems;
        }
        internal static int SideSpace(RoundedTrayMenu menu, ToolStripItem item) {
            return UI.Px(menu, 44) + UI.Px(menu, Submenu(item) ? 42 : 22) + menu.Gutter;
        }
        internal static Rectangle TextBounds(RoundedTrayMenu menu, ToolStripItem item) {
            return new Rectangle(UI.Px(menu, 44), 0, Math.Max(0, item.Width - SideSpace(menu, item)), item.Height);
        }

        // Glyphs are presentation only. Unknown actions retain the same aligned text column.
        internal static string Glyph(ToolStripItem item, string caption) {
            if (Checked(item)) return Icons.Check;
            if (Exit(item)) return "\uE7E8"; // Power
            switch (caption) {
                case "打开工具箱": case "打开工具箱主窗": return Icons.Home;
                case "隐藏到托盘": case "隐藏悬浮控件": return "\uE921";
                case "打开剧本对照悬浮窗": case "关闭剧本对照悬浮窗": return "\uE8F1";
                case "全集台词预览": case "打开全集台词预览": case "关闭全集台词预览": return "\uE8BD";
                case "剧本预览": case "打开剧本预览": case "关闭剧本预览": return "\uE8A5";
                case "开启悬浮窗鼠标穿透": case "取消悬浮窗穿透": return "\uE962";
                case "窗口管理": case "打开窗口管理": return Icons.Screen;
                case "启用窗口管理": case "禁用窗口管理": return Icons.Settings;
                case "隐藏受管置顶窗口": return "\uED1A";
                case "恢复此前隐藏的窗口": return "\uE7B3";
                case "取消全部受管置顶": return "\uE77A";
                case "查看日志": case "任务记录": return "\uE9D5";
                case "停止录屏并保存": case "结束录制并保存": return Icons.Stop;
                case "暂停录制": case "暂停识别": return Icons.Pause;
                case "继续录制": case "恢复识别": return Icons.Play;
                case "展开悬浮面板": return "\uE740";
                case "收起为悬浮球": return "\uE73F";
                case "选择运行库": case "显示设置": return Icons.Settings;
                case "剧本与匹配": return Icons.Folder;
                case "专注模式": return "\uE740";
                case "中英对照": return "\uE8C1";
                case "显示识别原文": return "\uE890";
                case "音乐／音效目录": case "设置剧本扫描目录…": return Icons.Folder;
                case "移到本屏并允许远控显示": return Icons.Screen;
                case "轨道管理": return "\uE9E9";
                case "音轨角色": return Icons.Mic;
                case "分集时长": return "\uE823";
                case "当前帧接片尾": return Icons.Video;
                case "无余帧转场": return Icons.Cut;
                case "核对本集": case "核对本集字幕": case "时间线质检": case "一键核对本集 · 字幕文字": return "\uE9D9";
                case "查找媒体池素材": return Icons.Search;
                case "字幕来源": return "\uE7F0";
                case "OCR 识别模型": return Icons.Settings;
                case "台词字号": return "\uE8E9";
                case "悬浮窗透明度": return "\uE790";
                case "导入 / 更换剧本…": return Icons.Folder;
                case "框选字幕区域…": return "\uE722";
                case "从本行继续匹配（设为当前锚点）": return "\uE718";
                case "重置大小与位置": return Icons.Refresh;
                case "关闭悬浮窗": return Icons.Clear;
            }
            if (caption.StartsWith("鼠标穿透", StringComparison.Ordinal)) return "\uE962";
            if (caption.StartsWith("复制", StringComparison.Ordinal)) return "\uE8C8";
            if (caption.StartsWith("悬浮控件大小", StringComparison.Ordinal)) return "\uE740";
            if (caption.StartsWith("集数筛选", StringComparison.Ordinal)) return "\uE71C";
            if (caption.StartsWith("自动匹配", StringComparison.Ordinal)) return Icons.Search;
            return "";
        }
    }

    internal sealed class RoundedTrayRenderer : ToolStripProfessionalRenderer {
        readonly RoundedTrayMenu menu;
        Palette Colors { get { return menu.Colors; } }
        int Px(int logical) { return UI.Px(menu, logical); }

        internal RoundedTrayRenderer(RoundedTrayMenu owner) {
            menu = owner;
            RoundedEdges = false;
        }
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) {
            e.Graphics.Clear(Colors.Surface);
        }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) {
            DrawBorder(menu, e.Graphics);
        }
        internal static void DrawBorder(RoundedTrayMenu menu, Graphics graphics) {
            var bounds = new Rectangle(0, 0, menu.Width - 1, menu.Height - 1);
            if (bounds.Width < 3 || bounds.Height < 3) return;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = RoundedTrayMenu.Shape(bounds, UI.Px(menu, 12)))
            using (var edge = new Pen(menu.Colors.Line, Math.Max(1, UI.ScaleFor(menu) * .8f)))
                graphics.DrawPath(edge, path);
        }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e) {
            var item = e.Item;
            if (!item.Enabled || (!item.Selected && !item.Pressed)) return;
            var bounds = new Rectangle(Px(6), Px(1), item.Width - Px(12) - menu.Gutter, item.Height - Px(2));
            if (bounds.Width < 3 || bounds.Height < 3) return;
            Color fill = MenuCaption.Exit(item) ?
                ModernUI.ColorLerp(Colors.Surface, item.ForeColor, .12f) : Colors.Selection;
            if (item.Pressed) fill = ModernUI.ColorLerp(fill, item.ForeColor, .055f);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = RoundedTrayMenu.Shape(bounds, Px(7)))
            using (var brush = new SolidBrush(fill)) e.Graphics.FillPath(brush, path);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) {
            var item = e.Item;
            string caption = MenuCaption.Text(item);
            bool active = item.Selected || item.Pressed || MenuCaption.Checked(item);
            Color text = item.Enabled ? item.ForeColor : ModernUI.ColorLerp(Colors.Muted, Colors.Surface, .17f);
            Color symbol = !item.Enabled || MenuCaption.Exit(item) ? text :
                active ? Colors.AccentText : Colors.SecondaryText;
            string glyph = MenuCaption.Glyph(item, caption);
            if (glyph.Length != 0) {
                var icon = new Rectangle(Px(14), 0, Px(22), item.Height);
                TextRenderer.DrawText(e.Graphics, glyph, menu.IconFont, icon, symbol,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }
            var label = MenuCaption.TextBounds(menu, item);
            if (label.Width > 0)
                TextRenderer.DrawText(e.Graphics, caption, item.Font, label, text, MenuCaption.PaintFlags);
        }
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) {
            bool left = e.Direction == ArrowDirection.Left;
            int x = e.Item.Width - menu.Gutter - Px(23), y = e.Item.Height / 2;
            int dx = left ? -Px(2) : Px(2), dy = Px(4);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(e.Item.Enabled ? Colors.SecondaryText : Colors.Muted, 1.45f * UI.ScaleFor(menu))) {
                pen.LineJoin = LineJoin.Round;
                pen.StartCap = pen.EndCap = LineCap.Round;
                e.Graphics.DrawLines(pen, new[] {new Point(x - dx, y - dy), new Point(x + dx, y), new Point(x - dx, y + dy)});
            }
        }
        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e) {
            using (var pen = new Pen(Colors.Line))
                e.Graphics.DrawLine(pen, Px(13), e.Item.Height / 2, e.Item.Width - menu.Gutter - Px(13), e.Item.Height / 2);
        }
    }
}
