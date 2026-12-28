using System;
using System.IO;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using App=Autodesk.AutoCAD.ApplicationServices;
using W=System.Windows.Forms;


public partial class MapViewport {
 const string Key="QV_IMAGE_TEST";
 const double Left=12.5261323280758, Bottom=118.157760830279, Top=389.667410450168;
 const double Aspect=(263-2*Left)/(Top-Bottom);
 class Crop {
  public double X=.5,Y=.5,Z=1,W,H;
  public void Clamp(int w,int h){
   Z=Math.Max(1,Math.Min(20,Z));
   W=Math.Min(1,Aspect*h/w)/Z; H=Math.Min(1,w/(Aspect*h))/Z;
   X=Math.Max(W/2,Math.Min(1-W/2,X));Y=Math.Max(H/2,Math.Min(1-H/2,Y));
  }
 }
 [CommandMethod("QVIMAGE")]
 public void Run(){
  var doc=App.Core.Application.DocumentManager.MdiActiveDocument;var ed=doc.Editor;var db=doc.Database;
  try{
   object target=doc.UserData[AttachTarget];
   doc.UserData.Remove(AttachTarget);
   ObjectId blockId;
   if(target is ObjectId)blockId=(ObjectId)target;
   else{
    var pick=ed.GetEntity("\nSelect vicinity map border: ");if(pick.Status!=PromptStatus.OK)return;
    blockId=pick.ObjectId;
   }
   using(var tr=db.TransactionManager.StartTransaction()){
    var block=tr.GetObject(blockId,OpenMode.ForRead) as BlockReference;
    if(block==null || !block.Name.StartsWith("QVICINITY_")){ed.WriteMessage("\nSelect a QVICINITY map.");return;}
    var crop=new Crop();RasterImage image=null;string path=null;
    var ext=block.ExtensionDictionary.IsNull?null:(DBDictionary)tr.GetObject(block.ExtensionDictionary,OpenMode.ForRead);
    Xrecord rec=null;
    if(ext!=null && ext.Contains(Key)){
     rec=(Xrecord)tr.GetObject(ext.GetAt(Key),OpenMode.ForRead);
     var data=rec.Data.AsArray();ObjectId id=(ObjectId)data[0].Value;
     if(!id.IsNull && id.IsValid && !id.IsErased)image=tr.GetObject(id,OpenMode.ForRead) as RasterImage;
    }
    if(desktop){
     using(var picker=new W.OpenFileDialog{
      Title="Select a vicinity map image",Filter="Map images|*.jpg;*.jpeg;*.png;*.bmp",RestoreDirectory=true}){
      if(picker.ShowDialog()!=W.DialogResult.OK)return;
      path=picker.FileName;
     }
    }else{
     var input=ed.GetString(new PromptStringOptions("\nImage path: "){AllowSpaces=true});
     if(input.Status!=PromptStatus.OK)return;
     path=input.StringResult;
    }
    if(!File.Exists(path))throw new IOException("Image file missing.");
    var dictId=RasterImageDef.GetImageDictionary(db);
    if(dictId.IsNull)dictId=RasterImageDef.CreateImageDictionary(db);
    var dict=(DBDictionary)tr.GetObject(dictId,OpenMode.ForWrite);
    RasterImageDef def=null;
    foreach(DBDictionaryEntry entry in dict){
     var candidate=tr.GetObject(entry.Value,OpenMode.ForRead) as RasterImageDef;
     if(candidate!=null && String.Equals(candidate.SourceFileName,path,StringComparison.OrdinalIgnoreCase)){def=candidate;break;}
    }
    if(def==null){
     def=new RasterImageDef();def.SourceFileName=path;def.Load();
     dict.SetAt("QV_"+Guid.NewGuid().ToString("N"),def);tr.AddNewlyCreatedDBObject(def,true);
    }else if(!def.IsLoaded){def.UpgradeOpen();def.Load();}
    if(image==null){
     var space=(BlockTableRecord)tr.GetObject(block.OwnerId,OpenMode.ForWrite);
     image=new RasterImage();image.ImageDefId=def.ObjectId;space.AppendEntity(image);tr.AddNewlyCreatedDBObject(image,true);
     image.ShowImage=true;RasterImage.EnableReactors(true);image.AssociateRasterDef(def);
    }else{
     image.UpgradeOpen();
     if(image.ImageDefId!=def.ObjectId){image.ImageDefId=def.ObjectId;image.AssociateRasterDef(def);}
    }
    int w=(int)def.Size.X,h=(int)def.Size.Y;
    if(w<=0 || h<=0)throw new InvalidDataException("Invalid image dimensions.");
    var owner=(BlockTableRecord)tr.GetObject(block.OwnerId,OpenMode.ForRead);
    var order=(DrawOrderTable)tr.GetObject(owner.DrawOrderTableId,OpenMode.ForWrite);
    order.MoveToBottom(new ObjectIdCollection(new[]{image.ObjectId}));
    // Keep the link and preview changes in this transaction until Enter.
    if(!FrameImage(ed,block,image.ObjectId,crop,w,h,true))return;
    if(rec==null){
     if(ext==null){block.UpgradeOpen();block.CreateExtensionDictionary();ext=(DBDictionary)tr.GetObject(block.ExtensionDictionary,OpenMode.ForWrite);}
     else ext.UpgradeOpen();
     rec=new Xrecord();rec.XlateReferences=true;ext.SetAt(Key,rec);tr.AddNewlyCreatedDBObject(rec,true);
    }else rec.UpgradeOpen();
    Store(rec,image,path,crop);
    tr.Commit();ed.WriteMessage("\nLinked image applied.");
   }
  }catch(System.Exception ex){ed.WriteMessage("\nQVIMAGE: "+ex.Message);}
  finally{ed.Regen();}
 }
 static void Store(Xrecord rec,RasterImage image,string path,Crop crop){
    rec.Data=new ResultBuffer(new TypedValue(330,image.ObjectId),new TypedValue(1,path),new TypedValue(40,crop.X),new TypedValue(40,crop.Y),new TypedValue(40,crop.Z));
 }
 static void Position(BlockReference block,RasterImage image,Crop crop,int w,int h){
    var transform=block.BlockTransform;
    double unit=100.0/263;
    var center=new Point3d(50,(Bottom+Top)*unit/2,0).TransformBy(transform);
    var u=new Vector3d((263-2*Left)*unit/crop.W,0,0).TransformBy(transform);
    var v=new Vector3d(0,(Top-Bottom)*unit/crop.H,0).TransformBy(transform);
    image.Orientation=new CoordinateSystem3d(center-u*crop.X-v*(1-crop.Y),u,v);
    var corners=new Point2dCollection();
    corners.Add(new Point2d((crop.X-crop.W/2)*w-.5,(crop.Y-crop.H/2)*h-.5));
    corners.Add(new Point2d((crop.X+crop.W/2)*w-.5,(crop.Y+crop.H/2)*h-.5));
    var opposite=corners[1];corners.RemoveAt(1);
    corners.Add(new Point2d(opposite.X,corners[0].Y));corners.Add(opposite);
    corners.Add(new Point2d(corners[0].X,opposite.Y));corners.Add(corners[0]);
    image.SetClipBoundary(ClipBoundaryType.Poly,corners);image.IsClipped=true;
 }
}
