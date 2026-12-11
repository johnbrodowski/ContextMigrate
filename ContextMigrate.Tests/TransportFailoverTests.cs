using ContextMigrate.Core.Models;
using ContextMigrate.Core.Transports;
using Xunit;

namespace ContextMigrate.Tests;

public sealed class TransportFailoverTests
{
    private static readonly OutgoingChat Chat = new(["hi"]);

    private sealed class FakeSender(TransportKind kind, Func<Task> behavior, bool canServe = true) : IChatSender
    {
        public TransportKind Kind => kind;
        public string Provider => "test";
        public int Calls { get; private set; }
        public bool CanServe(ChatContext ctx) => canServe;
        public async Task SendAsync(ChatContext ctx, OutgoingChat chat, CancellationToken ct = default)
        {
            Calls++;
            await behavior();
        }
    }

    private sealed class FakeReader(TransportKind kind, Func<Task<Session>> behavior, bool canServe = true) : IChatReader
    {
        public TransportKind Kind => kind;
        public string Provider => "test";
        public bool CanServe(ChatContext ctx) => canServe;
        public Task<Session> ReadAsync(ChatContext ctx, CancellationToken ct = default) => behavior();
    }

    [Fact]
    public async Task Sender_uses_first_available_on_success()
    {
        var a = new FakeSender(TransportKind.Dom, () => Task.CompletedTask);
        var b = new FakeSender(TransportKind.Api, () => Task.CompletedTask);
        var sut = new ResilientSender([a, b]);

        await sut.SendAsync(new ChatContext(), Chat);

        Assert.Equal(TransportKind.Dom, sut.LastUsed);
        Assert.Equal(1, a.Calls);
        Assert.Equal(0, b.Calls);
    }

    [Fact]
    public async Task Sender_fails_over_on_transport_exception()
    {
        var a = new FakeSender(TransportKind.Dom, () => throw new TransportException(TransportKind.Dom, "boom"));
        var b = new FakeSender(TransportKind.Api, () => Task.CompletedTask);
        var sut = new ResilientSender([a, b]);

        await sut.SendAsync(new ChatContext(), Chat);

        Assert.Equal(TransportKind.Api, sut.LastUsed);
        Assert.Equal(1, a.Calls);
        Assert.Equal(1, b.Calls);
    }

    [Fact]
    public async Task Sender_throws_last_transport_exception_when_all_fail()
    {
        var a = new FakeSender(TransportKind.Dom, () => throw new TransportException(TransportKind.Dom, "a"));
        var b = new FakeSender(TransportKind.Api, () => throw new TransportException(TransportKind.Api, "b"));
        var sut = new ResilientSender([a, b]);

        var ex = await Assert.ThrowsAsync<TransportException>(() => sut.SendAsync(new ChatContext(), Chat));
        Assert.Equal(TransportKind.Api, ex.Transport);
    }

    [Fact]
    public async Task Sender_reports_failover_with_failing_transport_and_error()
    {
        var a = new FakeSender(TransportKind.Api, () => throw new TransportException(TransportKind.Api, "api boom"));
        var b = new FakeSender(TransportKind.Dom, () => Task.CompletedTask);
        var sut = new ResilientSender([a, b]);
        var reported = new List<(TransportKind Kind, string Message)>();
        sut.OnFailover = (k, ex) => reported.Add((k, ex.Message));

        await sut.SendAsync(new ChatContext(), Chat);

        var (kind, message) = Assert.Single(reported);
        Assert.Equal(TransportKind.Api, kind);
        Assert.Contains("api boom", message);
    }

    [Fact]
    public async Task Sender_does_not_fail_over_on_cancellation()
    {
        var a = new FakeSender(TransportKind.Dom, () => throw new OperationCanceledException());
        var b = new FakeSender(TransportKind.Api, () => Task.CompletedTask);
        var sut = new ResilientSender([a, b]);

        await Assert.ThrowsAsync<OperationCanceledException>(() => sut.SendAsync(new ChatContext(), Chat));
        Assert.Equal(0, b.Calls); // cancellation is a clean stop, not a failover trigger
    }

    [Fact]
    public async Task Sender_skips_transports_that_cannot_serve()
    {
        var a = new FakeSender(TransportKind.Dom, () => Task.CompletedTask, canServe: false);
        var b = new FakeSender(TransportKind.Api, () => Task.CompletedTask);
        var sut = new ResilientSender([a, b]);

        await sut.SendAsync(new ChatContext(), Chat);

        Assert.Equal(0, a.Calls);
        Assert.Equal(1, b.Calls);
        Assert.Equal(TransportKind.Api, sut.LastUsed);
    }

    [Fact]
    public async Task Sender_throws_when_no_transport_can_serve()
    {
        var a = new FakeSender(TransportKind.Dom, () => Task.CompletedTask, canServe: false);
        var sut = new ResilientSender([a]);

        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.SendAsync(new ChatContext(), Chat));
    }

    [Fact]
    public async Task Reader_fails_over_and_reports_active_transport()
    {
        var session = new Session("test", [], DateTimeOffset.UtcNow);
        var a = new FakeReader(TransportKind.Dom, () => throw new TransportException(TransportKind.Dom, "x"));
        var b = new FakeReader(TransportKind.Api, () => Task.FromResult(session));
        var sut = new ResilientReader([a, b]);

        var result = await sut.ReadAsync(new ChatContext());

        Assert.Same(session, result);
        Assert.Equal(TransportKind.Api, sut.LastUsed);
    }

    [Fact]
    public void Registry_exposes_dom_transport_per_provider()
    {
        foreach (var name in Core.Adapters.PlatformRegistry.Names)
        {
            Assert.Contains(TransportKind.Dom, TransportRegistry.Available(name));
            Assert.Equal(name, TransportRegistry.CreateSender(name).Provider);
            Assert.Equal(name, TransportRegistry.CreateReader(name).Provider);
        }
    }
}
