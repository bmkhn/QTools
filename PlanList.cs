using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Runtime;
using Autodesk.AutoCAD.Geometry;
using Ac = Autodesk.AutoCAD.ApplicationServices.Core.Application;
using W = System.Windows.Forms;
using D = System.Drawing;

public class PlanList
{
    static readonly string[] Headers = { "No.", "Layout", "Lot / Subject", "Owner / Claimant",
        "Barangay", "Municipality / City", "Province", "Island", "Area (m²)", "Review" };
    static readonly string[] Tags = { "SUBJECT", "CLAIMANT", "BARANGAY", "MUNICIPALITY", "PROVINCE", "ISLAND", "AREA" };
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly Regex AreaLabel = Label(@"CONTAINING\s+AN\s+AREA\s+OF");
    static readonly Regex[] Labels = {
        Label(@"(?:BARANGAY|BARRIO|BRGY\.?)(?:\s+OF)?"),
        Label(@"(?:MUN(?:ICIPALITY)?\.?\s*(?:/\s*CITY)?|CITY)(?:\s+OF)?"),
        Label(@"PROVINCE\s+OF"), Label(@"ISLAND\s+OF"), AreaLabel };
    static readonly Regex For = Label(@"(?:AS\s+)?(?:PREPARED|SURVEYED)\s+FOR");
    static readonly Regex Situated = Label(@"SITUATED\s+IN");
    static readonly Regex Units = new Regex(@"^(?:SQ\.?\s*M\.?|M[²2])$",RegexOptions.IgnoreCase);
    static Regex Label(string s) { return new Regex("^"+s+@"(?=\s|:|$)\s*:?\s*", RegexOptions.IgnoreCase); }
    static string Clean(string s) { return Regex.Replace(s ?? "",@"\s+"," ").Trim(' ',':'); }

    class Plan
    {
        internal string Layout;
        internal double X,Y,Pitch;
        internal string[] Fields = new string[7];
        internal decimal? Area;
        internal string Review;
        internal void Check()
        {
            var issues = new List<string>();
            for (int i=0;i<Fields.Length;i++) {
                string v=Clean(Fields[i]);
                if (String.Equals(v,Tags[i],StringComparison.OrdinalIgnoreCase) ||
                    Regex.IsMatch(v,@"^[-_* .]*$|^\{\{.*\}\}$")) v="";
                Fields[i]=v;
                if(v=="") issues.Add(Headers[i+2]);
            }
            if(Fields[6]!="") {
                var m=Regex.Match(Fields[6],@"^((?:\d{1,3}(?:,\d{3})+|\d+)(?:\.\d+)?)\s*(SQ\.?\s*M\.?|M[²2]|HA\.?|HECTARES?)?$", RegexOptions.IgnoreCase);
                decimal a;
                if(m.Success && decimal.TryParse(m.Groups[1].Value,NumberStyles.Number,Inv,out a) && a>0 && a<1e16m) {
                    Area=a*(m.Groups[2].Value.StartsWith("H",StringComparison.OrdinalIgnoreCase)?10000:1);
                    Fields[6]=Format(Area.Value);
                } else issues.Add("Check area");
            }
            Review=String.Join(", ",issues);
        }
    }
    static string Format(decimal a) { return a.ToString("#,##0.00########",Inv); }
    class Mark
    {
        internal string Text;
        internal double X,Y,H,Angle;
        internal Mark(string text,Point3d p,double height,double angle) {
            Text=Clean(text); X=p.X; Y=p.Y; H=height; Angle=angle;
        }
    }
    // Use the printed area caption as the origin. Derive scale from the
    // province/island spacing instead of assuming a particular sheet size.
    static string Only(IEnumerable<Mark> candidates)
    {
        var values=candidates.Select(t=>t.Text).Where(v=>v.Length>0).Distinct().Take(2).ToArray();
        return values.Length==1 ? values[0] : "";
    }
    static Plan Exploded(Mark origin,List<Mark> text)
    {
        double h=origin.H, c=Math.Cos(origin.Angle),s=Math.Sin(origin.Angle);
        var near=new List<Mark>();
        foreach(var t in text) {
            double dx=t.X-origin.X,dy=t.Y-origin.Y;
            double x=dx*c+dy*s,y=dy*c-dx*s;
            if(x>=-6*h && x<=55*h && y>=-h && y<=36*h && Math.Cos(t.Angle-origin.Angle)>.98)
                near.Add(new Mark(t.Text,new Point3d(x,y,0),t.H,0));
        }
        var island=near.FirstOrDefault(t=>Math.Abs(t.X)<2*h && t.Y>h && t.Y<4*h && Labels[3].IsMatch(t.Text));
        var province=near.FirstOrDefault(t=>Math.Abs(t.X)<2*h && t.Y>2*h && t.Y<7*h && Labels[2].IsMatch(t.Text));
        if(island==null && province==null) return null;
        double d=island!=null && province!=null ? province.Y-island.Y : island!=null ? island.Y : province.Y/2;
        if(d<h || d>4*h) return null;
        var p=new Plan { X=origin.X,Y=origin.Y,Pitch=d };
        var box=near.Where(t=>t.X>=-d && t.X<20*d).ToList();
        for(int i=0;i<5;i++) {
            double y=(4-i)*d;
            var label=box.FirstOrDefault(t=>Math.Abs(t.X)<1.2*d && Math.Abs(t.Y-y)<.4*d && Labels[i].IsMatch(t.Text));
            string inline=label==null ? "" : Clean(Labels[i].Replace(label.Text,""));
            if(Units.IsMatch(inline)) inline="";
            var values=box.Where(t=>t.X>2*d && Math.Abs(t.Y-(label==null?y:label.Y))<.42*d &&
                t!=label && !Units.IsMatch(t.Text) && !Labels[i].IsMatch(t.Text));
            p.Fields[i+2]=inline.Length>0 ? inline : Only(values);
        }
        var heading=box.Where(t=>t.Y>6*d && t.Y<13*d && For.IsMatch(t.Text)).OrderBy(t=>t.Y).FirstOrDefault();
        var situated=box.FirstOrDefault(t=>t.Y>4*d && t.Y<9*d && Situated.IsMatch(t.Text));
        if(heading!=null) {
            double bottom=situated==null ? heading.Y-3.2*d : situated.Y+.35*d;
            var names=box.Where(t=>t.Y>bottom && t.Y<heading.Y-.35*d && !Situated.IsMatch(t.Text)).OrderByDescending(t=>t.Y).ToList();
            if(names.Count==2 && names[0].Y-names[1].Y>.45*d)
                p.Fields[1]=names[0].Text+" "+names[1].Text;
            else p.Fields[1]=Only(names);
            p.Fields[0]=Only(box.Where(t=>t.Y>heading.Y+.35*d && t.Y<heading.Y+2.7*d &&
                !Regex.IsMatch(t.Text,@"^(?:PLAN(?: OF LAND)?|SUBDIVISION)$",RegexOptions.IgnoreCase)));
        }
        return p;
    }

