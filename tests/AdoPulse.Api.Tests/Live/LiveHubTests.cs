using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using AdoPulse.Api.Live;
using AdoPulse.Api.Security;
using AdoPulse.Api.Tests.Connections;

namespace AdoPulse.Api.Tests.Live;

/// <summary>
/// F-026 criterion 1: the live hub's authorization, its antiforgery check, and joining a connection's group.
/// The hub is driven over the in-memory server with SignalR's JSON protocol, so no client package is needed.
/// </summary>
[Trait("Category", "Integration")]
public sealed class LiveHubTests : IDisposable
{
    private const char RecordSeparator = '\u001e';
    private const string NoRoleGroup = "CONTOSO\\Somebody-Else";

    private readonly TestApi _api = new();

    public void Dispose() => _api.Dispose();

    [Fact]
    public async Task Anonymous_negotiation_is_refused()
    {
        using var client = _api.Factory.CreateClient();

        using var response = await NegotiateAsync(client);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_signed_in_user_without_a_role_is_refused()
    {
        using var client = _api.Factory.CreateClientAs("mallory", NoRoleGroup);

        using var response = await NegotiateAsync(client);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task A_viewer_can_negotiate()
    {
        using var client = _api.Factory.CreateClientAs("victor", ConnectionApi.Viewers);

        using var response = await NegotiateAsync(client);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await TestApi.BodyAsync(response));
        Assert.False(string.IsNullOrEmpty(body.RootElement.GetProperty("connectionToken").GetString()));
    }

    [Fact]
    public async Task Negotiation_without_the_antiforgery_header_is_refused()
    {
        using var client = _api.Factory.CreateClientAs("victor", ConnectionApi.Viewers);

        using var response = await client.PostAsync($"{LiveHub.Path}/negotiate?negotiateVersion=1", content: null, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(AntiforgeryHeader.Name, await TestApi.BodyAsync(response), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_connection_without_a_negotiated_id_is_refused()
    {
        using var client = _api.Factory.CreateClientAs("victor", ConnectionApi.Viewers);

        using var response = await client.GetAsync(LiveHub.Path, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_viewer_joins_and_leaves_an_existing_connection()
    {
        using var admin = _api.AdminClient();
        var profile = await ConnectionApi.CreateAsync(admin, ConnectionApi.NewProfile());
        await using var hub = await HubSession.ConnectAsync(_api, "victor", ConnectionApi.Viewers);

        var joined = await hub.InvokeAsync("Join", profile.Id);
        var left = await hub.InvokeAsync("Leave", profile.Id);

        Assert.Null(joined);
        Assert.Null(left);
    }

    [Fact]
    public async Task Joining_an_unknown_connection_is_refused()
    {
        await using var hub = await HubSession.ConnectAsync(_api, "victor", ConnectionApi.Viewers);

        var error = await hub.InvokeAsync("Join", Guid.NewGuid());

        Assert.NotNull(error);
        Assert.EndsWith("Unknown connection.", error, StringComparison.Ordinal);
    }

    private static Task<HttpResponseMessage> NegotiateAsync(HttpClient client)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{LiveHub.Path}/negotiate?negotiateVersion=1");
        request.Headers.Add(AntiforgeryHeader.Name, AntiforgeryHeader.Value);
        return client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    /// <summary>A hub connection over a WebSocket, negotiated first as the browser does.</summary>
    private sealed class HubSession(WebSocket socket) : IAsyncDisposable
    {
        private int _invocations;

        public static async Task<HubSession> ConnectAsync(TestApi api, string user, string group)
        {
            using var client = api.Factory.CreateClientAs(user, group);
            using var negotiation = await NegotiateAsync(client);
            Assert.Equal(HttpStatusCode.OK, negotiation.StatusCode);
            var token = (await negotiation.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken))
                .GetProperty("connectionToken").GetString();

            var sockets = api.Factory.Server.CreateWebSocketClient();
            sockets.ConfigureRequest = request =>
            {
                request.Headers[TestSignInHandler.UserHeader] = user;
                request.Headers[TestSignInHandler.GroupsHeader] = group;
            };
            var socket = await sockets.ConnectAsync(
                new Uri(api.Factory.Server.BaseAddress, $"{LiveHub.Path.TrimStart('/')}?id={token}"), TestContext.Current.CancellationToken);
            var session = new HubSession(socket);
            await session.SendAsync("""{"protocol":"json","version":1}""");
            using var handshake = JsonDocument.Parse(await session.ReceiveAsync());
            Assert.False(handshake.RootElement.TryGetProperty("error", out _));
            return session;
        }

        /// <summary>Invokes a hub method and returns the completion's error, or null when it succeeded.</summary>
        public async Task<string?> InvokeAsync(string target, params object[] arguments)
        {
            var id = (++_invocations).ToString(System.Globalization.CultureInfo.InvariantCulture);
            await SendAsync(JsonSerializer.Serialize(new { type = 1, invocationId = id, target, arguments }));
            while (true)
            {
                using var message = JsonDocument.Parse(await ReceiveAsync());
                var root = message.RootElement;
                if (root.GetProperty("type").GetInt32() == 3 && root.GetProperty("invocationId").GetString() == id)
                {
                    return root.TryGetProperty("error", out var error) ? error.GetString() : null;
                }
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (socket.State == WebSocketState.Open)
            {
                await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, TestContext.Current.CancellationToken);
            }
            socket.Dispose();
        }

        private Task SendAsync(string json) =>
            socket.SendAsync(Encoding.UTF8.GetBytes(json + RecordSeparator), WebSocketMessageType.Text, true, TestContext.Current.CancellationToken);

        private readonly StringBuilder _pending = new();

        /// <summary>The next record from the server (records end with the separator; one frame may hold several).</summary>
        private async Task<string> ReceiveAsync()
        {
            var buffer = new byte[4096];
            while (true)
            {
                var text = _pending.ToString();
                var end = text.IndexOf(RecordSeparator, StringComparison.Ordinal);
                if (end >= 0)
                {
                    _pending.Remove(0, end + 1);
                    return text[..end];
                }
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                var result = await socket.ReceiveAsync(buffer, timeout.Token);
                _pending.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
            }
        }
    }
}
