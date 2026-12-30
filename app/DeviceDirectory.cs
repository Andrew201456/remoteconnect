using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

internal sealed record RegisteredDevice(string Id, string? PublicKey = null);
internal sealed class DeviceDirectory
{
    const string BaseUrl = "https://remoteconnect.asmylonas8.workers.dev";
    readonly Identity identity;
    readonly HttpClient http = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(15) };
    public string? Id { get; private set; }
    public DeviceDirectory(Identity identity) { this.identity = identity; }
    Dictionary<string,string> Headers(string method, string path)
    {
        var time = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture);
        var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var headers = new Dictionary<string,string> {
            ["X-Time"] = time, ["X-Nonce"] = nonce,
            ["X-Signature"] = identity.Sign(Encoding.UTF8.GetBytes(string.Join("|", method, path, time, nonce)))
        };
        if (Id != null) headers["X-Device"] = Id;
        return headers;
    }
    async Task<RegisteredDevice?> RequestAsync(string method, string path)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), BaseUrl + path);
        var headers = Headers(method, path);
        if (path == "/v2/register") {
            headers["X-Public-Key"] = identity.PublicKey;
        }
        foreach (var h in headers) request.Headers.Add(h.Key, h.Value);
        using var response = await http.SendAsync(request);
        if (response.StatusCode == HttpStatusCode.Forbidden && path == "/v2/register") return null;
        if (!response.IsSuccessStatusCode) throw new HttpRequestException("Server rejected request: " + (int)response.StatusCode,null,response.StatusCode);
        var device = JsonSerializer.Deserialize<RegisteredDevice>(await response.Content.ReadAsStringAsync(),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        if (device == null || !ValidId(device.Id)) throw new InvalidDataException("Invalid device directory response.");
        return device;
    }
    public async Task<bool> RegisterAsync()
    {
        var device = await RequestAsync("POST", "/v2/register");
        if (device == null) return false;
        Id = device.Id; return true;
    }
    public async Task<string> LookupAsync(string id)
    {
        if (!ValidId(id)) throw new ArgumentException("Invalid device ID.");
        var device = await RequestAsync("GET", "/v2/device/" + id);
        if (device?.Id != id || device.PublicKey == null || device.PublicKey.Length > 256)
            throw new InvalidDataException("Unknown device.");
        using var key = ECDsa.Create();
        var bytes = Convert.FromBase64String(device.PublicKey);
        key.ImportSubjectPublicKeyInfo(bytes, out var used);
        if (used != bytes.Length || key.KeySize != 256) throw new CryptographicException("Invalid directory key.");
        return device.PublicKey;
    }
    public async Task<bool> IsOnlineAsync(string id)
    {
        if (!ValidId(id)) return false;
        string path = "/v2/presence/" + id;
        using var request = new HttpRequestMessage(HttpMethod.Get, BaseUrl + path);
        foreach (var h in Headers("GET", path)) request.Headers.Add(h.Key, h.Value);
        request.Headers.CacheControl=new System.Net.Http.Headers.CacheControlHeaderValue{NoCache=true,NoStore=true};
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(4));
        using var response = await http.SendAsync(request,timeout.Token);
        if (response.StatusCode == HttpStatusCode.NotFound) return false;
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException("Presence check failed: " + (int)response.StatusCode, null, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty("online").GetBoolean();
    }
    public async Task ConnectAsync(Session s, string host, CancellationToken token)
    {
        var path = "/v2/direct/" + host + "/" + (s.Host ? "host" : "viewer");
        var headers=Headers("GET",path);
        if(s.Host)s.ListenerNonce=headers["X-Nonce"];
        foreach (var h in headers) s.Socket.Options.SetRequestHeader(h.Key,h.Value);
        await s.Socket.ConnectAsync(new Uri("wss://remoteconnect.asmylonas8.workers.dev" + path), token);
    }
    public async Task CreditAuthenticatedAsync(Session s)
    {
        if(!s.Host||!s.Authenticated||s.ListenerNonce==null||Id==null||s.Token.IsCancellationRequested)return;
        string path="/v2/direct/"+Id+"/authenticated/"+s.ListenerNonce;
        try{
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(s.Token);timeout.CancelAfter(3000);
            using var request=new HttpRequestMessage(HttpMethod.Post,BaseUrl+path);
            foreach(var h in Headers("POST",path))request.Headers.Add(h.Key,h.Value);
            using var response=await http.SendAsync(request,timeout.Token).ConfigureAwait(false);
            if(!response.IsSuccessStatusCode)StreamTrace.Write("relay auth credit status="+(int)response.StatusCode);
        }catch(Exception){/* Older relays and temporary failures must not interrupt an approved session. */}
    }
    // The failed upgrade status is sometimes unavailable on a disposed ClientWebSocket.
    // Prefer structured status, using the .NET upgrade exception only as a last resort.
    internal static HttpStatusCode RelayStatus(Exception ex,HttpStatusCode socketStatus)
    {
        if((int)socketStatus>=400&&(int)socketStatus<=599)return socketStatus;
        for(Exception? e=ex;e!=null;e=e.InnerException){
            if(e is HttpRequestException {StatusCode: { } http}&&(int)http>=400&&(int)http<=599)return http;
            if(e.Message.Contains("'101'",StringComparison.Ordinal)){
                foreach(int value in new[]{409,429,502,503,504})
                    if(e.Message.Contains($"'{value}'",StringComparison.Ordinal))return (HttpStatusCode)value;
            }
        }
        return 0;
    }
    internal static bool RetryableStatus(HttpStatusCode code)=>code is HttpStatusCode.Conflict or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout;
    internal static int RetryDelay(int attempt)=>Math.Min(3000,500*(1<<Math.Clamp(attempt,0,3)));
    public static bool ValidId(string? id) => id is { Length: 9 } && id[0] != '0' && id.All(c=>c >= '0' && c <= '9');
    public static string Format(string id) => ValidId(id) ? id[..3]+" "+id[3..6]+" "+id[6..] : id;
}
