using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using App = Autodesk.AutoCAD.ApplicationServices;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

public partial class QVicinity
{
    private const string Sflma = "SUSTAINABLE FOREST LAND MANAGEMENT AGREEMENT (SFLMA)";
    private const string Alienable = "PROPOSED ALIENABLE AND DISPOSABLE AREA (A&D)";
    private static readonly string[] Tags = { "PROJECT_TYPE", "CORPORATION_NAME", "BARANGAY", "MUNICIPALITY" };
    private static bool nativeEditor;

    // Standard attributed-block double click also invokes EATTEDIT. Preserve its
    // pickfirst target across cancellation, without changing the user's CUI.
    private static void RouteEditor(object sender, App.DocumentLockModeChangedEventArgs e)
    {
        if (nativeEditor || !String.Equals(e.GlobalCommandName,"EATTEDIT",StringComparison.OrdinalIgnoreCase)) return;
        var doc = e.Document;
        if (doc == null || doc != App.Core.Application.DocumentManager.MdiActiveDocument) return;
        try
        {
            var sel = doc.Editor.SelectImplied();
            ObjectId target = ObjectId.Null;
            if (sel.Status == PromptStatus.OK)
            {
                if (sel.Value.Count != 1) return;
                target = sel.Value.GetObjectIds()[0];
                using (var tr = doc.Database.TransactionManager.StartOpenCloseTransaction())
                    if (Map(tr, target) == null) return;
            }
            else
            {
                // Leave native editing alone in drawings without any vicinity maps.
                using (var tr = doc.Database.TransactionManager.StartOpenCloseTransaction())
                {
                    bool found = false;
                    var table = (BlockTable)tr.GetObject(doc.Database.BlockTableId, OpenMode.ForRead);
                    foreach (ObjectId id in table)
                    {
                        var record = (BlockTableRecord)tr.GetObject(id, OpenMode.ForRead);
                        if (record.Name.StartsWith("QVICINITY_",StringComparison.OrdinalIgnoreCase))
                        { found = true; break; }
                    }
                    if (!found) return;
                }
            }
            e.Veto();
            doc.UserData["QVICINITY.EditTarget"] = target;
            doc.SendStringToExecute("QVEDIT\n", false, false, false);
        }
        catch (System.Exception ex) { doc.Editor.WriteMessage("\nQVICINITY editor: " + ex.Message); }
    }

    private static BlockReference Map(Transaction tr, ObjectId id)
    {
        var obj = tr.GetObject(id,OpenMode.ForRead);
        if (obj is AttributeReference) obj = tr.GetObject(obj.OwnerId,OpenMode.ForRead);
        var block = obj as BlockReference;
        return block != null && block.Name.StartsWith("QVICINITY_",StringComparison.OrdinalIgnoreCase) ? block : null;
    }

    [CommandMethod("QVEDIT", CommandFlags.NoHistory)]
    public void EditMap()
    {
        var doc = App.Core.Application.DocumentManager.MdiActiveDocument;
        var ed = doc.Editor;
        try
        {
            object pending = doc.UserData["QVICINITY.EditTarget"];
            doc.UserData.Remove("QVICINITY.EditTarget");
            ObjectId id = pending is ObjectId ? (ObjectId)pending : ObjectId.Null;
            if (id.IsNull)
            {
                var options = new PromptEntityOptions("\nSelect an attributed block: ");
                options.SetRejectMessage("\nSelect a block reference.");
                options.AddAllowedClass(typeof(BlockReference),false);
                var pick = ed.GetEntity(options);
                if (pick.Status != PromptStatus.OK) return;
                id = pick.ObjectId;
            }

            using (var tr = doc.Database.TransactionManager.StartTransaction())
            {
                var block = Map(tr,id);
                if (block != null)
                {
                    id = block.ObjectId;
                    var fields = new Dictionary<string,AttributeReference>(StringComparer.OrdinalIgnoreCase);
                    foreach (ObjectId aid in block.AttributeCollection)
                    {
                        var field = (AttributeReference)tr.GetObject(aid,OpenMode.ForRead);
                        fields[field.Tag] = field;
                    }
                    if (Array.TrueForAll(Tags, fields.ContainsKey))
                    {
                        string[] original = Array.ConvertAll(Tags, tag => fields[tag].TextString);
                        string[] values = (string[])original.Clone();
                        var result = Choose(values);
                        if (result == Forms.DialogResult.Cancel) return;
                        if (result == Forms.DialogResult.OK)
                        {
                            for (int i=0;i<Tags.Length;i++)
                            {
                                if (values[i] == original[i]) continue;
                                var field = fields[Tags[i]];
                                tr.GetObject(field.ObjectId,OpenMode.ForWrite);
                                FitField(field,values[i],block);
                            }
                            tr.GetObject(id,OpenMode.ForWrite);
                            block.RecordGraphicsModified(true);
                            tr.Commit();
                            return;
                        }
                    }
                }
            }
            nativeEditor = true;
            try { ed.Command("_.EATTEDIT",id); }
            finally { nativeEditor = false; }
        }
        catch (System.Exception ex) { ed.WriteMessage("\nUnable to edit block: " + ex.Message); }
    }

