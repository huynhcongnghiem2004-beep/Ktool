using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using WinForms = System.Windows.Forms;
using MediaColor = System.Windows.Media.Color;

namespace SDK_HD.Dim
{
    internal static class KToolTheme
    {
        private static readonly SolidColorBrush WindowBrush = Brush("#111820");
        private static readonly SolidColorBrush SurfaceBrush = Brush("#1B2531");
        private static readonly SolidColorBrush InputBrush = Brush("#151E28");
        private static readonly SolidColorBrush TextBrush = Brush("#E8EEF5");
        private static readonly SolidColorBrush MutedBrush = Brush("#9AAABD");
        private static readonly SolidColorBrush AccentBrush = Brush("#43C3B4");
        private static readonly SolidColorBrush BorderBrush = Brush("#344252");

        internal static void Apply(Window window)
        {
            if (window == null) return;

            AddResources(window.Resources);
            window.Background = WindowBrush;
            window.Foreground = TextBrush;
            window.Loaded += (sender, args) => ApplyWindowTree(window);
            window.ContentRendered += (sender, args) => ApplyWindowTree(window);
        }

        internal static void Apply(WinForms.Form form)
        {
            if (form == null) return;

            form.Shown += (sender, args) => ApplyFormTree(form);
        }

        private static void AddResources(ResourceDictionary resources)
        {
            resources["KToolWindowBackground"] = WindowBrush;
            resources["KToolSurfaceBrush"] = SurfaceBrush;
            resources["KToolInputBrush"] = InputBrush;
            resources["KToolTextBrush"] = TextBrush;
            resources["KToolMutedBrush"] = MutedBrush;
            resources["KToolAccentBrush"] = AccentBrush;
            resources["KToolBorderBrush"] = BorderBrush;
            resources[typeof(Button)] = ButtonStyle();
            resources[typeof(ComboBoxItem)] = SelectableItemStyle(typeof(ComboBoxItem));
            resources[typeof(ListBoxItem)] = SelectableItemStyle(typeof(ListBoxItem));
            resources[typeof(DataGridRow)] = DataGridRowStyle();
            resources[typeof(DataGridCell)] = DataGridCellStyle();
        }

        private static void ApplyWindowTree(Window window)
        {
            window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,
                new Action(() => ApplyVisual(window, new System.Collections.Generic.HashSet<DependencyObject>())));
        }

        private static void ApplyVisual(DependencyObject element, System.Collections.Generic.HashSet<DependencyObject> visited)
        {
            if (element == null || !visited.Add(element)) return;

            var control = element as Control;
            if (control != null) ApplyControl(control);

            var text = element as TextBlock;
            if (text != null) text.Foreground = TextBrushFor(text.Foreground);

            var border = element as Border;
            if (border != null)
            {
                if (border.Background != null && border.Name != "ColorSwatch")
                    border.Background = SurfaceBrush;
                if (border.BorderBrush != null) border.BorderBrush = BorderBrush;
            }

            var panel = element as Panel;
            if (panel != null && panel.Background != null)
                panel.Background = SurfaceBrush;

            var visual = element as Visual;
            if (visual == null && !(element is Visual3D)) return;

            int count = VisualTreeHelper.GetChildrenCount(element);
            for (int i = 0; i < count; i++)
                ApplyVisual(VisualTreeHelper.GetChild(element, i), visited);
        }

