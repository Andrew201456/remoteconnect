using System.Drawing.Imaging;
using System.Runtime.InteropServices;

internal static class ScreenQualityChecks
{
    internal static void Verify()
    {
        var upload=new ScreenUploadBudget(lan:false);
        var size=VirtualDesktop.DetailSize;
        var previous=new VideoSpec(size.Width,size.Height,30,upload.EncoderBitrate(2_000_000),EncoderTuning.Balanced);
        var current=upload.FitEncoder(previous,0);

        using var sample=new Bitmap(size.Width,size.Height,PixelFormat.Format32bppRgb);
        using(var graphics=Graphics.FromImage(sample))
        using(var textFont=new Font("Segoe UI",13,GraphicsUnit.Pixel)){
            graphics.Clear(Color.FromArgb(242,244,249));
            graphics.FillRectangle(Brushes.MidnightBlue,0,0,size.Width,54);
            for(int column=0;column<5;column++){
                int left=column*380+14;
                bool dark=column%2==1;
                graphics.FillRectangle(dark?Brushes.DarkSlateGray:Brushes.White,left,68,362,980);
                for(int row=0;row<55;row++){
                    var ink=dark?Brushes.White:row%3==0?Brushes.DarkMagenta:Brushes.Black;
                    graphics.DrawString($"{row+1:D2}  {column+1:D2}  Settings and screen text 0123456789",
                        textFont,ink,left+8,78+row*17);
                }
            }
        }

        byte[] source=Pixels(sample);
        foreach(bool chroma444 in new[]{false,true}){
            var oldResult=RoundTrip(previous,chroma444,source);
            var newResult=RoundTrip(current,chroma444,source);
            string chroma=chroma444?"4:4:4":"4:2:0";
            if(newResult.Error>=oldResult.Error*0.9)
                throw new Exception($"Low-bandwidth {chroma} text error did not improve: {oldResult.Error:F1} → {newResult.Error:F1}.");
            Console.WriteLine($"PASS low-bandwidth {chroma} desktop text error {oldResult.Error:F1} → {newResult.Error:F1}, same {current.Bitrate/1000} kbps limit");
            if(!chroma444){
                using var decoder=new MfVideoDecoder();
                using var compatible=decoder.Decode(newResult.Packet);
                if(compatible?.Size!=size)throw new Exception("Windows H.264 could not decode the detail profile.");
                Console.WriteLine("PASS Windows H.264 decodes the low-bandwidth detail profile");
            }
        }
        upload.Acknowledge(0,1040,3721);
        upload.Acknowledge(1000,1040,2846);
        upload.FitEncoder(previous,1000);
        var constrained=upload.FitEncoder(previous,4000);
        VerifyStillImage(constrained,source);
        VerifyBrowserDuringEdits(constrained,upload.Kbps);
    }

    static void VerifyBrowserDuringEdits(VideoSpec spec,int uploadKbps)
    {
        var size=new Size(spec.Width,spec.Height);
        using var sample=new Bitmap(size.Width,size.Height,PixelFormat.Format32bppRgb);
        using(var graphics=Graphics.FromImage(sample))
        using(var small=new Font("Segoe UI",13,GraphicsUnit.Pixel))
        using(var large=new Font("Segoe UI",80,GraphicsUnit.Pixel))
        using(var toolbar=new SolidBrush(Color.FromArgb(36,39,47)))
        using(var secondary=new SolidBrush(Color.FromArgb(173,184,199))){
            graphics.Clear(Color.FromArgb(6,7,9));
            graphics.FillRectangle(toolbar,0,0,size.Width,75);
            graphics.DrawString("Search or enter an address",small,secondary,45,7);
            for(int i=0;i<16;i++){
                int left=12+i*115;
                graphics.FillEllipse(i%2==0?Brushes.DeepSkyBlue:Brushes.Coral,left,40,11,11);
                graphics.DrawString("Bookmark "+(i+1),small,Brushes.White,left+16,37);
            }
            graphics.DrawString("Browser",large,Brushes.White,Math.Max(0,size.Width/2-160),250);
            graphics.FillRectangle(Brushes.GhostWhite,size.Width/4,397,size.Width/2,36);
            graphics.DrawString("Search",small,Brushes.DimGray,size.Width/4+24,407);
        }
        byte[] source=Pixels(sample);
        var bar=new Rectangle(0,0,512,64);
        const int generation=1;
        using var oldEncoder=new Avc444Encoder(spec with {Fps=15},chroma444:false);
        using var oldDecoder=new Avc444Decoder(chroma444:false);
        using var oldImage=oldDecoder.Decode(VideoWire.Pack(oldEncoder.Encode(source),size,generation))!;
        double oldError=Error(source,oldImage,bar);
        using var encoder=new Avc444Encoder(spec,chroma444:false);
        using var decoder=new Avc444Decoder(chroma444:false);
        using var preview=decoder.Decode(VideoWire.Pack(encoder.Encode(source),size,generation))!;
        using var canvas=decoder.CopyLastBitmap();
        double previewError=Error(source,canvas,bar);
        int next=0,bytes=0;
        byte[] edit=(byte[])source.Clone();
        for(int y=405;y<423;y++){
            int offset=(y*size.Width+size.Width/2)*4;
            edit.AsSpan(offset,4).Fill(72);
        }
        byte[] prior=source;
        const int updates=12;
        int limit=uploadKbps*10;
        for(int i=0;i<updates;i++){
            byte[] current=i%2==0?edit:source;
            var patch=DirtyTileWire.TryPack(current,prior,size,generation,limit,ref next);
            if(patch==null||patch.Length>limit)throw new Exception("Browser edit exceeded its paced record size.");
            DirtyTileWire.Apply(patch,canvas);
            bytes+=patch.Length;
            prior=current;
        }
        double finalError=Error(source,canvas,bar);
        if(oldError<=0||finalError!=0||bytes*8>uploadKbps*updates*100)
            throw new Exception($"Browser toolbar did not recover during active editing: {oldError:F1} → {previewError:F1} → {finalError:F1} ({next} tiles).");
        Console.WriteLine($"PASS browser toolbar error {oldError:F1} before → {previewError:F1} in preview → {finalError:F1} during edits at {spec.Bitrate/1000} kbps ({bytes} bytes)");
    }

