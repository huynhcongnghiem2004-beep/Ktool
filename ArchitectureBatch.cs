using System;
using System.Linq;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

namespace SDK_HD.Dim
{
    internal sealed class ArchitectureBatch
    {
        private readonly Document doc;
        private readonly ArchitectureSetPreview options;
        private BoundingBoxXYZ bounds;
        private ViewPlan host;
        private int dimensions, tags;
        private readonly List<string> notes = new List<string>();
        private readonly List<string> oversized = new List<string>();
        internal string Summary => $"\n{dimensions} chuỗi kích thước trục, {tags} nhãn." +
            (oversized.Count == 0 ? "" : $"\nĐã đặt nhưng vượt vùng giấy ({oversized.Count} sheet): " + string.Join(", ", oversized)) +
            (notes.Count == 0 ? "" : $"\n{notes.Count} lưu ý:\n" + string.Join("\n", notes.Take(6)));

        internal ArchitectureBatch(Document document, ArchitectureSetPreview preview)
        {
            doc = document;
            options = preview;
        }

        internal View Create(ArchitectureSheetRow row)
        {
            var p = row.Package;
            if (row.Level != null)
            {
                var plan = MultiLevelPresetCommand.CreatePlan(doc, row.Level, p, row.ViewName);
                if (host == null && p.Family == ViewFamily.FloorPlan) host = plan;
                return plan;
            }

            View view;
            if (p.Key == "INDEX" || p.Key == "DOORS")
                view = Schedule(p.Key == "INDEX");
            else
            {
                if (bounds == null) bounds = BuildingBounds();
                view = VerticalView(p);
                view.Scale = p.Scale;
            }
            view.Name = row.ViewName;
            return view;
        }

        private ViewSchedule Schedule(bool index)
        {
            var schedule = index ? ViewSchedule.CreateSheetList(doc) :
                ViewSchedule.CreateSchedule(doc, new ElementId(BuiltInCategory.OST_Doors));
            var def = schedule.Definition;
            var fields = def.GetSchedulableFields();
            var ids = index ? new[] { BuiltInParameter.SHEET_NUMBER, BuiltInParameter.SHEET_NAME }
                : new[] { BuiltInParameter.ALL_MODEL_MARK, BuiltInParameter.ELEM_FAMILY_AND_TYPE_PARAM,
                    BuiltInParameter.DOOR_WIDTH, BuiltInParameter.DOOR_HEIGHT, BuiltInParameter.FAMILY_LEVEL_PARAM };
            foreach (var id in ids)
            {
                var field = fields.FirstOrDefault(f => f.ParameterId == new ElementId(id));
                if (field == null) continue;
                var added = def.AddField(field);
                if (def.GetFieldCount() == 1) def.AddSortGroupField(new ScheduleSortGroupField(added.FieldId));
            }
            if (def.GetFieldCount() < 2) throw new InvalidOperationException("Thiếu trường dữ liệu cho bảng thống kê.");
            return schedule;
        }

        private BoundingBoxXYZ BuildingBounds()
        {
            var categories = new[] { BuiltInCategory.OST_Walls, BuiltInCategory.OST_Floors,
                BuiltInCategory.OST_Roofs, BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Columns };
            var boxes = new FilteredElementCollector(doc).WherePasses(new ElementMulticategoryFilter(categories))
                .WhereElementIsNotElementType().Select(e => e.get_BoundingBox(null)).Where(b => b != null).ToList();
            if (boxes.Count == 0) throw new InvalidOperationException("Không tìm thấy tường, sàn, mái hoặc cột để xác định phạm vi công trình.");
            var pad = new XYZ(3, 3, 3);
            return new BoundingBoxXYZ
            {
                Min = new XYZ(boxes.Min(b => b.Min.X), boxes.Min(b => b.Min.Y), boxes.Min(b => b.Min.Z)) - pad,
                Max = new XYZ(boxes.Max(b => b.Max.X), boxes.Max(b => b.Max.Y), boxes.Max(b => b.Max.Z)) + pad
            };
        }