        private static void ApplyControl(Control control)
        {
            control.Foreground = TextBrush;

            var button = control as Button;
            if (button != null)
            {
                bool accent = IsAccent(button.Background);
                button.Background = accent ? AccentBrush : SurfaceBrush;
                button.Foreground = accent ? InputBrush : TextBrush;
                button.BorderBrush = accent ? AccentBrush : BorderBrush;
                button.BorderThickness = new Thickness(1);
                button.Padding = new Thickness(Math.Max(button.Padding.Left, 10), Math.Max(button.Padding.Top, 6),
                    Math.Max(button.Padding.Right, 10), Math.Max(button.Padding.Bottom, 6));
                button.Template = FlatButtonTemplate();
                return;
            }

            var textBox = control as TextBox;
            if (textBox != null)
            {
                textBox.Background = InputBrush;
                textBox.Foreground = TextBrush;
                textBox.BorderBrush = BorderBrush;
                textBox.CaretBrush = AccentBrush;
                return;
            }

            var combo = control as ComboBox;
            if (combo != null)
            {
                combo.Background = InputBrush;
                combo.Foreground = TextBrush;
                combo.BorderBrush = BorderBrush;
                return;
            }

            var list = control as ListBox;
            if (list != null)
            {
                list.Background = SurfaceBrush;
                list.Foreground = TextBrush;
                list.BorderBrush = BorderBrush;
                return;
            }

            var grid = control as DataGrid;
            if (grid != null)
            {
                grid.Background = SurfaceBrush;
                grid.Foreground = TextBrush;
                grid.RowBackground = SurfaceBrush;
                grid.AlternatingRowBackground = InputBrush;
                grid.GridLinesVisibility = DataGridGridLinesVisibility.Horizontal;
                grid.HorizontalGridLinesBrush = BorderBrush;
                grid.VerticalGridLinesBrush = BorderBrush;
                grid.BorderBrush = BorderBrush;
                grid.ColumnHeaderStyle = GridHeaderStyle();
                return;
            }

            if (control is TreeView || control is TabControl || control is TabItem
                || control is CheckBox || control is RadioButton || control is GroupBox
                || control is Label || control is ContentControl)
                control.Foreground = TextBrush;
        }

