// Split before encryption so each authenticated WebSocket message stays below the relay limit.
internal sealed class ImageParts : IDisposable
{
    const int Limit=8*1024*1024, Chunk=240000;
    MemoryStream? pending;
    public static IEnumerable<byte[]> Split(byte[] image,int recordLimit=490000)
    {
        if(image.Length>Limit||recordLimit is <=1 or >490000)throw new InvalidDataException();
        if(image.Length<=recordLimit){yield return image;yield break;}
        int chunk=Math.Min(Chunk,recordLimit-1);
        for(int i=0;i<image.Length;i+=chunk){
            int n=Math.Min(chunk,image.Length-i);
            var part=new byte[n+1];part[0]=(byte)(i+n==image.Length?0xF5:0xF4);
            Buffer.BlockCopy(image,i,part,1,n);
            yield return part;
        }
    }
    public byte[]? Add(byte[] part)
    {
        if(part.Length<2||part.Length>Chunk+1||part[0] is not (0xF4 or 0xF5))throw new InvalidDataException();
        if(pending==null&&part[0]!=0xF4)throw new InvalidDataException();
        pending??=new MemoryStream();
        if(pending.Length+part.Length-1>Limit)throw new InvalidDataException();
        pending.Write(part,1,part.Length-1);
        if(part[0]==0xF4)return null;
        var result=pending.ToArray();Dispose();
        if(result[0] is not (0xF1 or 0xF2 or 0xF3 or VideoWire.Marker or VideoWire.MoreMarker))throw new InvalidDataException();
        return result;
    }
    public void Dispose(){pending?.Dispose();pending=null;}
}
