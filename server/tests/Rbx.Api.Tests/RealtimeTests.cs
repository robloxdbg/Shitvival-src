using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Rbx.Api.Data;

namespace Rbx.Api.Tests;

[Collection("db")]
public class RealtimeTests(TestApp app) : CommerceBase(app)
{
    const string C = "/_h/apis/platform-chat-api/v1";

    /// <summary>Connects the way the page does (WebSockets, no negotiation) carrying the client's session cookie.</summary>
    async Task<(HubConnection Hub, ConcurrentQueue<(string Ns, string Json)> Got, TaskCompletionSource<string> Subscribed)> Connect(Client c)
    {
        var handler = c.CookieHeader;
        var got = new ConcurrentQueue<(string, string)>();
        var subscribed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ws = App.Server.CreateWebSocketClient();
        ws.ConfigureRequest = r => r.Headers["Cookie"] = handler;
        var hub = new HubConnectionBuilder()
            .WithUrl(new Uri(App.Server.BaseAddress, "/_h/realtime-signalr/userhub"), o =>
            {
                o.Transports = HttpTransportType.WebSockets; o.SkipNegotiation = true;
                o.WebSocketFactory = async (ctx, ct) => await ws.ConnectAsync(ctx.Uri, ct);
            }).Build();
        hub.On<string, string>("subscriptionStatus", (status, _) => subscribed.TrySetResult(status));
        hub.On<string, string, long>("notification", (ns, json, _) => got.Enqueue((ns, json)));
        await hub.StartAsync();
        return (hub, got, subscribed);
    }

    static async Task<(string Ns, string Json)> Next(ConcurrentQueue<(string, string)> q, string ns, string type)
    {
        for (var i = 0; i < 50; i++)
        {
            foreach (var item in q) if (item.Item1 == ns && item.Item2.Contains($"\"Type\":\"{type}\"")) return item;
            await Task.Delay(100);
        }
        throw new Xunit.Sdk.XunitException($"no {ns}/{type} notification; got: {string.Join(" | ", q.Select(x => x.Item1 + " " + x.Item2))}");
    }

    [Fact]
    public async Task Chat_message_typing_and_friendship_are_pushed_live()
    {
        var a = App.NewClient(); var aId = await a.SignUp("LiveA");
        var b = App.NewClient(); var bId = await b.SignUp("LiveB");
        var (hubB, gotB, subB) = await Connect(b);
        Assert.Equal("Subscribed", await subB.Task.WaitAsync(TimeSpan.FromSeconds(5)));

        await a.Post($"/v1/users/{bId}/request-friendship");
        await Next(gotB, "FriendshipNotifications", "FriendshipRequested");
        await Next(gotB, "NotificationStream", "NewNotification"); // the friend-request notification
        await b.Post($"/v1/users/{aId}/accept-friend-request");
        await Next(gotB, "FriendshipNotifications", "FriendshipCreated");

        var conv = (await Client.Json(await a.Post(C + "/create-conversations", new { conversations = new[] { new { type = "one_to_one", participant_user_ids = new[] { bId } } } })))
            .GetProperty("conversations")[0].GetProperty("id").GetString()!;
        await Next(gotB, "CommunicationChannels", "ChannelCreated");
        await a.Post(C + "/update-typing-status", new { conversation_id = conv });
        var typing = await Next(gotB, "CommunicationChannels", "ParticipantTyping");
        Assert.Contains($"\"Id\":\"{aId}\"", typing.Json);
        await a.Post(C + "/send-messages", new { conversation_id = conv, messages = new[] { new { content = "live" } } });
        var created = await Next(gotB, "CommunicationChannels", "MessageCreated");
        Assert.Contains(conv, created.Json);
        await hubB.DisposeAsync();
    }

    [Fact]
    public async Task Anonymous_connections_are_refused()
    {
        var anon = App.NewClient();
        await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            var (hub, _, sub) = await Connect(anon);
            await sub.Task.WaitAsync(TimeSpan.FromSeconds(3));
        });
    }

    [Fact]
    public async Task Sponsored_row_comes_from_platform_config()
    {
        var a = App.NewClient(); var me = await a.SignUp("SponsorA");
        await App.WithDb(db => OperatorCommands.ImportExperiencesAsync(db, [new("One", "d", "User", me), new("Two", "d", "User", me)], RowSource.DevFixture));
        var j = await Client.Json(await a.Post("/_h/apis/discovery-api/omni-recommendation", new { pageType = "Home" }));
        var sponsored = j.GetProperty("sorts").EnumerateArray().Single(s => s.GetProperty("topicId").GetInt64() == 400000000);
        Assert.Equal(2, sponsored.GetProperty("recommendationList")[0].GetProperty("contentId").GetInt64());
        Assert.True(j.GetProperty("contentMetadata").GetProperty("Game").GetProperty("2").GetProperty("isSponsored").GetBoolean());
        Assert.False(j.GetProperty("contentMetadata").GetProperty("Game").GetProperty("1").GetProperty("isSponsored").GetBoolean());
    }
}
