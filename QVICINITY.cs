using System;
using System.Collections.Generic;
using System.IO;
using Autodesk.AutoCAD.ApplicationServices.Core;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;

public partial class QVicinity : IExtensionApplication
{
    public void Initialize()
    {
        var docs = Application.DocumentManager;
        MapViewport.Start();
        docs.DocumentLockModeChanged += RouteEditor;
        foreach (Autodesk.AutoCAD.ApplicationServices.Document doc in docs) Watch(doc);
        docs.DocumentCreated += (sender, args) => Watch(args.Document);
    }

    public void Terminate() { MapViewport.Stop(); Application.DocumentManager.DocumentLockModeChanged -= RouteEditor; }

    private static void Watch(Autodesk.AutoCAD.ApplicationServices.Document doc)
    {
        var changed = new HashSet<ObjectId>();
        string editing = null;
        ObjectEventHandler collect = (sender, args) =>
        {
            var field = args.DBObject as AttributeReference;
            if (field != null && field.IsMTextAttribute) changed.Add(field.ObjectId);
        };
        doc.CommandWillStart += (sender, args) =>
        {
            string name = args.GlobalCommandName.ToUpperInvariant();
            if (editing != null || (name != "EATTEDIT" && name != "ATTEDIT" && name != "-ATTEDIT")) return;
            editing = name;
            doc.Database.ObjectModified += collect;
        };
        Autodesk.AutoCAD.ApplicationServices.CommandEventHandler finish = (sender, args) =>
        {
            if (editing == null || !args.GlobalCommandName.Equals(editing, StringComparison.OrdinalIgnoreCase)) return;
            editing = null;
            doc.Database.ObjectModified -= collect;
            try
            {
                if (changed.Count == 0) return;
                using (doc.LockDocument())
                using (var tr = doc.Database.TransactionManager.StartTransaction())
                {
                    foreach (var id in changed)
                    {
                        if (!id.IsValid || id.IsErased) continue;
                        var field = tr.GetObject(id, OpenMode.ForRead) as AttributeReference;
                        if (field == null || !field.IsMTextAttribute) continue;
                        var block = tr.GetObject(field.OwnerId, OpenMode.ForRead) as BlockReference;
                        if (block == null || !block.Name.StartsWith("QVICINITY_", StringComparison.OrdinalIgnoreCase)) continue;
                        if (field.Tag != "PROJECT_TYPE" && field.Tag != "CORPORATION_NAME" &&
                            field.Tag != "BARANGAY" && field.Tag != "MUNICIPALITY") continue;
                        tr.GetObject(id, OpenMode.ForWrite);
                        FitField(field, null, block);
                        block.UpgradeOpen();
                        block.RecordGraphicsModified(true);
                        block.DowngradeOpen();
                    }
                    tr.Commit();
                }
                doc.Editor.Regen();
            }
            catch (System.Exception ex) { doc.Editor.WriteMessage("\nQVICINITY could not refit text. " + ex.Message); }
            finally { changed.Clear(); }
        };
        doc.CommandEnded += finish;
        doc.CommandCancelled += finish;
        doc.CommandFailed += finish;
    }
    [CommandMethod("QVICINITY")]
    public void InsertMap()
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        var ed = doc.Editor;
        var db = doc.Database;
        string path = Path.Combine(Path.GetDirectoryName(typeof(QVicinity).Assembly.Location),
                                   "VicinityTemplate.dwg");
        if (!File.Exists(path))
        {
            ed.WriteMessage("\nQVICINITY cannot find or access " + path);
            return;
        }