    private static Forms.DialogResult Choose(string[] values)
    {
        using (var form = new Forms.Form())
        {
            form.Text = "QVICINITY | Edit map";
            form.Font = new Drawing.Font("Segoe UI", 10);
            form.AutoScaleMode = Forms.AutoScaleMode.Dpi;
            form.AutoScaleDimensions = new Drawing.SizeF(96,96);
            form.FormBorderStyle = Forms.FormBorderStyle.FixedDialog;
            form.StartPosition = Forms.FormStartPosition.CenterParent;
            form.MaximizeBox = form.MinimizeBox = false;
            form.ClientSize = new Drawing.Size(660,310);
            var menu = new Forms.ComboBox { Left=160,Top=20,Width=480,DropDownStyle=Forms.ComboBoxStyle.DropDownList };
            menu.Items.AddRange(new object[]{"SFLMA","A&D","Custom"});
            menu.SelectedIndex = values[0]==Sflma ? 0 : values[0]==Alienable ? 1 : 2;
            form.Controls.Add(menu);
            string[] labels = {"Project type","Project title","Corporation","Barangay","Municipality"};
            var inputs = new Forms.TextBox[4];
            for (int i=0;i<labels.Length;i++)
            {
                form.Controls.Add(new Forms.Label { Text=labels[i],Left=18,Top=23+43*i,AutoSize=true });
                if (i==0) continue;
                inputs[i-1] = new Forms.TextBox { Left=160,Top=20+43*i,Width=480,Text=values[i-1] };
                form.Controls.Add(inputs[i-1]);
            }
            string custom = menu.SelectedIndex==2 ? values[0] : "";
            inputs[0].ReadOnly = menu.SelectedIndex!=2;
            menu.SelectedIndexChanged += (s,e) => {
                if (!inputs[0].ReadOnly) custom=inputs[0].Text;
                inputs[0].ReadOnly = menu.SelectedIndex!=2;
                inputs[0].Text = menu.SelectedIndex==0 ? Sflma : menu.SelectedIndex==1 ? Alienable : custom;
            };
            var save = new Forms.Button { Text="Save",Left=448,Top=253,Width=92,Height=34,DialogResult=Forms.DialogResult.OK };
            var cancel = new Forms.Button { Text="Cancel",Left=548,Top=253,Width=92,Height=34,DialogResult=Forms.DialogResult.Cancel };
            var advanced = new Forms.Button { Text="Native editor...",Left=18,Top=253,Width=143,Height=34,DialogResult=Forms.DialogResult.Retry };
            form.Controls.AddRange(new Forms.Control[]{save,cancel,advanced});
            form.AcceptButton=save;
            form.CancelButton=cancel;
            inputs[0].TextChanged += (s,e) => save.Enabled = !String.IsNullOrWhiteSpace(inputs[0].Text);
            var result = App.Application.ShowModalDialog(form);
            if (result==Forms.DialogResult.OK)
                for(int i=0;i<4;i++)values[i]=inputs[i].Text.Trim();
            return result;
        }
    }
}

