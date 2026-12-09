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
    }

    static (double Error,byte[] Packet) RoundTrip(VideoSpec spec,bool chroma444,byte[] source)
    {
        var size=new Size(spec.Width,spec.Height);
        using var encoder=new Avc444Encoder(spec,chroma444);
        using var decoder=new Avc444Decoder(chroma444);
        var packet=VideoWire.Pack(encoder.Encode(source),size,1);
        using var image=decoder.Decode(packet)??throw new InvalidDataException("Quality fixture did not decode.");
        byte[] actual=Pixels(image);
        long squaredError=0;
        for(int i=0;i<source.Length;i+=4){
            for(int channel=0;channel<3;channel++){
                int difference=source[i+channel]-actual[i+channel];
                squaredError+=difference*difference;
            }
        }
        return (squaredError/(double)(size.Width*size.Height*3),packet);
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