        private static Style ButtonStyle()
        {
            var style = new Style(typeof(Button));
            style.Setters.Add(new Setter(Control.BackgroundProperty, SurfaceBrush));
            style.Setters.Add(new Setter(Control.ForegroundProperty, TextBrush));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, BorderBrush));
            style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 6, 10, 6)));
            style.Setters.Add(new Setter(Control.TemplateProperty, FlatButtonTemplate()));
            return style;
        }

        private static ControlTemplate FlatButtonTemplate()
        {
            var root = new FrameworkElementFactory(typeof(Border));
            root.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background")
            {
                RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent
            });
            root.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush")
            {
                RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent
            });
            root.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness")
            {
                RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent
            });

            var content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            content.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            content.SetValue(ContentPresenter.RecognizesAccessKeyProperty, true);
            content.SetBinding(ContentPresenter.ContentProperty, new System.Windows.Data.Binding("Content")
            {
                RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent
            });
            content.SetBinding(ContentPresenter.ContentTemplateProperty, new System.Windows.Data.Binding("ContentTemplate")
            {
                RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent
            });
            root.AppendChild(content);

            var template = new ControlTemplate(typeof(Button)) { VisualTree = root };
            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Control.BackgroundProperty, Brush("#2B3A49")));
            template.Triggers.Add(hover);
            var pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            pressed.Setters.Add(new Setter(Control.BackgroundProperty, AccentBrush));
            pressed.Setters.Add(new Setter(Control.ForegroundProperty, InputBrush));
            template.Triggers.Add(pressed);
            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.48));
            template.Triggers.Add(disabled);
            return template;
        }

        private static Style GridHeaderStyle()
        {
            var style = new Style(typeof(DataGridColumnHeader));
            style.Setters.Add(new Setter(Control.BackgroundProperty, SurfaceBrush));
            style.Setters.Add(new Setter(Control.ForegroundProperty, TextBrush));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, BorderBrush));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8, 6, 8, 6)));
            style.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
            return style;
        }

        private static Style SelectableItemStyle(Type targetType)
        {
            var style = new Style(targetType);
            style.Setters.Add(new Setter(Control.BackgroundProperty, SurfaceBrush));
            style.Setters.Add(new Setter(Control.ForegroundProperty, TextBrush));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8, 5, 8, 5)));
            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Control.BackgroundProperty, Brush("#2B3A49")));
            style.Triggers.Add(hover);
            var selected = new Trigger { Property = Selector.IsSelectedProperty, Value = true };
            selected.Setters.Add(new Setter(Control.BackgroundProperty, AccentBrush));
            selected.Setters.Add(new Setter(Control.ForegroundProperty, InputBrush));
            style.Triggers.Add(selected);
            return style;
        }

        private static Style DataGridRowStyle()
        {
            var style = new Style(typeof(DataGridRow));
            style.Setters.Add(new Setter(Control.BackgroundProperty, SurfaceBrush));
            style.Setters.Add(new Setter(Control.ForegroundProperty, TextBrush));
            var selected = new Trigger { Property = DataGridRow.IsSelectedProperty, Value = true };
            selected.Setters.Add(new Setter(Control.BackgroundProperty, AccentBrush));
            selected.Setters.Add(new Setter(Control.ForegroundProperty, InputBrush));
            style.Triggers.Add(selected);
            return style;
        }

        private static Style DataGridCellStyle()
        {
            var style = new Style(typeof(DataGridCell));
            style.Setters.Add(new Setter(Control.BackgroundProperty, SurfaceBrush));
            style.Setters.Add(new Setter(Control.ForegroundProperty, TextBrush));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, BorderBrush));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(6, 4, 6, 4)));
            var selected = new Trigger { Property = DataGridCell.IsSelectedProperty, Value = true };
            selected.Setters.Add(new Setter(Control.BackgroundProperty, AccentBrush));
            selected.Setters.Add(new Setter(Control.ForegroundProperty, InputBrush));
            style.Triggers.Add(selected);
            return style;
        }

        private static Brush TextBrushFor(Brush brush)
        {
            if (MutedText(brush)) return MutedBrush;
            var solid = brush as SolidColorBrush;
            if (solid == null) return TextBrush;
            MediaColor color = solid.Color;
            int max = Math.Max(color.R, Math.Max(color.G, color.B));
            int min = Math.Min(color.R, Math.Min(color.G, color.B));
            return max - min > 65 && max > 80 ? AccentBrush : TextBrush;
        }

        private static bool MutedText(Brush brush)
        {
            var solid = brush as SolidColorBrush;
            if (solid == null) return false;
            MediaColor color = solid.Color;
            int max = Math.Max(color.R, Math.Max(color.G, color.B));
            int min = Math.Min(color.R, Math.Min(color.G, color.B));
            return max - min < 65 && max > 55 && max < 210;
        }

        private static bool IsAccent(Brush brush)
        {
            var solid = brush as SolidColorBrush;
            if (solid == null) return false;
            MediaColor color = solid.Color;
            int max = Math.Max(color.R, Math.Max(color.G, color.B));
            int min = Math.Min(color.R, Math.Min(color.G, color.B));
            return max - min > 50 && max > 80;
        }

        private static void ApplyFormTree(WinForms.Control parent)
        {
            parent.BackColor = System.Drawing.Color.FromArgb(17, 24, 32);
            parent.ForeColor = System.Drawing.Color.FromArgb(232, 238, 245);
            parent.Font = new System.Drawing.Font("Segoe UI", 9F);

            foreach (WinForms.Control child in parent.Controls)
            {
                child.ForeColor = System.Drawing.Color.FromArgb(232, 238, 245);
                child.BackColor = System.Drawing.Color.FromArgb(27, 37, 49);

                var button = child as WinForms.Button;
                if (button != null)
                {
                    bool primary = ReferenceEquals(parent.FindForm().AcceptButton, button);
                    button.UseVisualStyleBackColor = false;
                    button.FlatStyle = WinForms.FlatStyle.Flat;
                    button.FlatAppearance.BorderSize = 0;
                    button.BackColor = primary
                        ? System.Drawing.Color.FromArgb(67, 195, 180)
                        : System.Drawing.Color.FromArgb(38, 51, 65);
                    button.ForeColor = primary
                        ? System.Drawing.Color.FromArgb(21, 30, 40)
                        : System.Drawing.Color.FromArgb(232, 238, 245);
                    button.FlatAppearance.MouseOverBackColor = primary
                        ? System.Drawing.Color.FromArgb(87, 211, 195)
                        : System.Drawing.Color.FromArgb(49, 66, 83);
                    button.FlatAppearance.MouseDownBackColor = System.Drawing.Color.FromArgb(54, 158, 148);
                }
                else if (child is WinForms.TextBox || child is WinForms.ComboBox)
                {
                    child.BackColor = System.Drawing.Color.FromArgb(21, 30, 40);
                    var combo = child as WinForms.ComboBox;
                    if (combo != null) combo.FlatStyle = WinForms.FlatStyle.Flat;
                }
                else if (child is WinForms.Label || child is WinForms.CheckBox || child is WinForms.RadioButton)
                {
                    child.BackColor = parent.BackColor;
                }

                if (child.HasChildren) ApplyFormTree(child);
            }
        }

        private static SolidColorBrush Brush(string value)
        {
            var brush = new SolidColorBrush((MediaColor)ColorConverter.ConvertFromString(value));
            brush.Freeze();
            return brush;
        }
    }
}
