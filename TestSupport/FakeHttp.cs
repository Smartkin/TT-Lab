using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace TT_Lab.Tests.Support;

// The network of tests: what they serve by URL in memory (archives, JSON), every request counted and remembered in order, the next requests of
// a URL failed on demand (a server's error or the network's), a body held partway until its request is cancelled. Anything else is a 404
public sealed class FakeHttp : HttpMessageHandler
{
    private readonly ConcurrentDictionary<string, (byte[] Content, string ContentType, int? HoldAfter, long? ContentLength)> _served = new();
    private readonly ConcurrentDictionary<string, ConcurrentQueue<HttpStatusCode?>> _failures = new();
    private readonly ConcurrentQueue<string> _requested = new();
    private readonly TaskCompletionSource _held = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public IReadOnlyList<string> Requested => [.. _requested];

    public int Requests => _requested.Count;

    public int RequestsOf(string url) => _requested.Count(requested => requested == url);

    // Done once a held body has given what it gives and waits
    public Task Held => _held.Task;

    // contentLength: a Content-Length header of another length than the content's
    public FakeHttp Serve(string url, byte[] content, string contentType = "application/octet-stream", long? contentLength = null)
    {
        _served[url] = (content, contentType, null, contentLength);
        return this;
    }

    public FakeHttp ServeJson(string url, string json) => Serve(url, Encoding.UTF8.GetBytes(json), "application/json");

    // The body stops after that many bytes until the request is cancelled
    public FakeHttp ServeHeld(string url, byte[] content, int holdAfter)
    {
        _served[url] = (content, "application/octet-stream", holdAfter, null);
        return this;
    }

    // The next requests answered with the status, a server's error by default
    public FakeHttp FailNext(string url, int times = 1, HttpStatusCode status = HttpStatusCode.InternalServerError)
    {
        var queue = _failures.GetOrAdd(url, _ => new ConcurrentQueue<HttpStatusCode?>());
        for (var i = 0; i < times; i++)
        {
            queue.Enqueue(status);
        }

        return this;
    }

    // The next requests failing like a network that's gone
    public FakeHttp BreakNext(string url, int times = 1)
    {
        var queue = _failures.GetOrAdd(url, _ => new ConcurrentQueue<HttpStatusCode?>());
        for (var i = 0; i < times; i++)
        {
            queue.Enqueue(null);
        }

        return this;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var url = request.RequestUri!.ToString();
        _requested.Enqueue(url);
        await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();
        if (_failures.TryGetValue(url, out var failures) && failures.TryDequeue(out var failure))
        {
            if (failure is not { } status)
            {
                throw new HttpRequestException($"The fake network didn't reach {url}");
            }

            return new HttpResponseMessage(status) { RequestMessage = request };
        }

        if (!_served.TryGetValue(url, out var served))
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request };
        }

        HttpContent content = served.HoldAfter is { } holdAfter ? new StreamContent(new HeldStream(served.Content, holdAfter, _held)) : new ByteArrayContent(served.Content);
        content.Headers.ContentType = new MediaTypeHeaderValue(served.ContentType);
        if (served.ContentLength is { } length)
        {
            content.Headers.ContentLength = length;
        }

        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content, RequestMessage = request };
    }

    // Its bytes up to a point, then nothing until the read is cancelled
    private sealed class HeldStream(byte[] content, int holdAfter, TaskCompletionSource held) : Stream
    {
        private int _position;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => _position;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer, offset, count).GetAwaiter().GetResult();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_position >= holdAfter)
            {
                held.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            var count = Math.Min(buffer.Length, Math.Min(holdAfter, content.Length) - _position);
            content.AsMemory(_position, count).CopyTo(buffer);
            _position += count;
            return count;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
