internal sealed record MonitorSelection(int Index,int Epoch);
internal sealed record MonitorInfo(int Index,int Width,int Height)
{
    internal static bool Valid(MonitorInfo[]? items)=>items is {Length:>=1 and <=16} && items.Select((m,i)=>m!=null&&m.Index==i&&m.Width>0&&m.Height>0).All(x=>x);
}