        private ViewSection VerticalView(PresetPackage p)
        {
            bool elevation = p.Key.StartsWith("E", StringComparison.Ordinal);
            var family = elevation ? ViewFamily.Elevation : ViewFamily.Section;
            var type = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>()
                .FirstOrDefault(t => t.ViewFamily == family);
            if (type == null) throw new InvalidOperationException("Thiếu View Type: " + family);
            var center = (bounds.Min + bounds.Max) / 2;
            var half = bounds.Max - center;
            if (!elevation)
            {
                bool alongX = p.Key == "SX";
                var transform = Transform.Identity;
                transform.Origin = center;
                transform.BasisX = alongX ? XYZ.BasisX : XYZ.BasisY;
                transform.BasisY = XYZ.BasisZ;
                transform.BasisZ = transform.BasisX.CrossProduct(transform.BasisY);
                double width = alongX ? half.X : half.Y;
                return ViewSection.CreateSection(doc, type.Id, new BoundingBoxXYZ
                {
                    Transform = transform, Min = new XYZ(-width, -half.Z, 0),
                    Max = new XYZ(width, half.Z, alongX ? half.Y : half.X)
                });
            }

            // Move each marker along its actual view normal, independent of project north.
            var point = new XYZ(center.X, center.Y, host.GenLevel.ProjectElevation);
            var marker = ElevationMarker.CreateElevationMarker(doc, type.Id, point, p.Scale);
            var view = marker.CreateElevation(doc, host.Id, p.Key[1] - '1');
            doc.Regenerate();
            var normal = view.ViewDirection;
            double depth = Math.Abs(normal.X) * half.X + Math.Abs(normal.Y) * half.Y;
            ElementTransformUtils.MoveElement(doc, marker.Id, normal * (depth + 5));
            doc.Regenerate();
            var far = view.get_Parameter(BuiltInParameter.VIEWER_BOUND_OFFSET_FAR);
            if (far != null && !far.IsReadOnly) far.Set(depth * 2 + 10);
            view.CropBoxActive = true;
            var crop = view.CropBox;
            var local = crop.Transform.Inverse.OfPoint(center);
            double span = Math.Abs(view.RightDirection.X) * half.X + Math.Abs(view.RightDirection.Y) * half.Y;
            crop.Min = new XYZ(local.X - span, local.Y - half.Z, crop.Min.Z);
            crop.Max = new XYZ(local.X + span, local.Y + half.Z, crop.Max.Z);
            view.CropBox = crop;
            return view;
        }

        internal void Place(ArchitectureSheetRow row)
        {
            var sheet = row.Sheet;
            var view = row.View;
            Element item;
            if (view is ViewSchedule)
                item = ScheduleSheetInstance.Create(doc, sheet.Id, view.Id, XYZ.Zero);
            else
            {
                if (!Viewport.CanAddViewToSheet(doc, sheet.Id, view.Id))
                    throw new InvalidOperationException("Không thể đặt view lên sheet.");
                item = Viewport.Create(doc, sheet.Id, view.Id, XYZ.Zero);
            }
            doc.Regenerate();
            var paper = PlaceViewsCommand.UsablePaper(doc, sheet, options.PaperMargin, options.RightReserve);
            var box = PlaceViewsCommand.Bounds(item, sheet);
            if (paper == null || box == null) throw new InvalidOperationException("Không đo được vùng giấy hoặc bản vẽ.");
            if (options.FitScale && item is Viewport && (box.Width > paper.Width || box.Height > paper.Height))
            {
                int original = view.Scale;
                foreach (int scale in new[] { 20, 25, 50, 75, 100, 125, 150, 200, 250, 500, 1000 })
                {
                    if (scale <= original) continue;
                    try { view.Scale = scale; }
                    catch (Autodesk.Revit.Exceptions.InvalidOperationException) { break; }
                    doc.Regenerate();
                    if (view.Scale != scale) break;
                    box = PlaceViewsCommand.Bounds(item, sheet);
                    if (box.Width <= paper.Width && box.Height <= paper.Height)
                    {
                        notes.Add($"{row.Number}: đổi tỷ lệ 1:{original} → 1:{scale}.");
                        break;
                    }
                }
            }
            if (box.Width > paper.Width || box.Height > paper.Height)
                oversized.Add(row.Number);
            var shift = new XYZ((paper.X0 + paper.X1 - box.X0 - box.X1) / 2,
                (paper.Y0 + paper.Y1 - box.Y0 - box.Y1) / 2, 0);
            ElementTransformUtils.MoveElement(doc, item.Id, shift);
        }

