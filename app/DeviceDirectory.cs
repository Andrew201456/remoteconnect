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
    async Task<RegisteredDevice?> RequestAsync(string method, string path, string? enrollment = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), BaseUrl + path);
        var headers = Headers(method, path);
        if (path == "/v2/register") {
            headers["X-Public-Key"] = identity.PublicKey;
            if (!string.IsNullOrEmpty(enrollment)) headers["X-Enrollment"] = enrollment;
        }
        foreach (var h in headers) request.Headers.Add(h.Key, h.Value);
        using var response = await http.SendAsync(request);
        if (response.StatusCode == HttpStatusCode.Forbidden && path == "/v2/register") return null;
        if (!response.IsSuccessStatusCode) throw new Exception("Server rejected request: " + (int)response.StatusCode);
        var device = JsonSerializer.Deserialize<RegisteredDevice>(await response.Content.ReadAsStringAsync(),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        if (device == null || !ValidId(device.Id)) throw new InvalidDataException("Invalid device directory response.");
        return device;
    }
    public async Task<bool> RegisterAsync(string? enrollment = null)
    {
        var device = await RequestAsync("POST", "/v2/register", enrollment);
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
    public async Task ConnectAsync(Session s, string host, string viewer, CancellationToken token)
    {
        var path = "/v2/room/" + host + "/" + viewer + "/" + (s.Host ? "host" : "viewer");
        foreach (var h in Headers("GET",path)) s.Socket.Options.SetRequestHeader(h.Key,h.Value);
        await s.Socket.ConnectAsync(new Uri("wss://remoteconnect.asmylonas8.workers.dev" + path), token);
    }
    public static bool ValidId(string? id) => id is { Length: 9 } && id[0] != '0' && id.All(c=>c >= '0' && c <= '9');
    public static string Format(string id) => ValidId(id) ? id[..3]+" "+id[3..6]+" "+id[6..] : id;
}
