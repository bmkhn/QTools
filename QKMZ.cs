using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Xml.Linq;
using Autodesk.AutoCAD.ApplicationServices.Core;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;

public class QKmz
{
    static readonly XNamespace K = "http://www.opengis.net/kml/2.2";

    [CommandMethod("QKMZ", CommandFlags.UsePickSet)]
    public void Export()
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        var ed = doc.Editor;
        try
        {
            ed.WriteMessage("\nQKMZ assumes WGS84 UTM 50N, WCS X/Y in metres. Elevations are ignored.");
            var selection = ed.SelectImplied();
            if (selection.Status != PromptStatus.OK)
            {
                var options = new PromptSelectionOptions();
                options.MessageForAdding = "\nSelect polylines to export: ";
                selection = ed.GetSelection(options, new SelectionFilter(new[] {
                    new TypedValue(0, "LWPOLYLINE,POLYLINE") }));
            }
            if (selection.Status != PromptStatus.OK) return;
            var data = new XElement(K+"Document");
            int count = 0, skipped = 0;
            using (var tr = doc.Database.TransactionManager.StartTransaction())
            {
                foreach (ObjectId id in selection.Value.GetObjectIds())
                {
                    var curve = tr.GetObject(id, OpenMode.ForRead) as Curve;
                    if (!(curve is Polyline || curve is Polyline2d || curve is Polyline3d))
                    { skipped++; continue; }
                    try { data.Add(Placemark(curve)); }
                    catch (Autodesk.AutoCAD.Runtime.Exception ex)
                    {
                        throw new InvalidDataException("Polyline " + curve.Handle + " on layer " +
                            curve.Layer + ": " + ex.Message, ex);
                    }
                    count++;
                }
                tr.Commit();
            }
            if (skipped > 0) ed.WriteMessage("\nSkipped " + skipped + " non-polyline object(s).");
            if (count == 0) { ed.WriteMessage("\nNo polylines selected."); return; }
            string path;
            if (Convert.ToInt32(Application.GetSystemVariable("FILEDIA")) == 0)
            {
                var input = ed.GetString(new PromptStringOptions("\nKMZ output path: ") { AllowSpaces=true });
                if (input.Status != PromptStatus.OK) return;
                path = input.StringResult.Trim().Trim('"');
            }
            else
            {
                var options = new PromptSaveFileOptions("Save selected polylines as KMZ");
                options.Filter = "Google Earth KMZ (*.kmz)|*.kmz";
                options.InitialFileName = Path.GetFileNameWithoutExtension(doc.Name) + ".kmz";
                var save = ed.GetFileNameForSave(options);
                if (save.Status != PromptStatus.OK) return;
                path = save.StringResult;
            }
            if (String.IsNullOrWhiteSpace(path)) return;
            if (!path.EndsWith(".kmz", StringComparison.OrdinalIgnoreCase)) path += ".kmz";
            path = Path.GetFullPath(path);
            bool exists = File.Exists(path);
            if (exists)
            {
                var ok = ed.GetKeywords("\nReplace existing KMZ? [Yes/No] <No>: ", "Yes No");
                if (ok.Status != PromptStatus.OK || ok.StringResult != "Yes") return;
            }
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
                using (var zip = new ZipArchive(file, ZipArchiveMode.Create))
                using (var stream = zip.CreateEntry("doc.kml").Open())
                    new XDocument(new XElement(K+"kml", data)).Save(stream);
                if (exists) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
            ed.WriteMessage("\nExported " + count + " polyline(s) to " + path);
        }
        catch (System.Exception e) { ed.WriteMessage("\nQKMZ export failed. " + e.Message); }
    }

    static XElement Placemark(Curve curve)
    {
        var points = new List<Point3d>();
        var poly = curve as Polyline;
        if (poly != null)
        {
            int n = poly.NumberOfVertices;
            if (n < 2) throw new InvalidDataException("Too few vertices in " + poly.Handle);
            points.Add(poly.GetPoint3dAt(0));
            // Read WCS vertices directly. Only arcs need intermediate samples.
            int segments = poly.Closed ? n : n - 1;
            for (int i = 0; i < segments; i++)
            {
                var end = poly.GetPoint3dAt((i + 1) % n);
                if (end.DistanceTo(points[points.Count - 1]) == 0) continue;
                if (poly.GetBulgeAt(i) == 0) points.Add(end);
                else Segment(poly, i, i + 1, points, 0);
            }
        }
        else
        {
            points.Add(curve.StartPoint);
            for (double t = curve.StartParam; t < curve.EndParam;)
            {
                double end = Math.Min(t + 1, curve.EndParam);
                Segment(curve, t, end, points, 0);
                t = end;
            }
        }
        bool closed = curve.Closed || points[0].DistanceTo(points[points.Count-1]) < 1e-7;
        if (closed && !points[0].IsEqualTo(points[points.Count-1])) points.Add(points[0]);
        if (closed)
        {
            points[points.Count-1] = points[0];
            double area = 0;
            for (int i=1; i<points.Count; i++)
                area += (points[i-1]-points[0]).CrossProduct(points[i]-points[0]).Z;
            if (Math.Abs(area)<1e-10) throw new InvalidDataException("Zero-area boundary " + curve.Handle);
            if (area < 0) points.Reverse();
        }
        var coords = new XElement(K+"coordinates", String.Join("\n", points.ConvertAll(Coordinate)));
        var shape = closed ? new XElement(K+"Polygon", new XElement(K+"outerBoundaryIs",
                    new XElement(K+"LinearRing", coords))) : new XElement(K+"LineString", coords);
        return new XElement(K+"Placemark", new XElement(K+"name", curve.Layer+" "+curve.Handle),
            new XElement(K+"Style", new XElement(K+"LineStyle",new XElement(K+"width",2)),
                new XElement(K+"PolyStyle",new XElement(K+"fill",0))), shape);
    }

    // Subdivide curved segments until the midpoint is within 1 cm of the chord.
    static void Segment(Curve curve,double a,double b,List<Point3d> points,int depth)
    {
        double mid = (a+b)/2;
        var end = curve.GetPointAtParameter(b);
        var start = points[points.Count-1];
        if (curve.GetPointAtParameter(mid).DistanceTo(start+(end-start)*0.5) > 0.01)
        {
            if (depth >= 20) throw new InvalidDataException("Curve too complex: "+curve.Handle);
            Segment(curve,a,mid,points,depth+1);
            Segment(curve,mid,b,points,depth+1);
        }
        else points.Add(end);
    }

    // Inverse transverse Mercator, fourth-order Kruger series, EPSG:32650.
    const double f = 1/298.257223563, n = f/(2-f), n2=n*n, n3=n2*n, n4=n3*n;
    const double radius = 0.9996*6378137/(1+n)*(1+n2/4+n4/64);
    static readonly double[] beta = {0, n/2-2*n2/3+37*n3/96-n4/360,
        n2/48+n3/15-437*n4/1440,17*n3/480-37*n4/840,4397*n4/161280};
    static string Coordinate(Point3d p)
    {
        if (p.X<100000 || p.X>900000 || p.Y<0 || p.Y>9400000)
            throw new InvalidDataException("Check UTM Zone 50N easting and northing in metres: "+p);
        double x=(p.X-500000)/radius, y=p.Y/radius, eta=x, xi=y;
        for (int j=1;j<beta.Length;j++)
        {
            xi -= beta[j]*Math.Sin(2*j*y)*Math.Cosh(2*j*x);
            eta -= beta[j]*Math.Cos(2*j*y)*Math.Sinh(2*j*x);
        }
        double lon=117+Math.Atan2(Math.Sinh(eta),Math.Cos(xi))*180/Math.PI;
        double chi=Math.Asin(Math.Sin(xi)/Math.Cosh(eta));
        double psi=Math.Log(Math.Tan(Math.PI/4+chi/2)), e=Math.Sqrt(f*(2-f)), phi=chi;
        for(int i=0;i<7;i++)
        {
            double s=e*Math.Sin(phi);
            phi=Math.Atan(Math.Sinh(psi+e/2*Math.Log((1+s)/(1-s))));
        }
        return String.Format(CultureInfo.InvariantCulture,"{0:F10},{1:F10},0",lon,phi*180/Math.PI);
    }
}