    static void VerifyStillImage(VideoSpec spec,byte[] source)
    {
        var size=new Size(spec.Width,spec.Height);
        const int generation=1;
        using var encoder=new Avc444Encoder(spec,chroma444:false);
        using var decoder=new Avc444Decoder(chroma444:false);
        var frame=VideoWire.Pack(encoder.Encode(source),size,generation);
        using var decoded=decoder.Decode(frame)??throw new InvalidDataException("Still-image fixture did not decode.");
        using var canvas=decoder.CopyLastBitmap();
        double before=Error(source,canvas);
        int next=0,count=0,bytes=0;
        int tiles=((size.Width+DirtyTileWire.Tile-1)/DirtyTileWire.Tile)*((size.Height+DirtyTileWire.Tile-1)/DirtyTileWire.Tile);
        while(next<tiles){
            int previousIndex=next;
            var patch=DirtyTileWire.Refine(source,size,generation,ref next);
            if(next<=previousIndex)throw new Exception("Still-image pass did not advance.");
            if(patch==null)continue;
            if(patch.Length>ScreenUploadBudget.RecordBytes||DirtyTileWire.Read(patch)!=(size,generation))
                throw new Exception("Still-image patch exceeds the agreed record format.");
            DirtyTileWire.Apply(patch,canvas);
            bytes+=patch.Length;
            count++;
        }
        double after=Error(source,canvas);
        if(before<=0||after>=before*0.05||DirtyTileWire.Refine(source,size,generation,ref next)!=null)
            throw new Exception($"Still-image refinement failed to converge: {before:F1} → {after:F1}.");
        Console.WriteLine($"PASS still-image desktop text error {before:F1} → {after:F1} at {spec.Bitrate/1000} kbps, {count} paced records ({bytes} bytes)");
    }

    static (double Error,byte[] Packet) RoundTrip(VideoSpec spec,bool chroma444,byte[] source)
    {
        var size=new Size(spec.Width,spec.Height);
        using var encoder=new Avc444Encoder(spec,chroma444);
        using var decoder=new Avc444Decoder(chroma444);
        var packet=VideoWire.Pack(encoder.Encode(source),size,1);
        using var image=decoder.Decode(packet)??throw new InvalidDataException("Quality fixture did not decode.");
        return (Error(source,image),packet);
    }

    static double Error(byte[] source,Bitmap image,Rectangle? region=null)
    {
        byte[] actual=Pixels(image);
        var area=region??new Rectangle(Point.Empty,image.Size);
        long squaredError=0;
        for(int y=area.Top;y<area.Bottom;y++){
            int index=(y*image.Width+area.Left)*4;
            for(int x=area.Left;x<area.Right;x++,index+=4){
                for(int channel=0;channel<3;channel++){
                    int difference=source[index+channel]-actual[index+channel];
                    squaredError+=difference*difference;
                }
            }
        }
        return squaredError/(double)(area.Width*area.Height*3);
    }

    static byte[] Pixels(Bitmap bitmap)
    {
        int rowBytes=bitmap.Width*4;
        var pixels=new byte[rowBytes*bitmap.Height];
        var data=bitmap.LockBits(new Rectangle(Point.Empty,bitmap.Size),ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
        try{
            for(int row=0;row<bitmap.Height;row++)
                Marshal.Copy(data.Scan0+row*data.Stride,pixels,row*rowBytes,rowBytes);
        }finally{bitmap.UnlockBits(data);}
        return pixels;
    }
}
