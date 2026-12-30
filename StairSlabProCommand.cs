using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using TextBox = System.Windows.Controls.TextBox;
using Panel = System.Windows.Controls.Panel;

namespace SDK_HD.Dim
{
    [Transaction(TransactionMode.Manual)]
    public class StairSlabProCommand : IExternalCommand
    {
        private const string AppId = "KTool.StairSlabPro.v2";
        private const double FtPerMm = 1.0 / 304.8;

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            UIDocument uidoc = data.Application.ActiveUIDocument;
            if (uidoc == null) { message = "Không có tài liệu Revit đang mở."; return Result.Failed; }
            Document doc = uidoc.Document;
            try
            {
                Stairs stairs = uidoc.Selection.GetElementIds()
                    .Select(id => doc.GetElement(id)).OfType<Stairs>().FirstOrDefault();
                if (stairs == null)
                {
                    Reference pick = uidoc.Selection.PickObject(ObjectType.Element,
                        new StairOnlyFilter(), "Chọn cầu thang Stair cần dựng bản bê tông");
                    stairs = doc.GetElement(pick.ElementId) as Stairs;
                }
                if (stairs == null) return Result.Cancelled;
                var settings = new StairSlabOptionsWindow();
                if (settings.ShowDialog() != true) return Result.Cancelled;

                var solids = new List<StairSolidItem>();
                var warnings = new List<string>();
                var alternatives = new List<string>();
                // Solids calculated outside transaction; they are not written to document until commit.
                ElementId materialId = FindConcreteMaterial(doc, settings.MaterialName);
                var parts = stairs.GetStairsRuns().ToList();
                if (settings.IncludeLanding) parts.AddRange(stairs.GetStairsLandings());
                foreach (var id in parts)
                {
                    var part = doc.GetElement(id);
                    try
                    {
                        double thickness = settings.ThicknessMm * FtPerMm;
                        double gap = settings.ClearanceMm * FtPerMm;
                        Solid slab;
                        if (settings.FromTreads)
                        {
                            try { slab = StairSlabFromTreads.Build(part, thickness, gap, materialId, settings.IncludeLanding); }
                            catch (InvalidOperationException ex) when (part is StairsRun)
                            {
                                if (!StairSlabNativeSoffit.TryBuild(part, thickness, gap, materialId,
                                    out slab, out string fallbackReason))
                                    throw new InvalidOperationException(ex.Message + " Đáy thực: " + fallbackReason);
                                alternatives.Add($"Vế {id.Value}: {ex.Message}");
                            }
                        }
                        else if (!StairSlabNativeSoffit.TryBuild(part, thickness, gap, materialId, out slab, out string reason))
                            throw new InvalidOperationException(reason);
                        solids.Add(new StairSolidItem((part is StairsRun ? "RUN|" : "LANDING|") + part.UniqueId, slab));
                    }
                    catch (Exception ex) { warnings.Add($"ID {id.Value}: {ex.Message}"); }
                }
                if (solids.Count == 0 || warnings.Count > 0)
                {
                    TaskDialog.Show("KTool StairSlabPro", "Chưa ghi thay đổi để tránh tạo thiếu bản thang.\n" + string.Join("\n", warnings));
                    return Result.Cancelled;
                }

                if (alternatives.Count > 0)
                {
                    var confirm = new TaskDialog("KTool - Bản thang BTCT")
                    {
                        MainInstruction = "Dùng đáy thực của Stair cho các vế sau?",
                        MainContent = string.Join("\n", alternatives) +
                            $"\n\nChỉ các vế này sẽ tạo lớp bên dưới đáy hiện có, dày đứng {settings.ThicknessMm} mm, cách đáy {settings.ClearanceMm} mm. " +
                            "Các phần khác vẫn dựng từ mặt bậc. Kiểm tra cao độ tại chỗ nối. Chọn No để hủy toàn bộ.",
                        CommonButtons = TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No,
                        DefaultButton = TaskDialogResult.No
                    };
                    if (confirm.Show() != TaskDialogResult.Yes) return Result.Cancelled;
                }

                if (settings.FromTreads && settings.IncludeLanding && alternatives.Count == 0)
                    StairSlabJoints.Connect(solids, settings.ThicknessMm * FtPerMm, stairs.ActualRiserHeight, materialId);

                if (settings.Preview && !ConfirmSlabs(doc, stairs, solids, settings, materialId))
                    return Result.Cancelled;

                if (settings.CreateFamily)
                {
                    if (string.IsNullOrWhiteSpace(settings.TemplatePath) ||
                        !System.IO.File.Exists(settings.TemplatePath))
                    {
                        TaskDialog.Show("KTool", "Chọn template Generic Model .rft có thật trên máy.");
                        return Result.Cancelled;
                    }
                    StairSlabFamilyWriter.CreateOrUpdate(data.Application.Application, doc,
                        stairs, solids, settings.TemplatePath, settings.MaterialName);
                }
                else
                {
                    using (Transaction tx = new Transaction(doc, "KTool - Tạo/cập nhật bản thang BTCT"))
                    {
                        tx.Start();
                        UpdateDirectShapes(doc, stairs, solids);
                        if (tx.Commit() != TransactionStatus.Committed)
                            throw new InvalidOperationException("Không lưu được bản thang vào mô hình.");
                    }
                }
                TaskDialog.Show("KTool StairSlabPro", "Đã xử lý " + solids.Count +
                    " cấu kiện. Chế độ: " + (settings.CreateFamily ? "Generic Model Family" : "DirectShape") +
                    (settings.FromTreads ? "\nĐã giữ Stair gốc. Không tính trùng khối lượng." : "") +
                    "\n\nLưu ý: Cần kiểm tra mặt cắt và khả năng chịu lực trước thi công.");
                return Result.Succeeded;
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
            catch (Exception ex) { message = ex.ToString(); return Result.Failed; }
        }

