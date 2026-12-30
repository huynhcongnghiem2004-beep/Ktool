using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using TextBox = System.Windows.Controls.TextBox;
using ComboBox = System.Windows.Controls.ComboBox;
using Binding = System.Windows.Data.Binding;

namespace SDK_HD.Dim
{
    [Transaction(TransactionMode.Manual)]
    public sealed class ArchitectureSetCommand : IExternalCommand
    {
        internal const string Title = "Tạo bộ hồ sơ kiến trúc";

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            Document doc = data.Application.ActiveUIDocument?.Document;
            if (doc == null || doc.IsFamilyDocument) return Result.Cancelled;

            var titleBlocks = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_TitleBlocks)
                .WhereElementIsElementType().OfType<FamilySymbol>()
                .OrderBy(t => t.FamilyName).ThenBy(t => t.Name).ToList();
            var levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>()
                .OrderBy(l => l.Elevation).ThenBy(l => l.Name).ToList();
            if (titleBlocks.Count == 0 || levels.Count == 0)
            {
                TaskDialog.Show(Title, "Project cần có ít nhất một Level và một loại khung tên.");
                return Result.Cancelled;
            }

            var types = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().ToList();
            var templates = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
                .Where(v => v.IsTemplate).OrderBy(v => v.Name).ToList();
            var viewNames = new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(View))
                .Cast<View>().Select(v => v.Name), StringComparer.OrdinalIgnoreCase);
            var sheetNumbers = new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(ViewSheet))
                .Cast<ViewSheet>().Select(s => s.SheetNumber), StringComparer.OrdinalIgnoreCase);

            ArchitectureSetPreview approved = null;
            var setup = new MultiLevelPresetWindow(levels, types, templates, owner =>
            {
                var preview = new ArchitectureSetPreview(owner.SelectedLevels, owner.SelectedPackages,
                    titleBlocks, viewNames, sheetNumbers) { Owner = owner };
                if (preview.ShowDialog() != true) return false;
                approved = preview;
                return true;
            });
            new WindowInteropHelper(setup).Owner = data.Application.MainWindowHandle;
            if (setup.ShowDialog() != true) return Result.Cancelled;

            ArchitectureSheetRow current = null;
            var batch = new ArchitectureBatch(doc, approved);
            using (var transaction = new Transaction(doc, "KTool - " + Title))
            {
                try
                {
                    if (transaction.Start() != TransactionStatus.Started)
                        throw new InvalidOperationException("Không thể bắt đầu giao dịch Revit.");
                    // Create all sheets first so the sheet list has its final size before placement.
                    foreach (var row in approved.Rows)
                    {
                        current = row;
                        row.Sheet = ViewSheet.Create(doc, approved.TitleBlock.Id);
                        row.Sheet.SheetNumber = row.Number;
                        row.Sheet.Name = row.SheetName;
                        row.View = batch.Create(row);
                    }
                    doc.Regenerate();
                    foreach (var row in approved.Rows)
                    {
                        current = row;
                        batch.Annotate(row);
                        batch.Place(row);
                    }
                    current = null;
                    if (transaction.Commit() != TransactionStatus.Committed)
                        throw new InvalidOperationException("Revit không lưu được bộ hồ sơ.");
                }
                catch (Exception ex)
                {
                    if (transaction.GetStatus() == TransactionStatus.Started) transaction.RollBack();
                    message = (current == null ? "" : current.Number + " — " + current.ViewName + ": ") + ex.Message;
                    return Result.Failed;
                }
            }

            TaskDialog.Show(Title, $"Đã tạo {approved.Rows.Count} view, {approved.Rows.Count} sheet và đặt mỗi view lên sheet tương ứng. Có thể Undo cả lượt." + batch.Summary);
            return Result.Succeeded;
        }
    }

    internal sealed class ArchitectureSheetRow
    {
        internal Level Level { get; }
        internal PresetPackage Package { get; }
        internal ViewSheet Sheet;
        internal View View;
        public string LevelName => Level?.Name ?? "Toàn dự án";
        public string ViewName { get; }
        public string Number { get; }
        public string SheetName => Level == null ? Package.Label : Package.Label + " - " + LevelName;
        public string TitleBlockName { get; }

        internal ArchitectureSheetRow(Level level, PresetPackage package, string viewName, string number, string titleBlockName)
        {
            Level = level;
            Package = package;
            ViewName = viewName;
            Number = number;
            TitleBlockName = titleBlockName;
        }
    }

    internal sealed class ArchitectureSetPreview : Window
    {
        private sealed class TitleBlockChoice
        {
            internal FamilySymbol Symbol { get; }
            public string Label => Symbol.FamilyName + " : " + Symbol.Name;

            internal TitleBlockChoice(FamilySymbol symbol) { Symbol = symbol; }
        }

        internal List<ArchitectureSheetRow> Rows { get; private set; }
        internal FamilySymbol TitleBlock { get; private set; }
        internal double PaperMargin { get; private set; }
        internal bool DimensionGrids, TagRooms, TagDoors, FitScale;
        internal double RightReserve { get; private set; }

        internal ArchitectureSetPreview(List<Level> levels, List<PresetPackage> packages,
            List<FamilySymbol> titleBlocks, HashSet<string> viewNames, HashSet<string> sheetNumbers)
        {
            KToolTheme.Apply(this);
            Title = ArchitectureSetCommand.Title + " — Xem trước";
            Width = 1060;
            Height = 590;
            MinWidth = 750;
            MinHeight = 380;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            var root = new DockPanel { Margin = new Thickness(16) };
            var options = new WrapPanel();
            var block = new ComboBox
            {
                Width = 260,
                ItemsSource = titleBlocks.Select(t => new TitleBlockChoice(t)).ToList(),
                DisplayMemberPath = nameof(TitleBlockChoice.Label),
                SelectedIndex = 0
            };
            var prefix = new TextBox { Width = 82, Text = "A." };
            var start = new TextBox { Width = 68, Text = "1" };
            var margin = new TextBox { Width = 68, Text = "15" };
            var reserve = new TextBox { Width = 68, Text = "60" };
            AddOption(options, "Khung tên", block);
            AddOption(options, "Tiền tố sheet", prefix);
            AddOption(options, "Số bắt đầu", start);
            AddOption(options, "Lề (mm)", margin);
            AddOption(options, "Chừa bên phải (mm)", reserve);
            DockPanel.SetDock(options, Dock.Top);
            root.Children.Add(options);

            var extras = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(extras, Dock.Top);
            root.Children.Add(extras);
            CheckBox Option(string title, bool available = true)
            {
                var c = new CheckBox { Content = title, IsEnabled = available, Margin = new Thickness(0, 4, 18, 6) };
                extras.Children.Add(c);
                return c;
            }
            bool arch = packages.Any(p => p.Key == "ARCH");
            var dims = Option("Dim trục 2 phía (MB kiến trúc + kích thước)", arch || packages.Any(p => p.Key == "DIM"));
            dims.IsChecked = dims.IsEnabled;
            var rooms = Option("Tag phòng (MB kiến trúc)", arch);
            var doors = Option("Tag cửa (MB kiến trúc)", arch);
            var elevations = Option("4 mặt đứng", packages.Any(p => p.Family == ViewFamily.FloorPlan));
            var sections = Option("2 mặt cắt giữa nhà");
            var doorList = Option("Thống kê cửa đi toàn dự án");
            var index = Option("Danh mục sheet toàn dự án");
            var fit = Option("Tự đổi tỷ lệ nếu không vừa giấy");
            var selectAll = new Button { Content = "Chọn tất cả mục bổ sung", Padding = new Thickness(8, 3, 8, 3) };
            extras.Children.Add(selectAll);
            var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            var create = new Button { Content = "Tạo và đặt view", MinWidth = 125, Padding = new Thickness(12, 6, 12, 6), IsDefault = true };
            var back = new Button { Content = "Quay lại", MinWidth = 85, Margin = new Thickness(0, 0, 8, 0), IsCancel = true };
            DockPanel.SetDock(create, Dock.Right);
            DockPanel.SetDock(back, Dock.Right);
            footer.Children.Add(create);
            footer.Children.Add(back);
            var status = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            footer.Children.Add(status);
            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(footer);

            var grid = new DataGrid { IsReadOnly = true, AutoGenerateColumns = false, CanUserAddRows = false };
            AddColumn(grid, "Tầng", nameof(ArchitectureSheetRow.LevelName), 110);
            AddColumn(grid, "Tên view", nameof(ArchitectureSheetRow.ViewName), 270);
            AddColumn(grid, "Số sheet", nameof(ArchitectureSheetRow.Number), 85);
            AddColumn(grid, "Tên sheet", nameof(ArchitectureSheetRow.SheetName), 240);
            AddColumn(grid, "Khung tên", nameof(ArchitectureSheetRow.TitleBlockName), 180);
            root.Children.Add(grid);
            Content = root;

            void Refresh()
            {
                var choice = (TitleBlockChoice)block.SelectedItem;
                create.IsEnabled = false;
                grid.ItemsSource = null;
                if (!int.TryParse(start.Text, out int first) || first < 1 ||
                    !FitCropSettings.TryParseLength(margin.Text, out double mm) || !(mm >= 0 && mm <= 10000) ||
                    !FitCropSettings.TryParseLength(reserve.Text, out double right) || !(right >= 0 && right <= 10000))
                {
                    status.Text = "Nhập số bắt đầu dương; lề và vùng chừa từ 0 đến 10000 mm.";
                    return;
                }

                var names = new HashSet<string>(viewNames, viewNames.Comparer);
                var rows = new List<ArchitectureSheetRow>();
                foreach (var level in levels)
                foreach (var package in packages)
                {
                    string requested = package.NamePattern.Replace("{LEVEL}", level.Name).Replace("{LEVEL_NO}", level.Name);
                    string name = MultiLevelPresetCommand.UniqueName(names, requested);
                    names.Add(name);
                    string number = prefix.Text.Trim() + ((long)first + rows.Count).ToString("D3", CultureInfo.InvariantCulture);
                    rows.Add(new ArchitectureSheetRow(level, package, name, number, choice.Label));
                }

                DimensionGrids = dims.IsChecked == true;
                TagRooms = rooms.IsChecked == true;
                TagDoors = doors.IsChecked == true;
                FitScale = fit.IsChecked == true;
                void AddExtra(string key, string title)
                {
                    var package = new PresetPackage { Key = key, Label = title, Scale = packages[0].Scale };
                    string name = MultiLevelPresetCommand.UniqueName(names, title);
                    names.Add(name);
                    string number = prefix.Text.Trim() + ((long)first + rows.Count).ToString("D3", CultureInfo.InvariantCulture);
                    rows.Add(new ArchitectureSheetRow(null, package, name, number, choice.Label));
                }
                if (elevations.IsChecked == true)
                    for (int i = 1; i <= 4; i++) AddExtra("E" + i, "MẶT ĐỨNG " + i);
                if (sections.IsChecked == true)
                {
                    AddExtra("SX", "MẶT CẮT A-A");
                    AddExtra("SY", "MẶT CẮT B-B");
                }
                if (doorList.IsChecked == true) AddExtra("DOORS", "THỐNG KÊ CỬA ĐI");
                if (index.IsChecked == true) AddExtra("INDEX", "DANH MỤC BẢN VẼ");
                grid.ItemsSource = rows;
                var duplicate = rows.FirstOrDefault(row => sheetNumbers.Contains(row.Number));
                if (duplicate != null)
                {
                    status.Text = "Số sheet " + duplicate.Number + " đã có. Đổi tiền tố hoặc số bắt đầu.";
                    return;
                }

                Rows = rows;
                TitleBlock = choice.Symbol;
                PaperMargin = UnitUtils.ConvertToInternalUnits(mm, UnitTypeId.Millimeters);
                RightReserve = UnitUtils.ConvertToInternalUnits(right, UnitTypeId.Millimeters);
                status.Text = $"{rows.Count} view trên {rows.Count} sheet mới · mỗi sheet một view";
                create.IsEnabled = true;
            }

            foreach (var option in extras.Children.OfType<CheckBox>()) option.Click += (s, e) => Refresh();
            selectAll.Click += (s, e) =>
            {
                foreach (var option in extras.Children.OfType<CheckBox>().Where(c => c.IsEnabled && c != fit))
                    option.IsChecked = true;
                Refresh();
            };
            block.SelectionChanged += (s, e) => Refresh();
            foreach (var input in new[] { prefix, start, margin, reserve }) input.TextChanged += (s, e) => Refresh();
            create.Click += (s, e) => { DialogResult = true; };
            Refresh();
        }

        private static void AddOption(WrapPanel panel, string label, System.Windows.Controls.Control control)
        {
            var field = new StackPanel { Margin = new Thickness(0, 0, 12, 12) };
            field.Children.Add(new Label { Content = label, Target = control, Padding = new Thickness(0, 0, 0, 4) });
            field.Children.Add(control);
            panel.Children.Add(field);
        }

        private static void AddColumn(DataGrid grid, string label, string property, double width)
        {
            grid.Columns.Add(new DataGridTextColumn { Header = label, Binding = new Binding(property), Width = width });
        }
    }
}
