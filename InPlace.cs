using System;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using App=Autodesk.AutoCAD.ApplicationServices;
using Ac=Autodesk.AutoCAD.ApplicationServices.Core.Application;
using Cursor=System.Windows.Forms.Cursor;

public partial class MapViewport {
 const string Pending="QVImage.InPlace";
 const int Move=0x200,Down=0x201,Up=0x202,Double=0x203,Wheel=0x20A;
 [System.Runtime.InteropServices.DllImport("user32.dll")]
 static extern bool GetWindowRect(IntPtr handle,out Bounds rect);
 struct Bounds { public int left,top,right,bottom; }
 static bool InDrawing(App.Document doc,System.Drawing.Point cursor){
  Bounds rect;
  return doc==Ac.DocumentManager.MdiActiveDocument && GetWindowRect(doc.Window.Handle,out rect)
   && cursor.X>=rect.left && cursor.X<rect.right && cursor.Y>=rect.top && cursor.Y<rect.bottom;
 }
 static Editor lastEditor;
 static Point3d lastPoint;
 static System.Drawing.Point lastMouse;
 static bool desktop;
 internal static void Start(){
  desktop=!System.Diagnostics.Process.GetCurrentProcess().ProcessName.Equals("accoreconsole",StringComparison.OrdinalIgnoreCase);
  if(!desktop)return;
  foreach(App.Document doc in Ac.DocumentManager)doc.Editor.PointMonitor+=Track;
  Ac.DocumentManager.DocumentCreated+=Created;
  Ac.PreTranslateMessage+=DoubleClick;
 }
 internal static void Stop(){
  if(!desktop)return;
  Ac.PreTranslateMessage-=DoubleClick;
  Ac.DocumentManager.DocumentCreated-=Created;
  foreach(App.Document doc in Ac.DocumentManager)doc.Editor.PointMonitor-=Track;
 }
 static void Created(object sender,App.DocumentCollectionEventArgs e){e.Document.Editor.PointMonitor+=Track;}
 static void Track(object sender,PointMonitorEventArgs e){
  if(!e.Context.PointComputed)return;
  lastPoint=e.Context.RawPoint;lastMouse=Cursor.Position;lastEditor=sender as Editor ?? Ac.DocumentManager.MdiActiveDocument.Editor;
 }
 // Screen vectors account for zoom, twist and rotation. Fractions run from top left.
 class Frame {
  public double X,Y,Width,Height;
  double ax,ay,bx,by,det;
  public Frame(Editor ed,BlockReference b,Point3d point,System.Drawing.Point mouse){
   var inv=b.BlockTransform.Inverse();var p=point.TransformBy(inv);
   double unit=100.0/263, w=(263-2*Left)*unit,h=(Top-Bottom)*unit;
   int vp=Convert.ToInt32(Ac.GetSystemVariable("CVPORT"));
   var origin=ed.PointToScreen(point,vp);
   var right=ed.PointToScreen(point+new Vector3d(w,0,0).TransformBy(b.BlockTransform),vp);
   var down=ed.PointToScreen(point+new Vector3d(0,-h,0).TransformBy(b.BlockTransform),vp);
   ax=right.X-origin.X;ay=right.Y-origin.Y;bx=down.X-origin.X;by=down.Y-origin.Y;
   Width=Math.Sqrt(ax*ax+ay*ay);Height=Math.Sqrt(bx*bx+by*by);
   det=ax*by-ay*bx;
   X=(p.X-Left*unit)/w-DX(mouse.X,mouse.Y);Y=(Top*unit-p.Y)/h-DY(mouse.X,mouse.Y);
  }
  public double DX(double x,double y){return (x*by-y*bx)/det;}
  public double DY(double x,double y){return (y*ax-x*ay)/det;}
  public double U(System.Drawing.Point p){return X+DX(p.X,p.Y);}
  public double V(System.Drawing.Point p){return Y+DY(p.X,p.Y);}
 }
 const string AttachTarget="QVImage.AttachTarget";
 // A fresh map has no image dictionary. A deleted raster can leave an old record.
 static string ImageCommand(Transaction tr,BlockReference block){
  if(block.ExtensionDictionary.IsNull)return "QVIMAGE";
  var ext=(DBDictionary)tr.GetObject(block.ExtensionDictionary,OpenMode.ForRead);
  if(!ext.Contains(Key))return "QVIMAGE";
  var xr=(Xrecord)tr.GetObject(ext.GetAt(Key),OpenMode.ForRead);
  var data=xr.Data.AsArray();
  ObjectId id=(ObjectId)data[0].Value;
  if(id.IsNull || !id.IsValid || id.IsErased)return "QVIMAGE";
  var photo=tr.GetObject(id,OpenMode.ForRead) as RasterImage;
  if(photo==null || !photo.Visible || photo.OwnerId!=block.OwnerId)return null;
  var layer=(LayerTableRecord)tr.GetObject(photo.LayerId,OpenMode.ForRead);
  if(layer.IsOff || layer.IsFrozen)return null;
  return System.IO.File.Exists((string)data[1].Value) ? "QVPAN" : "QVIMAGE";
 }
 static ObjectId firstImage=ObjectId.Null;
 static int firstTime;
 static System.Drawing.Point firstPixel;
 static bool swallowUp;
 static void DoubleClick(object sender,App.PreTranslateMessageEventArgs e){
  int msg=e.Message.message;
  if(msg==Up && swallowUp){swallowUp=false;e.Handled=true;return;}
  if((msg!=Down && msg!=Double) || e.Handled)return;
  swallowUp=false;
  var doc=Ac.DocumentManager.MdiActiveDocument;
  if(doc==null || lastEditor==null || !doc.Editor.IsQuiescent)return;
  try{
   if(lastEditor.Document!=doc)return;
   var mouse=Cursor.Position;
   if(!InDrawing(doc,mouse))return;
   if(Math.Abs(mouse.X-lastMouse.X)>6 || Math.Abs(mouse.Y-lastMouse.Y)>6)return;

   using(var tr=doc.Database.TransactionManager.StartOpenCloseTransaction()){
    var table=(BlockTable)tr.GetObject(doc.Database.BlockTableId,OpenMode.ForRead);
    foreach(ObjectId recordId in table){
     var record=(BlockTableRecord)tr.GetObject(recordId,OpenMode.ForRead);
     if(!record.Name.StartsWith("QVICINITY_",StringComparison.OrdinalIgnoreCase))continue;
     foreach(ObjectId id in record.GetBlockReferenceIds(true,false)){
     var block=tr.GetObject(id,OpenMode.ForRead) as BlockReference;
     if(block==null || block.OwnerId!=doc.Database.CurrentSpaceId || !block.Name.StartsWith("QVICINITY_"))continue;
     var layer=(LayerTableRecord)tr.GetObject(block.LayerId,OpenMode.ForRead);
     if(layer.IsOff || layer.IsFrozen || !block.Visible)continue;
     var frame=new Frame(doc.Editor,block,lastPoint,lastMouse);
     double u=frame.U(mouse),v=frame.V(mouse);
     double edge=Math.Min(Math.Min(u,1-u)*frame.Width,Math.Min(v,1-v)*frame.Height);
     if(double.IsNaN(edge)||edge < -4)continue;
     if(edge<=4){
      if(msg!=Double)return;
      doc.UserData["QVICINITY.EditTarget"]=id;
      doc.SendStringToExecute("QVEDIT\n",false,false,false);
     }else{
      string command=ImageCommand(tr,block);
      if(command==null)continue;

      // Reserve the first press inside the map opening so AutoCAD cannot
      // begin a selection window before the second press arrives.
      int now=Environment.TickCount;
      var size=System.Windows.Forms.SystemInformation.DoubleClickSize;
      bool repeat=firstImage==id &&
       unchecked((uint)(now-firstTime))<=System.Windows.Forms.SystemInformation.DoubleClickTime &&
       Math.Abs(firstPixel.X-mouse.X)<=size.Width/2 &&
       Math.Abs(firstPixel.Y-mouse.Y)<=size.Height/2;
      swallowUp=true;
      e.Handled=true;
      if(!repeat && msg!=Double){
       firstTime=now;firstImage=id;firstPixel=mouse;
       return;
      }
      firstImage=ObjectId.Null;
      doc.UserData[command=="QVPAN" ? Pending : AttachTarget]=id;
      doc.SendStringToExecute(command+"\n",false,false,false);
     }
     e.Handled=true;return;
     }
    }
   }
  }catch(System.Exception ex){doc.Editor.WriteMessage("\nQVIMAGE: "+ex.Message);}
 }
 [CommandMethod("QVPAN")]
 public void Pan(){
  var doc=Ac.DocumentManager.MdiActiveDocument;var ed=doc.Editor;var db=doc.Database;
  object pending=doc.UserData[Pending];doc.UserData.Remove(Pending);
  try{
   ObjectId id;
   if(pending is ObjectId)id=(ObjectId)pending;
   else{
    var pick=ed.GetEntity("\nSelect the linked map border: ");
    if(pick.Status!=PromptStatus.OK)return;
    id=pick.ObjectId;
   }
   ed.SetImpliedSelection(new ObjectId[0]);
   using(var outer=db.TransactionManager.StartTransaction()){
    var b=outer.GetObject(id,OpenMode.ForRead) as BlockReference;
    if(b==null || b.ExtensionDictionary.IsNull){ed.WriteMessage("\nAttach a photo with QVIMAGE first.");return;}
    var ext=(DBDictionary)outer.GetObject(b.ExtensionDictionary,OpenMode.ForRead);
    if(!ext.Contains(Key)){ed.WriteMessage("\nNo linked QVIMAGE photo.");return;}
    var rec=(Xrecord)outer.GetObject(ext.GetAt(Key),OpenMode.ForWrite);
    var d=rec.Data.AsArray();var iid=(ObjectId)d[0].Value;
    var img=(RasterImage)outer.GetObject(iid,OpenMode.ForRead);
    var def=(RasterImageDef)outer.GetObject(img.ImageDefId,OpenMode.ForRead);
    int w=(int)def.Size.X,h=(int)def.Size.Y;
    if(w<=0||h<=0)throw new InvalidOperationException("Reload the missing photo first.");
    var crop=new Crop{X=(double)d[2].Value,Y=(double)d[3].Value,Z=(double)d[4].Value};crop.Clamp(w,h);
    if(!FrameImage(ed,b,iid,crop,w,h,false))return;
    Store(rec,img,(string)d[1].Value,crop);
    outer.Commit();
   }
  }catch(System.Exception ex){ed.WriteMessage("\nQVPAN: "+ex.Message);}
  finally{ed.Regen();}
 }
 static bool FrameImage(Editor ed,BlockReference b,ObjectId iid,Crop crop,int w,int h,bool initial){
    var db=b.Database;
    Action redraw=()=>{
     crop.Clamp(w,h);
     using(var tx=db.TransactionManager.StartTransaction()){
      var raster=(RasterImage)tx.GetObject(iid,OpenMode.ForWrite);
      Position(b,raster,crop,w,h);raster.RecordGraphicsModified(true);
      tx.Commit();
     }
     db.TransactionManager.QueueForGraphicsFlush();
     if(desktop)ed.Regen();
     ed.UpdateScreen();
    };
    if(initial)redraw();
    if(desktop)return Interact(ed,b,crop,redraw);
    var z=ed.GetDouble(new PromptDoubleOptions("\nZoom factor or Enter to confirm: "){AllowNone=true});
    if(z.Status==PromptStatus.None)return true;
    if(z.Status!=PromptStatus.OK)return false;
    crop.Z=z.Value;redraw();
    return true;
 }
 static bool Interact(Editor ed,BlockReference block,Crop crop,Action redraw){
  var f=new Frame(ed,block,lastPoint,lastMouse);
  bool drag=false,busy=false;
  var prev=Cursor.Position;
  App.PreTranslateMessageEventHandler input=(s,e)=>{
   if(busy || e.Handled)return;
   int msg=e.Message.message;
   if(msg!=Down && msg!=Double && msg!=Up && msg!=Move && msg!=Wheel)return;
   var p=Cursor.Position;
   if(!InDrawing(ed.Document,p)){drag=false;return;}
   double x=f.U(p),y=f.V(p);
   bool inside=x>=0 && x<=1 && y>=0 && y<=1;
   if(msg==Down || msg==Double){drag=inside;prev=p;e.Handled=true;return;}
   if(msg==Up){drag=false;e.Handled=true;return;}
   if(msg==Move&&!drag)return;
   e.Handled=true;
   busy=true;
   try{
    if(msg==Wheel){
     if(!inside)return;
     double delta=(short)(e.Message.wParam.ToInt64()>>16);
     double z=Math.Max(1,Math.Min(20,crop.Z*Math.Pow(1.18,delta/120)));
     crop.X+=(x-.5)*crop.W*(1-crop.Z/z);crop.Y+=(y-.5)*crop.H*(1-crop.Z/z);crop.Z=z;
    }else{
     if((e.Message.wParam.ToInt64()&1)==0){drag=false;return;}
     crop.X-=f.DX(p.X-prev.X,p.Y-prev.Y)*crop.W;
     crop.Y-=f.DY(p.X-prev.X,p.Y-prev.Y)*crop.H;prev=p;
    }
    redraw();
   }catch(System.Exception ex){ed.WriteMessage("\n"+ex.Message);}
   finally{busy=false;}
  };
  Ac.PreTranslateMessage+=input;
  try{
   while(true){
    var result=ed.GetString("\nDrag image, wheel to zoom, R to reset, Enter to apply, Esc to cancel: ");
    if(result.Status==PromptStatus.None)return true;
    if(result.Status!=PromptStatus.OK)return false;
    if(String.IsNullOrEmpty(result.StringResult))return true;
    if(result.StringResult.Equals("R",StringComparison.OrdinalIgnoreCase)){crop.X=crop.Y=.5;crop.Z=1;redraw();}
   }
  }finally{Ac.PreTranslateMessage-=input;}
 }
}