        private void DimensionPlan(ArchitectureSheetRow row, ViewPlan plan)
        {
            foreach (var category in new[] { BuiltInCategory.OST_Grids, BuiltInCategory.OST_Dimensions })
            {
                var id = new ElementId(category);
                if (!plan.GetCategoryHidden(id)) continue;
                try { if (plan.CanCategoryBeHidden(id)) plan.SetCategoryHidden(id, false); }
                catch (Autodesk.Revit.Exceptions.InvalidOperationException)
                {
                    notes.Insert(0, $"{row.Number}: không thể bật {category} trong template.");
                    return;
                }
                doc.Regenerate();
                if (plan.GetCategoryHidden(id))
                {
                    notes.Insert(0, $"{row.Number}: template đang ẩn {category}.");
                    return;
                }
            }

            var grids = new FilteredElementCollector(doc, plan.Id).OfClass(typeof(Grid)).Cast<Grid>()
                .Where(g => !g.IsHidden(plan) && g.Curve is Line).ToList();
            int gridsFound = grids.Count;
            var created = new List<ElementId>();
            while (grids.Count > 0)
            {
                var along = ((Line)grids[0].Curve).Direction.Normalize();
                var axis = along.CrossProduct(XYZ.BasisZ).Normalize();
                var parallel = grids.Where(g => Math.Abs(((Line)g.Curve).Direction.DotProduct(axis)) < 1e-6)
                    .OrderBy(g => g.Curve.GetEndPoint(0).DotProduct(axis)).ToList();
                var group = new List<Grid>();
                var stations = new List<double>();
                var ends = new List<double>();
                foreach (var grid in parallel)
                {
                    grids.Remove(grid);
                    double station = grid.Curve.GetEndPoint(0).DotProduct(axis);
                    if (stations.Count > 0 && station - stations.Last() < 0.001) continue;
                    Curve curve = grid.Curve;
                    try
                    {
                        curve = grid.GetCurvesInView(DatumExtentType.ViewSpecific, plan).FirstOrDefault() ?? curve;
                    }
                    catch (Autodesk.Revit.Exceptions.ArgumentException) { continue; }
                    group.Add(grid);
                    stations.Add(station);
                    ends.Add(curve.GetEndPoint(0).DotProduct(along));
                    ends.Add(curve.GetEndPoint(1).DotProduct(along));
                }
                if (group.Count < 2) continue;

                double low = ends.Min(), high = ends.Max();
                if (plan.CropBoxActive)
                {
                    var crop = plan.CropBox;
                    var projected = (from x in new[] { crop.Min.X, crop.Max.X }
                                     from y in new[] { crop.Min.Y, crop.Max.Y }
                                     select crop.Transform.OfPoint(new XYZ(x, y, 0)).DotProduct(along)).ToList();
                    low = Math.Max(low, projected.Min());
                    high = Math.Min(high, projected.Max());
                }
                if (high - low < 0.01) continue;
                double spacing = Math.Min(8 * plan.Scale / 304.8, (high - low) / 6);
                foreach (int sign in new[] { -1, 1 })
                {
                    double edge = sign < 0 ? low : high;
                    void AddChain(bool total)
                    {
                        TryAnnotation(row, total ? "Dim tổng" : "Dim nhịp", () =>
                        {
                            var refs = new ReferenceArray();
                            for (int i = 0; i < group.Count; i++)
                                if (!total || i == 0 || i == group.Count - 1) refs.Append(new Reference(group[i]));
                            var origin = along * (edge - sign * spacing * (total ? 1 : 2))
                                + XYZ.BasisZ * row.Level.ProjectElevation;
                            var line = Line.CreateBound(origin + axis * stations.First(), origin + axis * stations.Last());
                            var dim = doc.Create.NewDimension(plan, line, refs);
                            if (dim != null) created.Add(dim.Id);
                            return dim;
                        }, true);
                    }
                    AddChain(false);
                    if (group.Count > 2) AddChain(true);
                }
            }
            if (created.Count == 0)
            {
                notes.Insert(0, $"{row.Number}: không tạo được Dim. Có {gridsFound} trục thẳng hiển thị; cần ít nhất 2 trục song song khác vị trí.");
                return;
            }
            doc.Regenerate();
            var visible = new FilteredElementCollector(doc, plan.Id).OfClass(typeof(Dimension)).ToElementIds();
            int count = created.Count(id => visible.Contains(id) && doc.GetElement(id)?.get_BoundingBox(plan) != null);
            dimensions += count;
            if (count < created.Count)
                notes.Insert(0, $"{row.Number}: chỉ thấy {count}/{created.Count} Dim. Kiểm tra template và Annotation Crop.");
        }
        internal void Annotate(ArchitectureSheetRow row)
        {
            if (!(row.View is ViewPlan plan)) return;
            if (options.DimensionGrids && (row.Package.Key == "DIM" || row.Package.Key == "ARCH"))
                DimensionPlan(row, plan);
            if (row.Package.Key != "ARCH") return;
            if (options.TagRooms)
            {
                var rooms = new FilteredElementCollector(doc, plan.Id).OfCategory(BuiltInCategory.OST_Rooms)
                    .WhereElementIsNotElementType().OfType<Room>().Where(r => r.Area > 0 && r.LevelId == row.Level.Id).ToList();
                if (rooms.Count == 0) notes.Add(row.Number + ": không có phòng hiển thị.");
                foreach (var room in rooms)
                    TryAnnotation(row, "Phòng " + room.Number, () =>
                    {
                        var point = ((LocationPoint)room.Location).Point;
                        return doc.Create.NewRoomTag(new LinkElementId(room.Id), new UV(point.X, point.Y), plan.Id);
                    });
            }
            if (options.TagDoors)
            {
                var doors = new FilteredElementCollector(doc, plan.Id).OfCategory(BuiltInCategory.OST_Doors)
                    .WhereElementIsNotElementType().OfType<FamilyInstance>().Where(d => d.Location is LocationPoint).ToList();
                if (doors.Count == 0) notes.Add(row.Number + ": không có cửa đi hiển thị.");
                foreach (var door in doors)
                    TryAnnotation(row, "Cửa " + door.Id, () => IndependentTag.Create(doc, plan.Id,
                        new Reference(door), false, TagMode.TM_ADDBY_CATEGORY, TagOrientation.Horizontal,
                        ((LocationPoint)door.Location).Point + door.FacingOrientation * (plan.Scale * 5 / 304.8)));
            }
        }

        private void TryAnnotation(ArchitectureSheetRow row, string label, Func<Element> create, bool dimension = false)
        {
            using (var sub = new SubTransaction(doc))
            {
                sub.Start();
                try
                {
                    if (create() == null || sub.Commit() != TransactionStatus.Committed)
                        throw new InvalidOperationException("Không tạo được chú thích.");
                    if (!dimension) tags++;
                }
                catch (Exception ex) when (!(ex is Autodesk.Revit.Exceptions.RegenerationFailedException))
                {
                    if (sub.GetStatus() == TransactionStatus.Started) sub.RollBack();
                    notes.Add(row.Number + " " + label + ": " + ex.Message);
                }
            }
        }
    }
}
