#nullable enable
using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace Emberglass.Network;

// One ordinary, server-first boot on the same Windows host. The game session
// comes from stock on each endpoint. The TCP connection alone cannot identify it.
internal sealed record LocalIndexProof(Guid Session, int GuidValue, int Index, int Count, int ReverseGuid, int MaxAmount)
{
    internal bool Valid => Session != Guid.Empty && GuidValue != 0 && ReverseGuid == GuidValue
        && Count is > 0 and <= 65536 && Index >= 0 && Index < Count && MaxAmount is > 1 and <= 10000;
    internal bool Matches(Guid stockSession, int index, int reverse) =>
        stockSession != Guid.Empty && Session == stockSession && Index == index && ReverseGuid == reverse;
}

internal static class LocalIndexExchange
{
    private const int Port = 28300, RequestBytes = 64, BodyBytes = 100, ReplyBytes = BodyBytes + SignaturesP256.SignatureSize;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(5);
    private static readonly CancellationTokenSource Shutdown = new();
    private static int served, requested;

    private static byte[] Domain(string profile) =>
        SHA256.HashData(Encoding.UTF8.GetBytes("Emberglass.LocalIndex/v1/" + profile));

    internal static void Stop() => Shutdown.Cancel();

    internal static void Serve(string profile, LocalIndexProof proof, byte[] signingKey, Action<Exception> failed)
    {
        TcpListener? listener = null;
        try
        {
            if (!proof.Valid || signingKey.Length != SignaturesP256.PrivateKeySize || Interlocked.Exchange(ref served, 1) != 0)
                throw new InvalidDataException("invalid-local-index-publication");
            listener = new TcpListener(IPAddress.Loopback, Port);
            listener.ExclusiveAddressUse = true;
            listener.Start(1);
            _ = RespondAsync(listener, Domain(profile), proof, signingKey, failed);
        }
        catch
        {
            listener?.Stop();
            CryptographicOperations.ZeroMemory(signingKey);
            throw;
        }
    }

    private static async Task RespondAsync(TcpListener listener, byte[] domain, LocalIndexProof proof, byte[] key, Action<Exception> failed)
    {
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(Shutdown.Token);
            deadline.CancelAfter(Window);
            var token = deadline.Token;
            using var peer = await listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
            listener.Stop();
            var stream = peer.GetStream();
            var request = await ReadFrame(stream, RequestBytes, token).ConfigureAwait(false);
            if (!request.AsSpan(32).SequenceEqual(domain)) throw new InvalidDataException("local-index-profile");
            var reply = Encode(request, proof, key);
            await SendFrame(peer, stream, reply, token).ConfigureAwait(false);
        }
        catch (Exception error) { if (!Shutdown.IsCancellationRequested) failed(error); }
        finally { listener.Stop(); CryptographicOperations.ZeroMemory(key); }
    }

    internal static LocalIndexProof Request(string profile, byte[] pinnedPublicKey)
    {
        if (Interlocked.Exchange(ref requested, 1) != 0) throw new InvalidOperationException("local-index-already-requested");
        return FetchAsync(Domain(profile), pinnedPublicKey).GetAwaiter().GetResult();
    }

    private static async Task<LocalIndexProof> FetchAsync(byte[] domain, byte[] pin)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(Shutdown.Token);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        var token = deadline.Token;
        var request = new byte[RequestBytes];
        RandomNumberGenerator.Fill(request.AsSpan(0, 32));
        domain.CopyTo(request, 32);
        using var peer = new TcpClient(AddressFamily.InterNetwork);
        await peer.ConnectAsync(IPAddress.Loopback, Port, token).ConfigureAwait(false);
        var stream = peer.GetStream();
        await SendFrame(peer, stream, request, token).ConfigureAwait(false);
        var reply = await ReadFrame(stream, ReplyBytes, token).ConfigureAwait(false);
        return Decode(request, reply, pin);
    }

    internal static byte[] Encode(byte[] request, LocalIndexProof p, byte[] key)
    {
        var reply = new byte[ReplyBytes];
        request.CopyTo(reply, 0);
        p.Session.TryWriteBytes(reply.AsSpan(64, 16));
        void Put(int offset, int value) => BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(offset), value);
        Put(80, p.GuidValue); Put(84, p.Index); Put(88, p.Count); Put(92, p.ReverseGuid); Put(96, p.MaxAmount);
        SignaturesP256.Sign(reply.AsSpan(0, BodyBytes), key, reply.AsSpan(BodyBytes));
        return reply;
    }

    internal static LocalIndexProof Decode(byte[] request, byte[] reply, byte[] pin)
    {
        if (request.Length != RequestBytes || reply.Length != ReplyBytes || !reply.AsSpan(0, RequestBytes).SequenceEqual(request)
            || !SignaturesP256.Verify(reply.AsSpan(0, BodyBytes), pin, reply.AsSpan(BodyBytes)))
            throw new InvalidDataException("local-index-signature-or-challenge");
        int Get(int offset) => BinaryPrimitives.ReadInt32LittleEndian(reply.AsSpan(offset));
        var proof = new LocalIndexProof(new Guid(reply.AsSpan(64, 16)), Get(80), Get(84), Get(88), Get(92), Get(96));
        return proof.Valid ? proof : throw new InvalidDataException("invalid-local-index-values");
    }

    private static async Task<byte[]> ReadFrame(NetworkStream stream, int length, CancellationToken token)
    {
        static async Task Fill(NetworkStream source, byte[] bytes, CancellationToken ct)
        {
            int offset = 0;
            while (offset < bytes.Length)
            {
                int count = await source.ReadAsync(bytes.AsMemory(offset), ct).ConfigureAwait(false);
                if (count == 0) throw new EndOfStreamException();
                offset += count;
            }
        }
        var header = new byte[4];
        await Fill(stream, header, token).ConfigureAwait(false);
        if (BinaryPrimitives.ReadInt32LittleEndian(header) != length) throw new InvalidDataException("local-index-frame-size");
        var data = new byte[length];
        await Fill(stream, data, token).ConfigureAwait(false);
        if (await stream.ReadAsync(header.AsMemory(0, 1), token).ConfigureAwait(false) != 0) throw new InvalidDataException("local-index-trailing-data");
        return data;
    }

    private static async Task SendFrame(TcpClient peer, NetworkStream stream, byte[] payload, CancellationToken token)
    {
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, payload.Length);
        await stream.WriteAsync(header.AsMemory(), token).ConfigureAwait(false);
        await stream.WriteAsync(payload.AsMemory(), token).ConfigureAwait(false);
        peer.Client.Shutdown(SocketShutdown.Send);
    }
}