        try
        {
            // Leaving without Commit rolls back even a first-time definition import.
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var definition = Import(db, tr, path);
                var space = (BlockTableRecord)tr.GetObject(db.CurrentSpaceId, OpenMode.ForWrite);
                var block = new BlockReference(Point3d.Origin, definition.ObjectId);
                space.AppendEntity(block);
                tr.AddNewlyCreatedDBObject(block, true);
                var fields = new List<AttributeReference>();
                foreach (ObjectId id in definition)
                {
                    var att = tr.GetObject(id, OpenMode.ForRead) as AttributeDefinition;
                    if (att == null || att.Constant) continue;
                    var field = new AttributeReference();
                    field.SetAttributeFromBlock(att, block.BlockTransform);
                    block.AttributeCollection.AppendAttribute(field);
                    tr.AddNewlyCreatedDBObject(field, true);
                    fields.Add(field);
                }

                using (var view = ed.GetCurrentView())
                    block.TransformBy(Matrix3d.Scaling(view.Height / 400.0, Point3d.Origin));
                if (ed.Drag(new MapJig(block, false)).Status != PromptStatus.OK) return;
                if (ed.Drag(new MapJig(block, true)).Status != PromptStatus.OK) return;

                foreach (var field in fields)
                {
                    string label = field.Tag.Replace('_', ' ');
                    if (field.Tag == "PROJECT_TYPE")
                    {
                        var options = new PromptKeywordOptions("\nProject type (AD = A&D)");
                        options.Keywords.Add("SFLMA");
                        options.Keywords.Add("AD");
                        options.Keywords.Add("Custom");
                        options.AllowNone = false;
                        var choice = ed.GetKeywords(options);
                        if (choice.Status != PromptStatus.OK) return;
                        if (choice.StringResult != "Custom")
                        {
                            string title = choice.StringResult == "SFLMA"
                                ? Sflma
                                : Alienable;
                            FitField(field, title, block);
                            continue;
                        }
                        label = "Custom project type";
                    }
                    if (field.Tag == "BARANGAY" || field.Tag == "MUNICIPALITY")
                        label += " name only";
                    var prompt = new PromptStringOptions("\n" + label + " <" + field.TextString + ">: ");
                    prompt.AllowSpaces = true;
                    var answer = ed.GetString(prompt);
                    if (answer.Status != PromptStatus.OK && answer.Status != PromptStatus.None) return;
                    string value = String.IsNullOrWhiteSpace(answer.StringResult)
                        ? field.TextString : answer.StringResult.Trim();
                    FitField(field, value, block);
                }
                tr.Commit();
            }
        }
        catch (System.Exception ex)
        {
            ed.WriteMessage("\nQVICINITY could not insert the map. " + ex.Message);
        }
    }

    // Dimensions in the 263-unit V2 drawing, before block normalization.
    private static void FitField(AttributeReference field, string value, BlockReference block)
    {
        if (!field.IsMTextAttribute)
        {
            field.TextString = value;
            field.AdjustAlignment(block.Database);
            return;
        }
        double unit = block.ScaleFactors.X * 100.0 / 263.0;
        double limit = field.Tag == "PROJECT_TYPE" ? 9.35 :
                       field.Tag == "CORPORATION_NAME" ? 7.65 : 5.45;
        using (var text = field.MTextAttribute)
        {
            text.Width = 122 * unit;
            // Apply prefixes before measuring. Native edits may already contain them.
            string prefix = field.Tag == "BARANGAY" ? "Barangay " :
                            field.Tag == "MUNICIPALITY" ? "Municipality of " : null;
            if (prefix != null)
            {
                string input = (value ?? text.Text).Trim();
                if (input.Length > 0 && !input.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    value = prefix + input;
            }
            if (value != null) text.Contents = value.Replace(@"\", @"\\").Replace("{", @"\{").Replace("}", @"\}");
            double normal = unit * (field.Tag == "PROJECT_TYPE" ? 3.1 :
                                    field.Tag == "CORPORATION_NAME" ? 3.6 : 3.15);
            text.TextHeight = normal;
            if (field.Tag == "PROJECT_TYPE") text.LineSpacingFactor = 1.09;
            // Classify at the original size so enlarging a short title never adds a line.
            bool singleTitle = field.Tag == "PROJECT_TYPE" && text.ActualHeight <= 1.6 * normal;
            if (singleTitle)
            {
                text.Width = 126 * unit;
                normal = text.TextHeight = 3.5 * unit;
            }
            else if (field.Tag == "PROJECT_TYPE")
            {
                text.Width = 119 * unit;
                normal = text.TextHeight = 2.95 * unit;
            }
            double low = 0, high = normal;
            for (int i = 0; i < 14; i++)
            {
                if (text.ActualWidth <= text.Width && text.ActualHeight <= limit * unit &&
                    (!singleTitle || text.ActualHeight <= 1.6 * text.TextHeight))
                {
                    low = text.TextHeight;
                    if (low == normal) break;
                }
                else high = text.TextHeight;
                text.TextHeight = (low + high) / 2;
            }
            if (low <= 0) throw new InvalidDataException("Cannot fit " + field.Tag);
            text.TextHeight = low;
            // Balance wrapped lines without adding another line.
            if (text.ActualHeight > 1.6 * low)
            {
                double maxHeight = text.ActualHeight + low * 0.01;
                double narrow = 0, wide = text.Width;
                for (int i = 0; i < 10; i++)
                {
                    text.Width = (narrow + wide) / 2;
                    if (text.ActualHeight <= maxHeight && text.ActualWidth <= text.Width)
                        wide = text.Width;
                    else narrow = text.Width;
                }
                text.Width = Math.Min(122 * unit, wide + unit);
            }
            // AutoCAD rescales the embedded MText to the reference height.
            field.Height = low;
            field.MTextAttribute = text;
        }
    }

    private static BlockTableRecord Import(Database db, Transaction tr, string path)
    {
        // A changed template gets a new definition, leaving earlier instances alone.
        string name = "QVICINITY_" + File.GetLastWriteTimeUtc(path).Ticks.ToString("X");
        var table = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
        if (table.Has(name))
            return (BlockTableRecord)tr.GetObject(table[name], OpenMode.ForRead);

        ObjectId id;
        using (var source = new Database(false, true))
        {
            source.ReadDwgFile(path, FileOpenMode.OpenForReadAndAllShare, true, null);
            source.CloseInput(true);
            id = db.Insert(name, source, true);
        }
        var record = (BlockTableRecord)tr.GetObject(id, OpenMode.ForWrite);
        var entities = new List<Entity>();
        var bounds = new Extents3d();
        foreach (ObjectId member in record)
        {
            var entity = (Entity)tr.GetObject(member, OpenMode.ForWrite);
            entities.Add(entity);
            // Nonconstant ATTDEFs can return eNullExtents until inserted.
            var field = entity as AttributeDefinition;
            if (field == null || field.Constant)
                bounds.AddExtents(entity.GeometricExtents);
        }
        double width = bounds.MaxPoint.X - bounds.MinPoint.X;
        if (entities.Count == 0 || width <= 0 || Double.IsInfinity(width))
            throw new InvalidDataException("Template model space must have a nonzero width.");

        // Keep coordinates local and scales practical even for the supplied large DWG.
        record.Origin = Point3d.Origin;
        record.BlockScaling = BlockScaling.Uniform;
        var local = Matrix3d.Displacement(Point3d.Origin - bounds.MinPoint);
        foreach (var entity in entities)
        {
            entity.TransformBy(local);
            // AutoCAD rejects very small scale matrices on some entity types.
            double scale = 100.0 / width;
            while (scale < 0.01)
            {
                entity.TransformBy(Matrix3d.Scaling(0.01, Point3d.Origin));
                scale *= 100;
            }
            entity.TransformBy(Matrix3d.Scaling(scale, Point3d.Origin));
            var text = entity as DBText;
            if (text == null || text is AttributeDefinition) continue;
            string tag;
            switch (text.TextString.Trim())
            {
                case "{{PROJECT TYPE}}": tag = "PROJECT_TYPE"; break;
                case "{{CORPORATION NAME}}": tag = "CORPORATION_NAME"; break;
                case "Barangay {{Barangay Name}}": tag = "BARANGAY"; break;
                case "Municipality of {{Municipality Name}}": tag = "MUNICIPALITY"; break;
                default: continue;
            }
            var att = new AttributeDefinition();
            att.SetPropertiesFrom(text);
            att.TextStyleId = text.TextStyleId;
            att.Normal = text.Normal;
            att.Height = text.Height;
            att.WidthFactor = text.WidthFactor;
            att.Oblique = text.Oblique;
            att.Rotation = text.Rotation;
            att.TextString = text.TextString;
            att.Position = text.Position;
            att.Justify = text.Justify;
            if (!text.IsDefaultAlignment) att.AlignmentPoint = text.AlignmentPoint;
            att.Tag = tag;
            att.Prompt = tag.Replace('_', ' ');
            record.AppendEntity(att);
            tr.AddNewlyCreatedDBObject(att, true);
            att.AdjustAlignment(db);
            text.Erase();
        }
        return record;
    }

    private sealed class MapJig : EntityJig
    {
        private readonly BlockReference block;
        private readonly bool sizing;
        private Point3d cursor;
        private bool sampled;

        public MapJig(BlockReference block, bool sizing) : base(block)
        {
            this.block = block;
            this.sizing = sizing;
        }

        protected override SamplerStatus Sampler(JigPrompts prompts)
        {
            var options = new JigPromptPointOptions(sizing
                ? "\nPick distance for map width: " : "\nPick lower-left corner of vicinity map: ");
            options.UserInputControls = UserInputControls.Accept3dCoordinates |
                                        UserInputControls.NullResponseAccepted;
            if (sizing)
            {
                options.UseBasePoint = true;
                options.BasePoint = block.Position;
                options.Cursor = CursorType.RubberBand;
                options.UserInputControls |= UserInputControls.NoZeroResponseAccepted;
            }
            var result = prompts.AcquirePoint(options);
            if (result.Status != PromptStatus.OK) return SamplerStatus.Cancel;
            if (sampled && result.Value.IsEqualTo(cursor)) return SamplerStatus.NoChange;
            cursor = result.Value;
            sampled = true;
            return SamplerStatus.OK;
        }

        protected override bool Update()
        {
            if (sizing)
            {
                double width = block.Position.DistanceTo(cursor);
                if (width <= Tolerance.Global.EqualPoint) return false;
                block.TransformBy(Matrix3d.Scaling(width / (100.0 * block.ScaleFactors.X),
                                                   block.Position));
            }
            else
                block.TransformBy(Matrix3d.Displacement(cursor - block.Position));
            return true;
        }
    }
}