        private static bool ConfirmSlabs(Document doc, Stairs stairs, List<StairSolidItem> items,
            StairSlabOptionsWindow settings, ElementId materialId)
        {
            var rows = items.Select(item =>
            {
                var part = doc.GetElement(item.Key.Split('|')[1]);
                var heights = item.Geometry.Edges.Cast<Edge>()
                    .SelectMany(edge => edge.Tessellate()).Select(p => p.Z / FtPerMm).ToList();
                return new StairSlabMeasure($"{(part is StairsRun ? "Vế" : "Chiếu nghỉ")} {part.Id.Value}",
                    heights.Min(), heights.Max(), Math.Abs(item.Geometry.Volume) * 0.028316846592);
            }).ToList();
            string output = settings.CreateFamily ? "Family Generic Model" :
                "DirectShape • " + (doc.GetElement(materialId)?.Name ?? "Chưa gán vật liệu");
            var dialog = new TaskDialog("KTool - Kiểm tra bản thang BTCT")
            {
                MainInstruction = $"Stair {stairs.Id.Value} • {output}",
                MainContent = StairSlabMeasure.Summary(rows, stairs.TopElevation / FtPerMm) +
                    "\n\nChưa ghi vào mô hình. Chênh cao không xác nhận tiếp xúc với sàn hoặc dầm.",
                ExpandedContent = string.Join("\n", rows.OrderBy(r => r.MinMm)),
                CommonButtons = TaskDialogCommonButtons.Cancel,
                DefaultButton = TaskDialogResult.Cancel
            };
            dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Tạo / cập nhật bản thang");
            return dialog.Show() == TaskDialogResult.CommandLink1;
        }

        private static void UpdateDirectShapes(Document doc, Stairs stairs, List<StairSolidItem> items)
        {
            string prefix = stairs.UniqueId + "|";
            var old = new FilteredElementCollector(doc).OfClass(typeof(DirectShape))
                .Cast<DirectShape>()
                .Where(s => s.ApplicationId == AppId && s.ApplicationDataId != null &&
                    s.ApplicationDataId.StartsWith(prefix, StringComparison.Ordinal))
                .ToDictionary(s => s.ApplicationDataId, s => s);
            var used = new HashSet<string>();
            foreach (var item in items)
            {
                string key = prefix + item.Key;
                DirectShape shape;
                if (!old.TryGetValue(key, out shape))
                    shape = DirectShape.CreateElement(doc, new ElementId(BuiltInCategory.OST_GenericModel));
                shape.ApplicationId = AppId;
                shape.ApplicationDataId = key;
                shape.Name = "KTool_BTCT_" + item.Key.Split('|')[0];
                shape.SetShape(new List<GeometryObject> { item.Geometry });
                used.Add(key);
            }
            foreach (var stale in old)
                if (!used.Contains(stale.Key)) doc.Delete(stale.Value.Id);
        }

        private static ElementId FindConcreteMaterial(Document doc, string name)
        {
            Material m = new FilteredElementCollector(doc).OfClass(typeof(Material))
                .Cast<Material>().FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (m == null) m = new FilteredElementCollector(doc).OfClass(typeof(Material))
                .Cast<Material>().FirstOrDefault(x => x.Name.IndexOf("concrete", StringComparison.OrdinalIgnoreCase) >= 0
                    || x.Name.IndexOf("bê tông", StringComparison.OrdinalIgnoreCase) >= 0);
            return m == null ? ElementId.InvalidElementId : m.Id;
        }

        private class StairOnlyFilter : ISelectionFilter
        {
            public bool AllowElement(Element element) { return element is Stairs; }
            public bool AllowReference(Reference reference, XYZ point) { return false; }
        }
    }

    internal class StairSlabOptionsWindow : Window
    {
        private readonly TextBox thickness, clearance, material, template;
        private readonly CheckBox landing, family, fromTreads, preview;
        public bool Preview => preview.IsChecked == true;
        public bool FromTreads => fromTreads.IsChecked == true;
        public double ThicknessMm { get; private set; }
        public double ClearanceMm { get; private set; }
        public string MaterialName { get; private set; }
        public string TemplatePath { get; private set; }
        public bool IncludeLanding { get { return landing.IsChecked == true; } }
        public bool CreateFamily { get { return family.IsChecked == true; } }

