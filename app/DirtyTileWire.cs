using System.Buffers.Binary;
using System.Drawing.Imaging;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;

// A small bounded lossless overlay on the last decoded H.264 frame.
// The encoder reference frames remain independent of these overlays.
internal static class DirtyTileWire
{
    internal const byte Marker=0xF9;
    internal const int Tile=64,MaxTiles=24,MaxPacket=160000,Header=9;
    internal static (Size Size,int Generation) Read(byte[] data){
        if(data.Length<=Header||data.Length>MaxPacket||data[0]!=Marker)throw new InvalidDataException("Invalid tile update.");
        var size=new Size(BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(1)),BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(3)));
        int generation=BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(5));
        if(!VideoWire.ValidSize(size)||generation<=0)throw new InvalidDataException("Invalid tile dimensions.");
        return (size,generation);
    }
    static Rectangle Bounds(int index,Size size){
        int columns=(size.Width+Tile-1)/Tile;
        int x=index%columns*Tile,y=index/columns*Tile;
        return new Rectangle(x,y,Math.Min(Tile,size.Width-x),Math.Min(Tile,size.Height-y));
    }

    // Both capture APIs provide BGR pixels. The fourth byte has no visual meaning.
    internal static bool RgbEquals(ReadOnlySpan<byte> first,ReadOnlySpan<byte> second){
        if(first.SequenceEqual(second))return true;
        if(first.Length!=second.Length)return false;
        var left=MemoryMarshal.Cast<byte,uint>(first);
        var right=MemoryMarshal.Cast<byte,uint>(second);
        const uint rgb=0x00FFFFFF;
        var mask=new Vector<uint>(rgb);
        int i=0;
        for(;i<=left.Length-Vector<uint>.Count;i+=Vector<uint>.Count){
            var difference=new Vector<uint>(left[i..])^new Vector<uint>(right[i..]);
            if(!Vector.EqualsAll(difference&mask,Vector<uint>.Zero))return false;
        }
        for(;i<left.Length;i++)if(((left[i]^right[i])&rgb)!=0)return false;
        return true;
    }

    internal static byte[]? TryPack(ReadOnlySpan<byte> current,ReadOnlySpan<byte> previous,Size size,int generation,
        int detailLimit,ref int next){
        if(!VideoWire.ValidSize(size)||generation<=0||current.Length!=size.Width*size.Height*4||previous.Length!=current.Length)
            throw new InvalidDataException("Invalid tile source.");
        int stride=size.Width*4;
        int count=((size.Width+Tile-1)/Tile)*((size.Height+Tile-1)/Tile);
        Span<int> changed=stackalloc int[MaxTiles];
        int n=0;
        for(int i=0;i<count;i++){
            var rect=Bounds(i,size);
            for(int y=rect.Top;y<rect.Bottom;y++){
                int offset=y*stride+rect.X*4;
                int length=rect.Width*4;
                if(RgbEquals(current.Slice(offset,length),previous.Slice(offset,length)))continue;
                if(n==MaxTiles)return null;
                changed[n++]=i;break;
            }
        }
        if(n==0||n*4>count)return null; // use H.264 for broad changes
        var patch=Pack(current,size,generation,changed[..n],ScreenUploadBudget.RecordBytes);
        if(patch==null||detailLimit-patch.Length<256||next>=count)return patch;

        // A caret or short text edit can carry a few unchanged tiles alongside it.
        // Both belong to the same current capture. The change always fits on its own.
        Span<int> indices=stackalloc int[MaxTiles];
        int capacity=Math.Min(count/4,MaxTiles);
        for(int batch=Math.Min(4,count-next);batch>0;batch/=2){
            changed[..n].CopyTo(indices);
            int combined=n,candidate=next;
            for(;candidate<next+batch&&combined<capacity;candidate++){
                if(!changed[..n].Contains(candidate))indices[combined++]=candidate;
            }
            if(combined==n){next=candidate;return patch;}
            indices[..combined].Sort();
            var detailed=Pack(current,size,generation,indices[..combined],detailLimit);
            if(detailed==null)continue;
            next=candidate;
            return detailed;
        }
        return patch;
    }

    // Retry a smaller group when textured regions do not fit in one record.
    // A tile that cannot fit on its own stays represented by the video frame.
    internal static byte[]? Refine(ReadOnlySpan<byte> pixels,Size size,int generation,ref int next)
    {
        int count=((size.Width+Tile-1)/Tile)*((size.Height+Tile-1)/Tile);
        int length=Math.Min(count-next,Math.Min(12,count/4));
        if(length<=0)return null;
        Span<int> indices=stackalloc int[length];
        for(int i=0;i<indices.Length;i++)indices[i]=next+i;
        for(;length>0;length/=2){
            var packet=Pack(pixels,size,generation,indices[..length],ScreenUploadBudget.RecordBytes);
            if(packet==null)continue;
            next+=length;
            return packet;
        }
        next++;
        return null;
    }

    static byte[]? Pack(ReadOnlySpan<byte> current,Size size,int generation,ReadOnlySpan<int> indices,int maxBytes)
    {
        int stride=size.Width*4;
        using var ms=new MemoryStream();
        Span<byte> header=stackalloc byte[Header];
        header[0]=Marker;
        BinaryPrimitives.WriteUInt16LittleEndian(header[1..],(ushort)size.Width);
        BinaryPrimitives.WriteUInt16LittleEndian(header[3..],(ushort)size.Height);
        BinaryPrimitives.WriteInt32LittleEndian(header[5..],generation);
        ms.Write(header);
        using(var compressed=new DeflateStream(ms,CompressionLevel.Fastest,true)){
            Span<byte> field=stackalloc byte[2];
            BinaryPrimitives.WriteUInt16LittleEndian(field,(ushort)indices.Length);compressed.Write(field);
            foreach(int index in indices){
                BinaryPrimitives.WriteUInt16LittleEndian(field,(ushort)index);compressed.Write(field);
                var rect=Bounds(index,size);
                for(int y=rect.Top;y<rect.Bottom;y++)
                    compressed.Write(current.Slice(y*stride+rect.X*4,rect.Width*4));
            }
        }
        return ms.Length<=maxBytes?ms.ToArray():null;
    }
    internal static unsafe void Apply(byte[] payload,Bitmap canvas){
        var (size,_)=Read(payload);
        if(canvas.Size!=size||canvas.PixelFormat!=PixelFormat.Format32bppRgb)throw new InvalidDataException("Invalid tile baseline.");
        using var input=new MemoryStream(payload,Header,payload.Length-Header,false);
        using var compressed=new DeflateStream(input,CompressionMode.Decompress);
        Span<byte> field=stackalloc byte[2];compressed.ReadExactly(field);
        int n=BinaryPrimitives.ReadUInt16LittleEndian(field);
        int count=((size.Width+Tile-1)/Tile)*((size.Height+Tile-1)/Tile);
        if(n<1||n>MaxTiles||n*4>count)throw new InvalidDataException("Invalid tile count.");
        var bits=canvas.LockBits(new Rectangle(Point.Empty,size),ImageLockMode.WriteOnly,PixelFormat.Format32bppRgb);
        try{
            int prior=-1;
            for(int i=0;i<n;i++){
                compressed.ReadExactly(field);
                int index=BinaryPrimitives.ReadUInt16LittleEndian(field);
                if(index<=prior||index>=count)throw new InvalidDataException("Invalid tile index.");
                prior=index;
                var rect=Bounds(index,size);
                for(int y=rect.Top;y<rect.Bottom;y++){
                    var row=new Span<byte>((byte*)bits.Scan0+y*bits.Stride+rect.X*4,rect.Width*4);
                    compressed.ReadExactly(row);
                }
            }
            if(compressed.ReadByte()!=-1)throw new InvalidDataException("Trailing tile data.");
        }finally{canvas.UnlockBits(bits);}
    }
}
