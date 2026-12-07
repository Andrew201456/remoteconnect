// Stored under the existing DPAPI-protected registry value. Legacy single-peer
// settings migrate without widening access. Invalid stored settings fail closed.
internal sealed record AccessSettings(string Id,string PublicKey,string Password,Dictionary<string,string>? Peers=null)
{
    internal static bool TryRead(AccessSettings value,out Dictionary<string,string> peers)
    {
        peers=new(StringComparer.Ordinal);
        if(value.Password==null||value.Password.Length is <12 or >256)return false;
        if(value.Peers!=null){
            if(value.Peers.Count>16)return false;
            foreach(var pair in value.Peers){
                if(!DeviceDirectory.ValidId(pair.Key)||string.IsNullOrEmpty(pair.Value)||pair.Value.Length>256)return false;
                peers.Add(pair.Key,pair.Value);
            }
            if(peers.Count==0)return value.Id==""&&value.PublicKey=="";
            return value.Id!=null&&peers.TryGetValue(value.Id,out var key)&&key==value.PublicKey;
        }
        if(value.Id==""&&value.PublicKey=="")return true;
        if(!DeviceDirectory.ValidId(value.Id)||string.IsNullOrEmpty(value.PublicKey)||value.PublicKey.Length>256)return false;
        peers.Add(value.Id,value.PublicKey);return true;
    }
    internal static string[] ParseIds(string text,string? ownId)
    {
        var ids=text.Split(new[]{'\r','\n',',',';'},StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)
            .Select(s=>s.Replace(" ","").Replace("-","").Trim()).Where(s=>s.Length>0).Distinct(StringComparer.Ordinal).ToArray();
        if(ids.Length is <1 or >16||ids.Any(id=>!DeviceDirectory.ValidId(id)||id==ownId))
            throw new ArgumentException("Βάλε 1 έως 16 έγκυρα ID άλλων υπολογιστών, ένα ανά γραμμή.");
        return ids;
    }
}
