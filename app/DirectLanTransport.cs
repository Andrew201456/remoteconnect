using System.Buffers.Binary;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Net.WebSockets;
using System.Text.Json;

internal static class DirectLanTransport
{
    const int MaxRecord=500036;
    internal static bool IsPrivate(IPAddress address)
    {
        if(address.AddressFamily!=AddressFamily.InterNetwork)return false;
        var b=address.GetAddressBytes();
        return b[0]==10||(b[0]==172&&b[1]>=16&&b[1]<=31)||(b[0]==192&&b[1]==168);
    }

    internal static bool SameSubnet(IPAddress a,IPAddress b,IPAddress mask)
    {
        if(!IsPrivate(a)||!IsPrivate(b)||mask.AddressFamily!=AddressFamily.InterNetwork)return false;
        var aa=a.GetAddressBytes();var bb=b.GetAddressBytes();var m=mask.GetAddressBytes();
        if(m.All(x=>x==0))return false;
        for(int i=0;i<4;i++)if((aa[i]&m[i])!=(bb[i]&m[i]))return false;
        return true;
    }

    internal static (IPAddress Address,IPAddress Mask)[] LocalNetworks()
    {
        try{
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n=>n.OperationalStatus==OperationalStatus.Up&&n.NetworkInterfaceType!=NetworkInterfaceType.Loopback)
                .SelectMany(n=>n.GetIPProperties().UnicastAddresses)
                .Where(a=>IsPrivate(a.Address))
                .Select(a=>(a.Address,a.IPv4Mask)).Take(16).ToArray();
        }catch(NetworkInformationException){return [];}
        catch(SocketException){return [];}
    }

    internal static byte[] Proof(byte[] key,byte[] challenge,bool host)
    {
        if(challenge.Length!=32)throw new CryptographicException();
        byte[] context=new byte[33];challenge.CopyTo(context,1);context[0]=host?(byte)1:(byte)2;
        var proofKey=HMACSHA256.HashData(key,"RemoteConnect/lan-proof/v1"u8);
        try{return HMACSHA256.HashData(proofKey,context);}
        finally{CryptographicOperations.ZeroMemory(proofKey);}
    }

    internal static async Task WriteRecordAsync(Stream stream,ReadOnlyMemory<byte> record,CancellationToken token)
    {
        if(record.Length<37||record.Length>MaxRecord)throw new InvalidDataException("Invalid direct record.");
        byte[] header=new byte[4];BinaryPrimitives.WriteInt32BigEndian(header,record.Length);
        await stream.WriteAsync(header,token).ConfigureAwait(false);
        await stream.WriteAsync(record,token).ConfigureAwait(false);
    }

    internal static async Task<byte[]?> ReadRecordAsync(Stream stream,CancellationToken token)
    {
        byte[] header=new byte[4];
        int count=await stream.ReadAsync(header.AsMemory(0,4),token).ConfigureAwait(false);
        if(count==0)return null;
        if(count<4)await stream.ReadExactlyAsync(header.AsMemory(count),token).ConfigureAwait(false);
        int size=BinaryPrimitives.ReadInt32BigEndian(header);
        if(size<37||size>MaxRecord)throw new InvalidDataException("Invalid direct record.");
        var record=new byte[size];
        await stream.ReadExactlyAsync(record,token).ConfigureAwait(false);
        return record;
    }

    internal static async Task<bool> AuthenticateAsync(Stream stream,byte[] sendKey,byte[] receiveKey,bool host,CancellationToken token)
    {
        byte[] challenge=new byte[32],proof=new byte[32];
        if(host){
            RandomNumberGenerator.Fill(challenge);
            await stream.WriteAsync(challenge,token).ConfigureAwait(false);
            await stream.ReadExactlyAsync(proof,token).ConfigureAwait(false);
            if(!CryptographicOperations.FixedTimeEquals(proof,Proof(receiveKey,challenge,false)))return false;
            await stream.WriteAsync(Proof(sendKey,challenge,true),token).ConfigureAwait(false);
        }else{
            await stream.ReadExactlyAsync(challenge,token).ConfigureAwait(false);
            await stream.WriteAsync(Proof(sendKey,challenge,false),token).ConfigureAwait(false);
            await stream.ReadExactlyAsync(proof,token).ConfigureAwait(false);
            if(!CryptographicOperations.FixedTimeEquals(proof,Proof(receiveKey,challenge,true)))return false;
        }
        return true;
    }
}

