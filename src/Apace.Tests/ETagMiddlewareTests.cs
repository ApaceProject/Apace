using Apace.ApiServer.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;

namespace Apace.Tests;

public class ETagMiddlewareTests
{
    private static DefaultHttpContext NewContext(MemoryStream sink, string? ifNoneMatch = null)
    {
        var context = new DefaultHttpContext();
        context.Response.Body = sink;
        if (ifNoneMatch is not null)
        {
            context.Request.Headers[HeaderNames.IfNoneMatch] = ifNoneMatch;
        }

        return context;
    }

    [Fact]
    public async Task SmallResponseGetsETagAndBody()
    {
        byte[] payload = "{\"result\":42}"u8.ToArray();
        var sink = new MemoryStream();
        var context = NewContext(sink);

        await new ETagMiddleware(ctx => ctx.Response.Body.WriteAsync(payload).AsTask()).InvokeAsync(context);

        Assert.Equal(payload, sink.ToArray());
        Assert.False(string.IsNullOrEmpty(context.Response.Headers[HeaderNames.ETag]));
        Assert.Same(sink, context.Response.Body);
    }

    [Fact]
    public async Task MatchingIfNoneMatchGives304WithoutBody()
    {
        byte[] payload = "{\"result\":42}"u8.ToArray();
        var first = NewContext(new MemoryStream());
        await new ETagMiddleware(ctx => ctx.Response.Body.WriteAsync(payload).AsTask()).InvokeAsync(first);
        string etag = first.Response.Headers[HeaderNames.ETag]!;

        var sink = new MemoryStream();
        var second = NewContext(sink, etag);
        await new ETagMiddleware(ctx => ctx.Response.Body.WriteAsync(payload).AsTask()).InvokeAsync(second);

        Assert.Equal(StatusCodes.Status304NotModified, second.Response.StatusCode);
        Assert.Empty(sink.ToArray());
    }

    [Fact]
    public async Task LargeResponseStreamsThroughWithoutETag()
    {
        byte[] chunk = new byte[64 * 1024];
        new Random(7).NextBytes(chunk);
        var sink = new MemoryStream();
        var context = NewContext(sink);
        long seenWhileWriting = -1;

        await new ETagMiddleware(async ctx =>
        {
            for (int i = 0; i < 16; i++)
            {
                await ctx.Response.Body.WriteAsync(chunk);
            }

            seenWhileWriting = sink.Length;
        }).InvokeAsync(context);

        Assert.Equal(16L * chunk.Length, seenWhileWriting);
        Assert.Equal(16L * chunk.Length, sink.Length);
        Assert.False(context.Response.Headers.ContainsKey(HeaderNames.ETag));
    }

    [Fact]
    public async Task WritesCrossingTheLimitKeepTheirOrder()
    {
        byte[] expected = Enumerable.Range(0, ETagMiddleware.MaxTaggedLength + 5000).Select(i => (byte)(i % 251)).ToArray();
        var sink = new MemoryStream();
        var context = NewContext(sink);

        await new ETagMiddleware(async ctx =>
        {
            int offset = 0;
            foreach (int size in new[] { 1000, ETagMiddleware.MaxTaggedLength - 1500, 3000, expected.Length })
            {
                int take = Math.Min(size, expected.Length - offset);
                if (take <= 0)
                {
                    break;
                }

                await ctx.Response.Body.WriteAsync(expected.AsMemory(offset, take));
                offset += take;
            }
        }).InvokeAsync(context);

        Assert.Equal(expected, sink.ToArray());
        Assert.False(context.Response.Headers.ContainsKey(HeaderNames.ETag));
    }

    [Fact]
    public async Task ResponseAtTheLimitIsStillTagged()
    {
        byte[] payload = new byte[ETagMiddleware.MaxTaggedLength];
        var sink = new MemoryStream();
        var context = NewContext(sink);

        await new ETagMiddleware(ctx => ctx.Response.Body.WriteAsync(payload).AsTask()).InvokeAsync(context);

        Assert.Equal(payload.Length, sink.Length);
        Assert.True(context.Response.Headers.ContainsKey(HeaderNames.ETag));
    }
}