    static Plan Attributed(BlockReference b,Transaction tr)
    {
        var values=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        double pitch=1;
        foreach(ObjectId id in b.AttributeCollection) {
            var a=tr.GetObject(id,OpenMode.ForRead) as AttributeReference;
            if(a==null) continue;
            string tag=a.Tag;
            if(a.IsMTextAttribute) { using(var mt=a.MTextAttribute) values[tag]=mt.Text; }
            else values[tag]=a.TextString;
            if(tag.Equals("AREA",StringComparison.OrdinalIgnoreCase)) pitch=a.Height*2;
        }
        if(!values.ContainsKey("AREA") || Tags.Skip(2).Take(4).Count(values.ContainsKey)<3) return null;
        var p=new Plan { X=b.Position.X,Y=b.Position.Y,Pitch=pitch };
        for(int i=0;i<Tags.Length;i++) values.TryGetValue(Tags[i],out p.Fields[i]);
        foreach(string key in new[]{"LOT_NO","LOTNO","LOT_NUMBER","LOT","SUBJECT"})
            if(values.ContainsKey(key) && Clean(values[key])!=""){ p.Fields[0]=values[key]; break; }
        foreach(string key in new[]{"OWNER","LAND_OWNER","CLAIMANT"})
            if(values.ContainsKey(key) && Clean(values[key])!=""){ p.Fields[1]=values[key]; break; }
        return p;
    }

    static string LotSortKey(string subject)
    {
        // Compare numeric runs by digit count, then value, including subdivision suffixes.
        string lot = Regex.Replace(subject, @"^LOT(?:S)?\s*(?:NO\.?\s*)?[:#-]?\s*(?=\d)", "", RegexOptions.IgnoreCase);
        return Regex.Replace(lot, @"[0-9]+", m => {
            string digits = m.Value.TrimStart('0');
            return digits.Length.ToString("D10", Inv) + digits;
        });
    }

