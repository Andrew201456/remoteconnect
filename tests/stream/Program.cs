using System.Drawing.Imaging;
using System.Runtime.InteropServices;

static void Check(bool ok,string name){
    if(!ok)throw new Exception(name);
    Console.WriteLine("PASS "+name);
}
const int w=641,h=359;
var old=new byte[w*h*4];var next=new byte[old.Length];
Check(FastCapture.Changes(next,old,w,h,true,true).Count==0,"idle skips encoding");
Check(FastCapture.Changes(next,old,w,h,false,true).Single()==new Rectangle(0,0,w,h),"quality change refreshes full image");
next[0]=next[^1]=1;
var sparse=FastCapture.Changes(next,old,w,h,true,true);
Check(sparse.Count==2 && sparse.Any(r=>r.Contains(0,0)) && sparse.Any(r=>r.Contains(w-1,h-1)),"distant changes and partial edge tiles");
Check(FastCapture.Changes(next,old,w,h,true,false).Count==1,"legacy single patch");
var random=new Random(42);
for(int i=0;i<80;i++){
    Array.Clear(next);
    var points=Enumerable.Range(0,i+1).Select(_=>new Point(random.Next(w),random.Next(h))).ToList();
    foreach(var pt in points)next[4*(pt.Y*w+pt.X)]=1;
    var changes=FastCapture.Changes(next,old,w,h,true,true);
    if(changes.Count>12||points.Any(pt=>!changes.Any(r=>r.Contains(pt))))throw new Exception("lost change");
}
Check(StreamProfile.Select(3,0,true).Width==1920 && StreamProfile.Select(1,2,true).Width==1024,"manual profiles");
using var image=new Bitmap(1920,1080,PixelFormat.Format32bppRgb);
var bits=image.LockBits(new Rectangle(0,0,image.Width,image.Height),ImageLockMode.WriteOnly,image.PixelFormat);
try{var raw=new byte[bits.Stride*image.Height];random.NextBytes(raw);Marshal.Copy(raw,0,bits.Scan0,raw.Length);}
finally{image.UnlockBits(bits);}
var jpeg=FastCapture.Encode(image,91,true);
Check(jpeg.Length>490000,"large JPEG retained");
var packet=new byte[jpeg.Length+1];packet[0]=0xF1;jpeg.CopyTo(packet,1);
using var assembler=new ImageParts();
byte[]? received=null;
foreach(var part in ImageParts.Split(packet)){
    if(part.Length+36>524288)throw new Exception("relay limit");
    received=assembler.Add(part);
}
Check(received!=null&&packet.SequenceEqual(received),"exact reassembly");
Check(FastCapture.Encode(image,70,false).Length<=350000,"legacy fallback compression");
