using AdoPulse.Api.Live;
using Microsoft.AspNetCore.SignalR;

namespace AdoPulse.Api.Tests.Live;

/// <summary>A hub context that records what is sent to groups, instead of sending it.</summary>
internal sealed class FakeHubContext : IHubContext<LiveHub>
{
    public FakeHubContext() => Clients = new GroupClients(this);

    public List<SentMessage> Sent { get; } = [];

    public IHubClients Clients { get; }

    public IGroupManager Groups => throw Unexpected();

    private static NotSupportedException Unexpected() => new("The live watcher only sends to groups.");

    private sealed class GroupClients(FakeHubContext context) : IHubClients
    {
        public IClientProxy Group(string groupName) => new RecordingProxy(context, groupName);

        public IClientProxy All => throw Unexpected();

        public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => throw Unexpected();

        public IClientProxy Client(string connectionId) => throw Unexpected();

        public IClientProxy Clients(IReadOnlyList<string> connectionIds) => throw Unexpected();

        public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => throw Unexpected();

        public IClientProxy Groups(IReadOnlyList<string> groupNames) => throw Unexpected();

        public IClientProxy User(string userId) => throw Unexpected();

        public IClientProxy Users(IReadOnlyList<string> userIds) => throw Unexpected();
    }

    private sealed class RecordingProxy(FakeHubContext context, string group) : IClientProxy
    {
        public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
        {
            context.Sent.Add(new SentMessage(group, method, args));
            return Task.CompletedTask;
        }
    }
}

internal sealed record SentMessage(string Group, string Method, object?[] Arguments);
