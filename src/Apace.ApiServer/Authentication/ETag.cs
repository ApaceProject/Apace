using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;
using System.Security.Cryptography;

namespace Apace.ApiServer.Authentication;

public class ETagMiddleware
{
    internal const int MaxTaggedLength = 20 * 1024;

    private readonly RequestDelegate _next;

    public ETagMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var response = context.Response;
        var originalStream = response.Body;

        await using var body = new ETagBufferStream(originalStream, MaxTaggedLength);
        response.Body = body;

        try
        {
            await _next(context);

            if (body.IsPassthrough)
            {
                return;
            }

            if (IsEtagSupported(response))
            {
                string checksum = CalculateChecksum(body.Buffered);

                response.Headers[HeaderNames.ETag] = checksum;

                if (context.Request.Headers.TryGetValue(HeaderNames.IfNoneMatch, out var etag) && checksum == etag)
                {
                    response.StatusCode = StatusCodes.Status304NotModified;
                    response.ContentLength = 0L;
                    response.Headers[HeaderNames.ContentLength] = "0";
                    return;
                }
            }

            await body.WriteBufferedToAsync(originalStream, context.RequestAborted);
        }
        finally
        {
            response.Body = originalStream;
        }
    }

    private static bool IsEtagSupported(HttpResponse response)
    {
        if (response.StatusCode != StatusCodes.Status200OK)
        {
            return false;
        }

        if (response.Headers.ContainsKey(HeaderNames.ETag))
        {
            return false;
        }

        return true;
    }

    private static string CalculateChecksum(ReadOnlyMemory<byte> body)
    {
#pragma warning disable CA5350 // Do Not Use Weak Cryptographic Algorithms - ok for etag
        byte[] bytes = SHA1.HashData(body.Span);
#pragma warning restore CA5350 // Do Not Use Weak Cryptographic Algorithms

        return $"\"{WebEncoders.Base64UrlEncode(bytes)}\"";
    }
}

internal sealed class ETagBufferStream : Stream
{
    private readonly Stream _inner;
    private readonly int _limit;
    private MemoryStream? _buffer = new();

    public ETagBufferStream(Stream inner, int limit)
    {
        _inner = inner;
        _limit = limit;
    }

    public bool IsPassthrough => _buffer is null;

    public ReadOnlyMemory<byte> Buffered => _buffer is null ? ReadOnlyMemory<byte>.Empty : _buffer.GetBuffer().AsMemory(0, (int)_buffer.Length);

    public async Task WriteBufferedToAsync(Stream destination, CancellationToken cancellationToken)
    {
        if (_buffer is { Length: > 0 })
        {
            await destination.WriteAsync(Buffered, cancellationToken);
        }
    }

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override void Write(byte[] buffer, int offset, int count)
        => Write(buffer.AsSpan(offset, count));

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        if (_buffer is not null && _buffer.Length + buffer.Length <= _limit)
        {
            _buffer.Write(buffer);
            return;
        }

        if (_buffer is not null)
        {
            _inner.Write(_buffer.GetBuffer(), 0, (int)_buffer.Length);
            _buffer = null;
        }

        _inner.Write(buffer);
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        => WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (_buffer is not null && _buffer.Length + buffer.Length <= _limit)
        {
            _buffer.Write(buffer.Span);
            return;
        }

        if (_buffer is not null)
        {
            MemoryStream pending = _buffer;
            _buffer = null;
            await _inner.WriteAsync(pending.GetBuffer().AsMemory(0, (int)pending.Length), cancellationToken);
        }

        await _inner.WriteAsync(buffer, cancellationToken);
    }

    public override void Flush()
    {
        if (_buffer is null)
        {
            _inner.Flush();
        }
    }

    public override Task FlushAsync(CancellationToken cancellationToken)
        => _buffer is null ? _inner.FlushAsync(cancellationToken) : Task.CompletedTask;

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}

public static class ApplicationBuilderExtensions
{
    public static void UseETagger(this IApplicationBuilder app)
        => app.UseMiddleware<ETagMiddleware>();
}