internal sealed partial class Session
{
    // Negotiate only after mutual identity and password authentication, before any desktop/input task starts.
    // The relay is the authenticated agreement channel. Only switch after both peers confirm the TCP path.
    internal async Task NegotiateLanAsync()
    {
        if(!Authenticated||!LanCapable||sendKey==null||receiveKey==null)throw new InvalidOperationException();
        TcpClient? candidate=null;
        try{
            if(Host){
                var networks=DirectLanTransport.LocalNetworks();
                TcpListener? listener=null;
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(Token);
                deadline.CancelAfter(1800);
                Task<TcpClient?> accept=Task.FromResult<TcpClient?>(null);
                try{
                    int port=0;
                    if(networks.Length>0){
                        try{
                            listener=new TcpListener(IPAddress.Any,0);
                            listener.Start(4);
                            port=((IPEndPoint)listener.LocalEndpoint).Port;
                            accept=AcceptLanAsync(listener,networks,deadline.Token);
                        }catch(SocketException){listener?.Stop();listener=null;port=0;}
                    }
                    await SendAsync(new Packet("lanOffer",LanAddresses:port==0?[]:networks.Select(n=>n.Address.ToString()).Distinct().ToArray(),LanPort:port)).ConfigureAwait(false);
                    var result=await ReadLanPacketAsync("lanResult").ConfigureAwait(false);
                    if(!result.LanTransport)deadline.Cancel();
                    candidate=await accept.ConfigureAwait(false);
                    bool use=result.LanTransport&&candidate!=null;
                    await SendAsync(new Packet("lanCommit",LanTransport:use)).ConfigureAwait(false);
                    if(use){InstallDirect(candidate!);candidate=null;}
                }finally{
                    deadline.Cancel();listener?.Stop();
                    // Dispose an accepted socket even if the relay failed before it was claimed.
                    if(candidate==null&&!IsDirect){
                        var unused=await accept.ConfigureAwait(false);unused?.Dispose();
                    }
                }
            }else{
                var offer=await ReadLanPacketAsync("lanOffer").ConfigureAwait(false);
                candidate=await ConnectLanAsync(offer).ConfigureAwait(false);
                await SendAsync(new Packet("lanResult",LanTransport:candidate!=null)).ConfigureAwait(false);
                var commit=await ReadLanPacketAsync("lanCommit").ConfigureAwait(false);
                if(commit.LanTransport){
                    if(candidate==null)throw new IOException("Direct path agreement failed.");
                    InstallDirect(candidate);candidate=null;
                }
            }
        }finally{candidate?.Dispose();}
    }

    void InstallDirect(TcpClient client)
    {
        Token.ThrowIfCancellationRequested();
        directClient=client;
        if(Token.IsCancellationRequested){client.Dispose();Token.ThrowIfCancellationRequested();}
    }

    async Task<Packet> ReadLanPacketAsync(string type)
    {
        var message=await ReceiveAsync().ConfigureAwait(false);
        if(message==null||message.Value.Type!=WebSocketMessageType.Binary)throw new IOException("Direct negotiation closed.");
        var packet=JsonSerializer.Deserialize<Packet>(OpenPayload(message.Value.Data));
        if(packet?.Type!=type)throw new InvalidDataException("Unexpected direct negotiation packet.");
        return packet;
    }

    async Task<TcpClient?> AcceptLanAsync(TcpListener listener,(IPAddress Address,IPAddress Mask)[] networks,CancellationToken token)
    {
        try{
            while(!token.IsCancellationRequested){
                TcpClient? client=null;
                try{
                    client=await listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
                    if(client.Client.RemoteEndPoint is not IPEndPoint peer||
                        !networks.Any(n=>DirectLanTransport.SameSubnet(n.Address,peer.Address,n.Mask)))continue;
                    client.NoDelay=true;
                    using var attempt=CancellationTokenSource.CreateLinkedTokenSource(token);
                    attempt.CancelAfter(450);
                    if(await DirectLanTransport.AuthenticateAsync(client.GetStream(),sendKey!,receiveKey!,true,attempt.Token).ConfigureAwait(false)){
                        var accepted=client;client=null;return accepted;
                    }
                }catch(Exception ex) when(ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException){}
                finally{client?.Dispose();}
            }
        }catch(Exception ex) when(ex is SocketException or OperationCanceledException or ObjectDisposedException){}
        return null;
    }

    async Task<TcpClient?> ConnectLanAsync(Packet offer)
    {
        if(offer.LanPort is <1 or >65535||offer.LanAddresses is not {Length:>0 and <=16})return null;
        var networks=DirectLanTransport.LocalNetworks();
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(Token);
        deadline.CancelAfter(1100);
        foreach(var address in offer.LanAddresses){
            if(deadline.IsCancellationRequested)break;
            if(!IPAddress.TryParse(address,out var ip)||!networks.Any(n=>DirectLanTransport.SameSubnet(n.Address,ip,n.Mask)))continue;
            TcpClient? client=null;
            try{
                client=new TcpClient(AddressFamily.InterNetwork){NoDelay=true};
                using var attempt=CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
                attempt.CancelAfter(450);
                await client.ConnectAsync(ip,offer.LanPort,attempt.Token).ConfigureAwait(false);
                if(await DirectLanTransport.AuthenticateAsync(client.GetStream(),sendKey!,receiveKey!,false,attempt.Token).ConfigureAwait(false)){
                    var connected=client;client=null;return connected;
                }
            }catch(Exception ex) when(ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException){}
            finally{client?.Dispose();}
        }
        return null;
    }
}