    static List<Plan> Scan(Database db)
    {
        var result=new List<Plan>();
        using(var tr=db.TransactionManager.StartOpenCloseTransaction()) {
            var dict=(DBDictionary)tr.GetObject(db.LayoutDictionaryId,OpenMode.ForRead);
            var layouts=new List<Layout>();
            foreach(DBDictionaryEntry e in dict) layouts.Add((Layout)tr.GetObject(e.Value,OpenMode.ForRead));
            foreach(var layout in layouts.OrderBy(l=>l.TabOrder)) {
                var text=new List<Mark>();
                var plans=new List<Plan>();
                var space=(BlockTableRecord)tr.GetObject(layout.BlockTableRecordId,OpenMode.ForRead);
                foreach(ObjectId id in space) {
                    string type=id.ObjectClass.DxfName;
                    if(type!="TEXT" && type!="MTEXT" && type!="INSERT") continue;
                    var obj=tr.GetObject(id,OpenMode.ForRead);
                    var dt=obj as DBText;
                    var mt=obj as MText;
                    var block=obj as BlockReference;
                    if(dt!=null) text.Add(new Mark(dt.TextString,dt.Position,dt.Height,dt.Rotation));
                    if(mt!=null) text.Add(new Mark(mt.Text,mt.Location,mt.TextHeight,mt.Rotation));
                    if(block!=null && block.AttributeCollection.Count>0) {
                        var p=Attributed(block,tr);
                        if(p!=null) plans.Add(p);
                    }
                }
                foreach(var a in text.Where(t=>AreaLabel.IsMatch(t.Text))) {
                    var p=Exploded(a,text);
                    if(p!=null) plans.Add(p);
                }
                // Group slightly misaligned sheets into visual rows.
                var pending=plans.OrderByDescending(p=>p.Y).ToList();
                while(pending.Count>0) {
                    var top=pending[0];
                    var row=pending.TakeWhile(p=>top.Y-p.Y<=3*top.Pitch).ToList();
                    foreach(var p in row.OrderBy(p=>p.X)) {
                        p.Layout=layout.LayoutName; p.Check(); result.Add(p);
                    }
                    pending.RemoveRange(0,row.Count);
                }
            }
        }
        // Keep sheet order for ties and put unnumbered subjects last.
        return result.OrderBy(p => String.IsNullOrEmpty(p.Fields[2]))
            .ThenBy(p => p.Fields[2], StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(p => !Regex.IsMatch(p.Fields[0], @"[0-9]"))
            .ThenBy(p => p.Fields[0].Length == 0)
            .ThenBy(p => LotSortKey(p.Fields[0]), StringComparer.OrdinalIgnoreCase).ToList();
    }

    static string[] Row(Plan p,int number)
    {
        return new[]{number.ToString(),p.Layout}.Concat(p.Fields).Concat(new[]{p.Review}).ToArray();
    }
    static string Cell(string value,bool csv)
    {
        string v=value.Replace('\t',' ').Replace('\n',' ').Replace('\r',' ');
        if(Regex.IsMatch(v.TrimStart(),@"^[=+@-]")) v="'"+v;
        return csv ? "\""+v.Replace("\"","\"\"")+"\"" : v;
    }
    static string Report(List<Plan> plans,bool csv)
    {
        var rows=new List<string[]> { Headers };
        for(int i=0;i<plans.Count;i++) rows.Add(Row(plans[i],i+1));
        rows.Add(new[]{"","TOTAL","","","","","","",Format(plans.Sum(p=>p.Area??0)),""});
        return String.Join("\r\n",rows.Select(r=>String.Join(csv?",":"\t",r.Select(v=>Cell(v,csv)))));
    }
    static void Review(List<Plan> plans,string file)
    {
        using(var f=new W.Form { Text="QTools   |   Plan list", Width=1180,Height=580,
            MinimumSize=new D.Size(680,350), StartPosition=W.FormStartPosition.CenterParent,
            Font=new D.Font("Segoe UI",9.5f), AutoScaleMode=W.AutoScaleMode.Dpi }) {
            var grid=new W.DataGridView { Dock=W.DockStyle.Fill, ReadOnly=true,AllowUserToAddRows=false,
                AllowUserToDeleteRows=false, RowHeadersVisible=false,BackgroundColor=D.Color.White,
                BorderStyle=W.BorderStyle.None,SelectionMode=W.DataGridViewSelectionMode.CellSelect,
                AutoSizeRowsMode=W.DataGridViewAutoSizeRowsMode.AllCells,ColumnHeadersHeight=34,
                EnableHeadersVisualStyles=false,GridColor=D.Color.FromArgb(222,228,232) };
            grid.ColumnHeadersDefaultCellStyle.BackColor=D.Color.FromArgb(27,57,76);
            grid.ColumnHeadersDefaultCellStyle.ForeColor=D.Color.White;
            grid.DefaultCellStyle.Padding=new W.Padding(4);
            grid.DefaultCellStyle.WrapMode=W.DataGridViewTriState.True;
            grid.AlternatingRowsDefaultCellStyle.BackColor=D.Color.FromArgb(242,247,249);
            int[] widths={48,85,138,190,115,145,100,95,125,165};
            for(int j=0;j<Headers.Length;j++) {
                grid.Columns.Add("C"+j,Headers[j]);
                grid.Columns[j].Width=widths[j];
                grid.Columns[j].SortMode=W.DataGridViewColumnSortMode.NotSortable;
            }
            grid.Columns[2].Frozen=true;
            grid.Columns[8].DefaultCellStyle.Alignment=W.DataGridViewContentAlignment.MiddleRight;
            for(int i=0;i<plans.Count;i++) {
                var p=plans[i];
                var row=grid.Rows[grid.Rows.Add(Row(p,i+1))];
                for(int j=0;j<7;j++)
                    if(p.Fields[j]=="" || (j==6 && !p.Area.HasValue))
                        row.Cells[j+2].Style.BackColor=D.Color.FromArgb(255,227,154);
            }
            int measured=plans.Count(p=>p.Area.HasValue);
            var title=new W.Label { Dock=W.DockStyle.Top,Height=58,Padding=new W.Padding(10,8,0,0),
                Text=plans.Count+" plans     |     Total area: "+Format(plans.Sum(p=>p.Area??0))+" m² ("+measured+" included)     |     "+
                plans.Count(p=>p.Review!="")+" to review\r\nAmber cells need review. Areas come from the plan text. Verify lot and owner before use." };
            var bar=new W.FlowLayoutPanel { Dock=W.DockStyle.Bottom, Height=52,Padding=new W.Padding(5),
                FlowDirection=W.FlowDirection.RightToLeft };
            var close=new W.Button { Text="Close", Width=86, Height=34,DialogResult=W.DialogResult.Cancel };
            var export=new W.Button { Text="Export CSV...",Width=120,Height=34 };
            var copy=new W.Button { Text="Copy to Clipboard",Width=166,Height=34 };
            copy.Click+=delegate {
                try { W.Clipboard.SetText(Report(plans,false)); copy.Text="Copied to Clipboard"; }
                catch(System.Exception ex) { W.MessageBox.Show(f,ex.Message,"Copy failed"); }
            };
            export.Click+=delegate {
                using(var save=new W.SaveFileDialog { Filter="CSV (*.csv)|*.csv",FileName=file+"-plans.csv",RestoreDirectory=true }) {
                    if(save.ShowDialog(f)!=W.DialogResult.OK) return;
                    try { File.WriteAllText(save.FileName,Report(plans,true),new UTF8Encoding(true)); }
                    catch(System.Exception ex) { W.MessageBox.Show(f,ex.Message,"Export failed"); }
                }
            };
            bar.Controls.AddRange(new W.Control[]{close,export,copy});
            f.Controls.Add(grid); f.Controls.Add(title); f.Controls.Add(bar); f.CancelButton=close;
            f.Shown+=delegate { grid.ClearSelection(); };
            Autodesk.AutoCAD.ApplicationServices.Application.ShowModalDialog(f);
        }
    }

    [CommandMethod("QPLANLIST")]
    public void ShowPlans()
    {
        var doc=Ac.DocumentManager.MdiActiveDocument;
        try {
            var plans=Scan(doc.Database);
            if(plans.Count==0) {
                doc.Editor.WriteMessage("\nQPLANLIST: No matching plan blocks or text groups. Check the area, island and province captions.");
                return;
            }
            if(System.Diagnostics.Process.GetCurrentProcess().ProcessName.Equals("accoreconsole",StringComparison.OrdinalIgnoreCase))
                doc.Editor.WriteMessage("\n"+Report(plans,false));
            else Review(plans,Path.GetFileNameWithoutExtension(doc.Name));
        } catch(System.Exception ex) { doc.Editor.WriteMessage("\nQPLANLIST: "+ex.Message); }
    }
}