        public StairSlabOptionsWindow()
        {
            KToolTheme.Apply(this);
            Title = "KTool - Bản thang BTCT | Mặt bậc và đáy thực";
            Width = 520; SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            var root = new StackPanel { Margin = new Thickness(20) };
            root.Children.Add(new TextBlock { Text = "Bản bê tông dưới bậc Stair",
                FontWeight = FontWeights.Bold, FontSize = 15, Margin = new Thickness(0,0,0,12) });
            fromTreads = new CheckBox { Content = "Dựng từ mặt bậc và đường bao Stair", IsChecked = true,
                Margin = new Thickness(0, 0, 0, 8) };
            root.Children.Add(fromTreads);
            var thicknessLabel = new TextBlock { Text = "Chiều dày vuông góc bản (mm)" };
            root.Children.Add(thicknessLabel);
            thickness = AddInput(root, "100");
            var gapLabel = new TextBlock { Text = "Hạ mặt trên bản so với góc trong bậc (mm)" };
            root.Children.Add(gapLabel);
            clearance = AddInput(root, "0");
            landing = new CheckBox { Content = "Tạo bản đáy dưới chiếu nghỉ hiện có", IsChecked = true,
                Margin = new Thickness(0, 0, 0, 10) };
            root.Children.Add(landing);
            root.Children.Add(new TextBlock { Text = "Vật liệu trong Project (DirectShape)" });
            material = AddInput(root, "NPD_BTCT");
            family = new CheckBox { Content = "Tạo/cập nhật Family Generic Model (RFA)",
                Margin = new Thickness(0, 0, 0, 8) };
            root.Children.Add(family);
            root.Children.Add(new TextBlock { Text = "Generic Model template (.rft)" });
            var templateRow = new DockPanel { Margin = new Thickness(0, 4, 0, 10) };
            var browse = new Button { Content = "Chọn...", Width = 72, Margin = new Thickness(6,0,0,0) };
            DockPanel.SetDock(browse, Dock.Right);
            templateRow.Children.Add(browse);
            template = new TextBox { Height = 27, Text = "" };
            templateRow.Children.Add(template);
            browse.Click += (s,e) =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Revit Family Template (*.rft)|*.rft" };
                if (dlg.ShowDialog() == true) template.Text = dlg.FileName;
            };
            root.Children.Add(templateRow);
            preview = new CheckBox { Content = "Xem cao độ và thể tích trước khi ghi", IsChecked = true,
                Margin = new Thickness(0, 0, 0, 10) };
            root.Children.Add(preview);
            var hint = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = System.Windows.Media.Brushes.DimGray };
            root.Children.Add(hint);
            void RefreshMode()
            {
                thicknessLabel.Text = FromTreads ? "Chiều dày vuông góc bản (mm)" : "Chiều dày đo đứng (mm)";
                gapLabel.Text = FromTreads ? "Hạ bản theo phương đứng (mm) • 0 = sát bậc" : "Khoảng hở đứng dưới đáy Stair (mm)";
                hint.Text = FromTreads
                    ? "Vế chữ U có bậc quạt: tạo hai chiếu nghỉ phẳng dưới bậc, nối đứng với vế đi lên. Giữ nguyên Stair gốc. Kiểm tra mặt cắt trước thi công."
                    : "Chế độ cũ: tạo lớp riêng dưới đáy phẳng hoặc nghiêng của Stair đổ tại chỗ.";
            }
            fromTreads.Click += (sender, e) => RefreshMode();
            RefreshMode();
            var buttons = new StackPanel { Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0,12,0,0) };
            var ok = new Button { Content = "Kiểm tra", Width = 125, Height = 32 };
            preview.Click += (s, e) => ok.Content = Preview ? "Kiểm tra" : "Tạo / cập nhật";
            var cancel = new Button { Content = "Hủy", Width = 75, Height = 32,
                Margin = new Thickness(8,0,0,0) };
            ok.Click += (sender,e) =>
            {
                double t, c;
                if (!Parse(thickness.Text, out t) || !Parse(clearance.Text, out c) ||
                    t < 50 || t > 500 || c < 0 || c > 200)
                { MessageBox.Show("Chiều dày 50–500 mm; khoảng hở 0–200 mm.", "KTool"); return; }
                if (CreateFamily && !System.IO.File.Exists(template.Text))
                { MessageBox.Show("Vui lòng chọn file Generic Model .rft.", "KTool"); return; }
                ThicknessMm = t; ClearanceMm = c;
                MaterialName = material.Text.Trim(); TemplatePath = template.Text.Trim();
                DialogResult = true;
            };
            cancel.Click += (sender,e) => { DialogResult = false; };
            buttons.Children.Add(ok); buttons.Children.Add(cancel);
            root.Children.Add(buttons); Content = root;
        }
        private static TextBox AddInput(Panel p, string value)
        {
            var tb = new TextBox { Text = value, Height = 27,
                Margin = new Thickness(0, 4, 0, 10) }; p.Children.Add(tb); return tb;
        }
        private static bool Parse(string text, out double value)
        {
            return double.TryParse(text.Replace(',', '.'), NumberStyles.Float,
                CultureInfo.InvariantCulture, out value) && !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }
}


